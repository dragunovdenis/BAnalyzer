//Copyright (c) 2026 Denys Dragunov, dragunovdenis@gmail.com
//Permission is hereby granted, free of charge, to any person obtaining a copy
//of this software and associated documentation files(the "Software"), to deal
//in the Software without restriction, including without limitation the rights
//to use, copy, modify, merge, publish, distribute, sublicense, and /or sell
//copies of the Software, and to permit persons to whom the Software is furnished
//to do so, subject to the following conditions :

//The above copyright notice and this permission notice shall be included in all copies or substantial portions of the Software.

//THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED,
//INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A
//PARTICULAR PURPOSE AND NONINFRINGEMENT.IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT
//HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION
//OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE
//SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.

using System.Globalization;
using System.Text.Json;
using BAnalyzerCore.Clients;
using BAnalyzerCore.DataStructures;

namespace BAnalyzerCore.Ollama;

/// <summary>
/// Outcome of a single tool call: the text to be sent back to the model
/// together with a short description of what has been done, to be shown to the user.
/// </summary>
/// <param name="Content">Text to be put into the conversation as a "tool" message.</param>
/// <param name="Summary">Human-readable description of the call.</param>
/// <param name="Success">Whether the requested data could be retrieved.</param>
/// <param name="IsLimitedByContext">
/// "True" if the model has got less than there is (or nothing), because the rest does not fit into its context.
/// </param>
public sealed record ToolCallResult(string Content, string Summary, bool Success, bool IsLimitedByContext = false)
{
    /// <summary>
    /// Builds a result reporting a failure to the model.
    /// </summary>
    /// <remarks>
    /// A failure is still an answer: the model is told what went wrong in the
    /// very place it expects the data, so that it can correct itself instead
    /// of being left waiting.
    /// </remarks>
    public static ToolCallResult Failure(string content, string summary, bool isLimitedByContext = false) =>
        new(content, summary, false, isLimitedByContext);
}

/// <summary>
/// How much of the context window of a model the result of a tool call is
/// allowed to occupy.
/// </summary>
/// <param name="MaxTokens">
/// The largest acceptable size of the result, in tokens, or "null" if the size
/// is not limited.
/// </param>
/// <remarks>
/// The context window is the scarcest resource of a conversation: a result
/// that does not fit is not reported as an error by the service, it silently
/// pushes the earlier messages (or itself) out of the sight of the model.
/// The default value of the structure stands for "not limited".
/// </remarks>
public readonly record struct ToolBudget(int? MaxTokens)
{
    /// <summary>
    /// The budget that does not limit anything.
    /// </summary>
    public static ToolBudget Unlimited => default;

    /// <summary>
    /// Indicates that the size of the result is limited.
    /// </summary>
    public bool IsLimited => MaxTokens.HasValue;

    /// <summary>
    /// Estimates the number of tokens the given text is going to occupy.
    /// </summary>
    /// <remarks>
    /// One token per character. That is what the tokenizers actually spend on
    /// the digits and the separators the tables of market data consist of
    /// (measured: 1.08 characters per token for a table of candles), while for
    /// an ordinary text it errs on the safe side.
    /// </remarks>
    public static int EstimateTokens(string text) => text?.Length ?? 0;

    /// <summary>
    /// Returns "true" if the given text fits into the budget.
    /// </summary>
    public bool Fits(string text) => !IsLimited || EstimateTokens(text) <= MaxTokens.Value;
}

/// <summary>
/// A single "tool" a model can be offered.
/// </summary>
/// <remarks>
/// Implementations are free to throw: the failure is turned into a
/// <see cref="ToolCallResult"/> by <see cref="ToolRegistry"/>, which also
/// makes sure that a tool is only ever given the calls addressed to it.
/// </remarks>
public interface ITool
{
    /// <summary>
    /// Returns the declaration of the tool, or "null" if it can't be offered
    /// at the moment (for example because the exchange does not report the
    /// values one of its parameters is restricted to).
    /// </summary>
    ToolDefinition GetDefinition();

    /// <summary>
    /// Serves the given <paramref name="call"/>, keeping the size of the
    /// result within the given <paramref name="budget"/>.
    /// </summary>
    Task<ToolCallResult> ExecuteAsync(ToolCall call, ToolBudget budget, CancellationToken ct);
}

/// <summary>
/// Serves the requests for the data that a model issues on its own.
/// </summary>
public interface IToolExecutor
{
    /// <summary>
    /// Returns the declarations of the tools to be offered to a model. Empty
    /// if there is nothing to offer.
    /// </summary>
    IReadOnlyList<ToolDefinition> GetToolDefinitions();

    /// <summary>
    /// Executes the given <paramref name="call"/> and returns the result to be
    /// reported back to the model. The result never exceeds the given
    /// <paramref name="budget"/>.
    /// </summary>
    Task<ToolCallResult> ExecuteAsync(ToolCall call, ToolBudget budget, CancellationToken ct);
}

/// <summary>
/// The set of tools a model is offered: collects their declarations and routes
/// each call to the tool it is addressed to.
/// </summary>
/// <remarks>
/// Everything that is the same for every tool lives here (the name lookup, the
/// guarantee that a call is always answered, the reporting of an unknown tool),
/// so that an individual <see cref="ITool"/> consists of nothing but its
/// declaration and the work it does.
/// </remarks>
public sealed class ToolRegistry : IToolExecutor
{
    private readonly IReadOnlyList<ITool> _tools;

    /// <summary>
    /// Constructor.
    /// </summary>
    public ToolRegistry(params ITool[] tools) =>
        _tools = tools?.Where(x => x != null).ToArray() ?? [];

    /// <inheritdoc/>
    public IReadOnlyList<ToolDefinition> GetToolDefinitions() =>
        _tools.Select(x => x.GetDefinition()).Where(x => x != null).ToArray();

    /// <inheritdoc/>
    /// <remarks>
    /// Never throws and never reports a failure by any means other than the
    /// returned record: a model must always get an answer it can react to,
    /// because an exception here would cost the user the entire conversation turn.
    /// </remarks>
    public async Task<ToolCallResult> ExecuteAsync(ToolCall call, ToolBudget budget, CancellationToken ct)
    {
        if (call == null)
            return ToolCallResult.Failure("The tool call is empty.", "Invalid tool call");

        var tool = Resolve(call.Name);

        if (tool == null)
            return ToolCallResult.Failure(
                $"There is no tool named \"{call.Name}\". {DescribeAvailableTools()}",
                $"Unknown tool \"{call.Name}\"");

        try
        {
            var result = await tool.ExecuteAsync(call, budget, ct).ConfigureAwait(false);

            // The tools are supposed to respect the budget on their own (only
            // they know how to give less without giving nonsense). This is the
            // safety net for the ones that could not or did not.
            return budget.Fits(result.Content) ? result : DescribeOverflow(result, budget);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception e)
        {
            return ToolCallResult.Failure($"The data could not be retrieved: {e.Message}",
                "Market data request failed");
        }
    }

    /// <summary>
    /// Builds the result that replaces the given one, which is too large for
    /// the given <paramref name="budget"/>.
    /// </summary>
    private static ToolCallResult DescribeOverflow(ToolCallResult result, ToolBudget budget) =>
        ToolCallResult.Failure(
            $"The requested data (about {ToolBudget.EstimateTokens(result.Content)} tokens) does not fit into " +
            $"what is left of the context of the conversation (about {budget.MaxTokens} tokens), so it was " +
            "not returned. Ask for less data or answer with the data you already have.",
            $"{result.Summary}: does not fit into the context", isLimitedByContext: true);

    /// <summary>
    /// Returns the tool with the given <paramref name="name"/> or "null" if
    /// there is none. Only the tools that are currently offered take part in
    /// the lookup: a model is not supposed to ask for anything else.
    /// </summary>
    private ITool Resolve(string name) => string.IsNullOrEmpty(name)
        ? null
        : _tools.FirstOrDefault(x => x.GetDefinition() is { } definition &&
                                     string.Equals(definition.Name, name.Trim(),
                                         StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Lists the tools the model can actually call, so that a mistaken name
    /// can be corrected on the next attempt.
    /// </summary>
    private string DescribeAvailableTools()
    {
        var names = GetToolDefinitions().Select(x => $"\"{x.Name}\"").ToArray();

        return names.Length == 0
            ? "There are no tools available."
            : $"The available tools are: {string.Join(", ", names)}.";
    }
}

/// <summary>
/// Utility methods to declare and read the arguments of the tool calls and to report what is wrong with them.
/// </summary>
public static class ToolArguments
{
    /// <summary>
    /// Returns the string value of the property with the given
    /// <paramref name="name"/> or "null" if there is no such property.
    /// </summary>
    public static string ReadString(JsonElement arguments, string name)
    {
        if (!TryGetProperty(arguments, name, out var property))
            return null;

        return property.ValueKind == JsonValueKind.String ? property.GetString() : null;
    }

    /// <summary>
    /// Returns the integer value of the property with the given
    /// <paramref name="name"/> or "null" if there is no such property.
    /// </summary>
    /// <remarks>
    /// Models are known to report numbers as strings, hence
    /// the extra parsing attempt.
    /// </remarks>
    public static int? ReadInt(JsonElement arguments, string name)
    {
        if (!TryGetProperty(arguments, name, out var property))
            return null;

        if (property.ValueKind == JsonValueKind.Number && property.TryGetInt32(out var number))
            return number;

        if (property.ValueKind == JsonValueKind.String &&
            int.TryParse(property.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
            return parsed;

        return null;
    }

    /// <summary>
    /// Name of the parameter with the trading pair, which is the same for all the tools.
    /// </summary>
    public const string SymbolParameterName = "symbol";

    /// <summary>
    /// Name of the parameter with the duration of a candle.
    /// </summary>
    public const string GranularityParameterName = "granularity";

    /// <summary>
    /// Declares the parameter with the trading pair; the <paramref name="purpose"/> says what it is needed for.
    /// </summary>
    public static ToolParameter SymbolParameter(string purpose) => new(SymbolParameterName, "string",
        $"Trading pair to {purpose}, for example \"BTCUSDT\" or \"ETHUSDT\".");

    /// <summary>
    /// Reads the trading pair. Returns "false" and the answer to the model if it is missing.
    /// </summary>
    /// <param name="arguments">The arguments of the call.</param>
    /// <param name="request">What is requested, to be shown to the user in the case of a failure.</param>
    /// <param name="symbol">The trading pair.</param>
    /// <param name="failure">The answer to the model or "null" if there is nothing to complain about.</param>
    public static bool TryReadSymbol(JsonElement arguments, string request, out string symbol,
        out ToolCallResult failure)
    {
        symbol = ReadString(arguments, SymbolParameterName)?.Trim().ToUpperInvariant();
        failure = string.IsNullOrEmpty(symbol) ? ToolCallResult.Failure(
            $"The {SymbolParameterName} argument is missing.", $"{request} without a symbol") : null;

        return failure == null;
    }

    /// <summary>
    /// Returns names of the granularities a model can choose from (empty if the exchange does not report any).
    /// </summary>
    public static string[] GetGranularityNames(IClientCached client) =>
        client?.Granularities?.Where(x => x.IsValid).Select(x => x.Name).ToArray() ?? [];

    /// <summary>
    /// Reads the duration of a candle. Returns "false" and the answer to the model if it is
    /// missing or not supported by the exchange.
    /// </summary>
    /// <param name="arguments">The arguments of the call.</param>
    /// <param name="client">The client of the exchange.</param>
    /// <param name="request">What is requested, to be shown to the user in the case of a failure.</param>
    /// <param name="granularity">The duration of a candle.</param>
    /// <param name="failure">The answer to the model or "null" if there is nothing to complain about.</param>
    public static bool TryReadGranularity(JsonElement arguments, IClientCached client, string request,
        out TimeGranularity granularity, out ToolCallResult failure)
    {
        var name = ReadString(arguments, GranularityParameterName)?.Trim();
        granularity = (client.Granularities ?? []).FirstOrDefault(x => x.IsValid &&
            string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase), TimeGranularity.Invalid);
        failure = granularity.IsValid ? null : ToolCallResult.Failure(
            $"The {GranularityParameterName} argument is missing or not supported. Supported values are: " +
            $"{string.Join(", ", GetGranularityNames(client))}.", $"{request} with an unsupported granularity");

        return failure == null;
    }

    /// <summary>
    /// Builds the answer to the model for the case when the exchange has not delivered the requested
    /// <paramref name="data"/> of the given <paramref name="symbol"/>.
    /// </summary>
    public static ToolCallResult NoData(string data, string symbol) => ToolCallResult.Failure(
        $"No {data} could be retrieved for \"{symbol}\". The trading pair may not exist on the exchange; " +
        "try a different one.", $"No {data} for {symbol}");

    /// <summary>
    /// Returns "true" if the arguments contain a property with the given
    /// <paramref name="name"/>.
    /// </summary>
    private static bool TryGetProperty(JsonElement arguments, string name, out JsonElement property)
    {
        if (arguments.ValueKind == JsonValueKind.Object)
            return arguments.TryGetProperty(name, out property);

        property = default;

        return false;
    }
}
