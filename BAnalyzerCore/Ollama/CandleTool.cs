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
using System.Text;
using BAnalyzerCore.Clients;
using BAnalyzerCore.DataStructures;

namespace BAnalyzerCore.Ollama;

/// <summary>
/// Serves the requests for the candlestick data that a model issues on its own.
/// </summary>
public sealed class CandleTool : ITool
{
    /// <summary>
    /// Name of the tool exposed to the models.
    /// </summary>
    public const string ToolName = "get_candles";

    /// <summary>
    /// The largest number of candles a single call can deliver. A model is
    /// free to ask for more, in which case the request is satisfied partially
    /// (and the model is told so).
    /// </summary>
    public const int MaxCandlesPerCall = 2000;

    /// <summary>
    /// The number of candles to deliver if the model does not specify it.
    /// </summary>
    private const int DefaultCandleCount = 24;

    /// <summary>
    /// The smallest number of tokens a single candle can possibly occupy.
    /// Used to decide how many candles are worth fetching when the budget is
    /// limited: how many of them actually fit is only known once they are rendered.
    /// </summary>
    private const int MinTokensPerCandle = 20;

    /// <summary>
    /// The number of significant digits the prices are reported with.
    /// </summary>
    private const int PriceDigits = 5;

    /// <summary>
    /// The number of significant digits the volumes are reported with.
    /// </summary>
    private const int VolumeDigits = 4;

    /// <summary>
    /// The period beyond which the year can't be left out of the times of the
    /// candles without making them ambiguous.
    /// </summary>
    private static readonly TimeSpan MaxSpanWithoutYear = TimeSpan.FromDays(300);

    private readonly IClientCached _client;

    /// <summary>
    /// Constructor.
    /// </summary>
    public CandleTool(IClientCached client) => _client = client;

    private const string SymbolParameterName = "symbol";
    private const string GranularityParameterName = "granularity";
    private const string CountParameterName = "count";

    /// <summary>
    /// Returns the declaration of the tool to be offered to a model, or "null"
    /// if the exchange does not report any granularity to choose from.
    /// </summary>
    /// <remarks>
    /// The set of the granularities is taken from the exchange client, so the
    /// model is offered exactly the intervals that can actually be served. It
    /// is therefore unable to ask for anything unsupported, which removes a
    /// whole class of failures instead of handling it.
    /// </remarks>
    public ToolDefinition GetDefinition()
    {
        var granularities = _client?.Granularities?
            .Where(x => x.IsValid).Select(x => x.Name).ToArray();

        if (granularities == null || granularities.Length == 0)
            return null;

        return new ToolDefinition(ToolName,
            "Returns historical OHLC candlestick data for a crypto trading pair from the exchange. " +
            "Call it whenever the conversation requires actual market data, choosing the granularity " +
            "and the number of candles that suit the question: for example 24 candles of \"1h\" for the " +
            "last day, 30 candles of \"1d\" for the last month, or 52 candles of \"1w\" for the last year. " +
            "The tool can be called for any trading pair, including the ones the user has not mentioned. " +
            $"Use \"{IndicatorTool.ToolName}\" instead when it is the standard technical indicators (moving " +
            "averages, MACD, Bollinger Bands, RSI) that are needed rather than the candles themselves.",
            [
                new ToolParameter(SymbolParameterName, "string",
                    "Trading pair to retrieve the data for, for example \"BTCUSDT\" or \"ETHUSDT\"."),
                new ToolParameter(GranularityParameterName, "string",
                    "Duration of a single candle.", granularities),
                new ToolParameter(CountParameterName, "integer",
                    $"Number of the most recent candles to return, from 1 to {MaxCandlesPerCall}. Every " +
                    "candle occupies the context of the conversation, so ask for as few as the question " +
                    "requires and prefer a coarser granularity to a larger count. Fewer candles than " +
                    "requested are returned if they do not fit (the result says so).")
            ]);
    }

    /// <summary>
    /// Executes the given <paramref name="call"/> and returns the result to be
    /// reported back to the model.
    /// </summary>
    public async Task<ToolCallResult> ExecuteAsync(ToolCall call, ToolBudget budget, CancellationToken ct)
    {
        var symbol = ToolArguments.ReadString(call.Arguments, SymbolParameterName)?.Trim().ToUpperInvariant();

        if (string.IsNullOrEmpty(symbol))
            return ToolCallResult.Failure($"The {SymbolParameterName} argument is missing.",
                "Market data request without a symbol");

        var granularity = ResolveGranularity(ToolArguments.ReadString(call.Arguments, GranularityParameterName));

        if (!granularity.IsValid)
            return ToolCallResult.Failure(
                $"The {GranularityParameterName} argument is missing or not supported. Supported values are: " +
                $"{string.Join(", ", _client.Granularities.Where(x => x.IsValid).Select(x => x.Name))}.",
                "Market data request with an unsupported granularity");

        var requested = ToolArguments.ReadInt(call.Arguments, CountParameterName) ?? DefaultCandleCount;
        var count = Math.Clamp(requested, 1, MaxCandlesPerCall);

        // There is no point in fetching the candles that can't possibly fit.
        if (budget.MaxTokens is { } maxTokens)
            count = Math.Clamp(maxTokens / MinTokensPerCandle, 1, count);

        var end = DateTime.UtcNow;
        var begin = end - granularity.Span * count;

        var (sticks, success) = await _client.GetKLinesAsync(symbol, granularity,
            begin, end, ensureLatestData: true).ConfigureAwait(false);

        if (!success || sticks == null)
            return ToolCallResult.Failure($"No data could be retrieved for \"{symbol}\". The trading pair may not exist " +
                                          "on the exchange; try a different one.", $"No data for {symbol}");

        var valid = sticks.Where(x => x != null && !x.IsInvalid())
            .OrderBy(x => x.OpenTime).TakeLast(count).ToArray();

        if (valid.Length == 0)
            return ToolCallResult.Failure($"No candlestick data is available for \"{symbol}\" at the \"{granularity.Name}\" " +
                                          "granularity.", $"No data for {symbol}");

        var (content, rendered) = Render(symbol, granularity, valid, requested, budget);

        if (rendered == 0)
            return ToolCallResult.Failure(
                "Not a single candle fits into what is left of the context of the conversation. " +
                "Answer with the data you already have.", $"{symbol}: no room left in the context");

        return new ToolCallResult(content,
            $"{symbol}: {rendered} × {granularity.Name}" +
            (rendered < valid.Length ? " (limited by the context)" : string.Empty), true);
    }

    /// <summary>
    /// Renders the most recent of the given candles as a compact table: as many
    /// of them as the given <paramref name="budget"/> allows. Returns the text
    /// together with the number of the candles it contains.
    /// </summary>
    /// <remarks>
    /// The table is what occupies the context of a model, and a tokenizer
    /// spends about a token on every digit and separator of it. Hence the
    /// compact form: a comma instead of a padded separator, five significant
    /// digits, and no year where it can't be mistaken (it is given in the
    /// header anyway). That takes about 40 tokens per candle instead of 60
    /// (a few more for the prices and the volumes of six digits and longer,
    /// which are reported in full rather than in the scientific notation).
    /// </remarks>
    private static (string Content, int Rendered) Render(string symbol, TimeGranularity granularity,
        IReadOnlyList<KLine> candles, int requested, ToolBudget budget)
    {
        var c = CultureInfo.InvariantCulture;

        // The year is only worth its tokens if the candles can't be told apart without it.
        var timeFormat = granularity.Span >= TimeSpan.FromDays(1) ? "yyyy-MM-dd" :
            candles[^1].OpenTime - candles[0].OpenTime > MaxSpanWithoutYear ? "yyyy-MM-dd HH:mm" : "MM-dd HH:mm";

        var rows = candles.Select(stick => $"{stick.OpenTime.ToString(timeFormat, c)}," +
                                           $"{ToolArguments.FormatSignificant(stick.OpenPrice, PriceDigits)}," +
                                           $"{ToolArguments.FormatSignificant(stick.HighPrice, PriceDigits)}," +
                                           $"{ToolArguments.FormatSignificant(stick.LowPrice, PriceDigits)}," +
                                           $"{ToolArguments.FormatSignificant(stick.ClosePrice, PriceDigits)}," +
                                           $"{ToolArguments.FormatSignificant(stick.Volume, VolumeDigits)}").ToArray();

        // The header is built for a given number of rows, because what it says
        // depends on how many of them have made it into the table.
        string BuildHeader(int rendered)
        {
            var first = candles[candles.Count - rendered];
            var builder = new StringBuilder();

            // The culture is given explicitly: the current one can have a
            // calendar or a time separator of its own, and the rows (which
            // rely on this line for the year) are always invariant.
            const string headerTimeFormat = "yyyy-MM-dd HH:mm";

            builder.AppendLine($"{symbol}: {rendered} {granularity.Name} candles, oldest first, opened from " +
                               $"{first.OpenTime.ToString(headerTimeFormat, c)} to " +
                               $"{candles[^1].OpenTime.ToString(headerTimeFormat, c)} UTC.");

            if (requested > MaxCandlesPerCall)
                builder.AppendLine($"Note: {requested} candles were requested, but a single call returns at most " +
                                   $"{MaxCandlesPerCall}.");

            if (rendered < Math.Min(requested, MaxCandlesPerCall) && rendered < candles.Count)
                builder.AppendLine($"Note: only the {rendered} most recent candles are listed below, because " +
                                   "that is all that fits into what is left of the context of the conversation. " +
                                   "Use a coarser granularity to cover a longer period.");

            builder.AppendLine("This is historical OHLC candlestick data from the exchange, not a raw trade tape: " +
                               "there are no individual trades, order book snapshots or tick data here.");
            builder.AppendLine($"open_time_utc ({timeFormat}),open,high,low,close,volume");

            return builder.ToString();
        }

        var rendered = rows.Length;

        if (budget.MaxTokens is { } maxTokens)
        {
            // The header of a truncated table is the longest one, so it is
            // the one to reserve the room for. It mentions the number of the
            // rows twice, and that number can be longer than the "1" used here.
            var room = maxTokens - ToolBudget.EstimateTokens(BuildHeader(1)) -
                       2 * rows.Length.ToString(c).Length;
            rendered = 0;

            // The most recent candles are the ones to keep.
            for (var i = rows.Length - 1; i >= 0; i--)
            {
                room -= ToolBudget.EstimateTokens(rows[i]) + Environment.NewLine.Length;

                if (room < 0) break;

                rendered++;
            }
        }

        if (rendered == 0)
            return (string.Empty, 0);

        var text = BuildHeader(rendered) + string.Join(Environment.NewLine, rows[^rendered..]);

        return (text, rendered);
    }

    /// <summary>
    /// Returns the granularity with the given <paramref name="name"/> or an
    /// invalid one if the exchange does not support it.
    /// </summary>
    private TimeGranularity ResolveGranularity(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || _client.Granularities == null)
            return TimeGranularity.Invalid;

        return _client.Granularities.FirstOrDefault(x => x.IsValid &&
            string.Equals(x.Name, name.Trim(), StringComparison.OrdinalIgnoreCase), TimeGranularity.Invalid);
    }
}
