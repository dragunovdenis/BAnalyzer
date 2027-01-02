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

using System.Text;

namespace BAnalyzerCore.Ollama;

/// <summary>
/// Reports the progress of a conversation turn to whoever displays it.
/// </summary>
/// <remarks>
/// The turn is driven by <see cref="ChatTurnRunner"/>, which knows nothing
/// about the way it is presented. The methods are called from the thread the
/// turn is running on, so an implementation that touches a user interface is
/// responsible for marshalling them itself.
/// </remarks>
public interface IChatTurnObserver
{
    /// <summary>
    /// Called when a portion of the "reasoning" arrives.
    /// </summary>
    void OnThinking(string text);

    /// <summary>
    /// Called when a portion of the answer arrives.
    /// </summary>
    void OnContent(string text);

    /// <summary>
    /// Called when the model starts a new train of thought, i.e. when it
    /// reacts to the data it has just requested.
    /// </summary>
    void OnThinkingBreak();

    /// <summary>
    /// Called before the data requested by the model is retrieved.
    /// </summary>
    void OnToolCallStarted();

    /// <summary>
    /// Called once a request of the model for the data has been served.
    /// </summary>
    /// <param name="tool">The name of the tool as the model wrote it.</param>
    /// <param name="summary">What was requested, in short.</param>
    /// <param name="success">"True" if it could be served.</param>
    void OnToolCallCompleted(string tool, string summary, bool success);

    /// <summary>
    /// Called when more is known of what the turn costs: after each response of the model and each request for
    /// the data that has been served. Not called if the service does not report the figures.
    /// </summary>
    /// <param name="usage">What the turn has cost so far.</param>
    void OnUsageChanged(ChatTurnUsage usage);
}

/// <summary>
/// Why a model has got less data than it has asked for.
/// </summary>
public enum DataLimit
{
    /// <summary>
    /// It has got everything.
    /// </summary>
    None,

    /// <summary>
    /// The data is larger than the part of the context window a single request can occupy (see
    /// <see cref="ChatTurnRunner.MaxToolShare"/>).
    /// </summary>
    Request,

    /// <summary>
    /// The conversation has left less room than that.
    /// </summary>
    Conversation,
}

/// <summary>
/// What a conversation turn has cost.
/// </summary>
/// <param name="ContextTokens">
/// Number of tokens the conversation consists of once the turn is over, i.e.
/// how much of the context window is occupied.
/// </param>
/// <param name="ContextWindow">
/// Size of the context window the turn was run with, in tokens, or "null" if
/// it was left up to the service.
/// </param>
/// <param name="GeneratedTokens">Number of tokens generated in the course of the turn (reasoning included).</param>
/// <param name="GenerationDuration">Time it took to generate them.</param>
/// <param name="CutOff">
/// Indicates that the answer was cut short by a limit (most probably, of the
/// context window) rather than finished by the model.
/// </param>
/// <param name="DataLimit">
/// Tells whether some of the data the model has asked for did not fit into the context window, and why.
/// </param>
public sealed record ChatTurnUsage(int ContextTokens, int? ContextWindow, int GeneratedTokens,
    TimeSpan GenerationDuration, bool CutOff, DataLimit DataLimit = DataLimit.None)
{
    /// <summary>
    /// Number of tokens generated per second or zero if it can't be determined.
    /// </summary>
    public double TokensPerSecond => GenerationDuration > TimeSpan.Zero
        ? GeneratedTokens / GenerationDuration.TotalSeconds
        : 0;
}

/// <summary>
/// Outcome of a conversation turn.
/// </summary>
/// <param name="Answer">The answer of the model (empty if the turn failed).</param>
/// <param name="Error">Description of the failure or "null" if there was none.</param>
/// <param name="Usage">
/// What the turn has cost or "null" if the service has not reported it.
/// </param>
public sealed record ChatTurnResult(string Answer, string Error, ChatTurnUsage Usage = null)
{
    /// <summary>
    /// Indicates that the turn has produced an answer.
    /// </summary>
    public bool Success => Error == null && !string.IsNullOrWhiteSpace(Answer);
}

/// <summary>
/// Runs a single conversation turn: streams the answer of the model, serves
/// the requests for the market data it makes along the way and maintains the
/// conversation history accordingly.
/// </summary>
public sealed class ChatTurnRunner(IOllamaClient client, IToolExecutor toolExecutor)
{
    /// <summary>
    /// The largest number of times a model is allowed to request the data
    /// within a single conversation turn. Guards against a model that keeps
    /// asking for the data instead of answering.
    /// </summary>
    public const int MaxToolIterations = 25;

    /// <summary>
    /// The largest part of the context window a single request for the data
    /// is allowed to occupy.
    /// </summary>
    public const double MaxToolShare = 0.4;

    /// <summary>
    /// The smallest amount of room (in tokens) worth serving a request for the
    /// data with. With less than that left, the model is told to answer instead.
    /// </summary>
    /// <remarks>
    /// It has to cover the smallest useful result of any tool: the header of
    /// a table of candles alone takes about 500 tokens.
    /// </remarks>
    public const int MinToolTokens = 600;

    /// <summary>
    /// The note that is put into the conversation once the model has exhausted
    /// its budget of the data requests.
    /// </summary>
    internal const string BudgetExhaustedNote =
        "The limit of the market data requests per message has been reached. " +
        "Answer with the data you already have.";

    /// <summary>
    /// The note that is put into the conversation instead of the requested
    /// data once the context window has no room for it.
    /// </summary>
    internal const string ContextExhaustedNote =
        "The context of the conversation is almost full, so the request was not served. " +
        "Answer with the data you already have.";

    /// <summary>
    /// The error reported when the model has used up the room it had before
    /// producing a single word of the answer. What helps depends on the model, so that is left to whoever displays it.
    /// </summary>
    public const string CutOffError = "The model has reached the limit of its context before it could answer.";

    /// <summary>
    /// Returns the part of the given context window (in tokens) that is kept
    /// free of the market data, so that the model has room to reason and to answer.
    /// </summary>
    internal static int AnswerReserve(int contextWindow) => Math.Clamp(contextWindow / 4, 1024, 8192);

    /// <summary>
    /// Keeps track of what a turn costs, which is what the room left for the
    /// market data is derived from.
    /// </summary>
    private sealed class Ledger(int? contextWindow, IReadOnlyList<ChatMessage> history)
    {
        /// <summary>
        /// Size of the context window (in tokens) or "null" if it is not known.
        /// </summary>
        private int? _contextWindow = contextWindow is > 0 ? contextWindow : null;

        /// <summary>
        /// Size of the conversation (in tokens) as of the last response of the
        /// model. Until there is one, it can only be estimated.
        /// </summary>
        private int _contextTokens = history.Sum(x => ToolBudget.EstimateTokens(x.Content));

        /// <summary>
        /// Estimated size of what has been added to the conversation since.
        /// </summary>
        private int _pendingTokens;

        private int _generatedTokens;
        private TimeSpan _generationDuration;
        private bool _reported;

        /// <summary>
        /// Indicates that the last response was cut short by a limit.
        /// </summary>
        public bool CutOff { get; private set; }

        /// <summary>
        /// Indicates that the size of the context window is known.
        /// </summary>
        public bool KnowsContextWindow => _contextWindow.HasValue;

        /// <summary>
        /// Indicates that the service has been asked about the size of the
        /// context window already (whatever the outcome).
        /// </summary>
        public bool ContextWindowLookedUp { get; set; }

        /// <summary>
        /// Tells whether some of the requested data did not fit into the context window, and why.
        /// </summary>
        public DataLimit DataLimit { get; private set; }

        /// <summary>
        /// Takes into account that some of the requested data did not fit, for the given reason. That the
        /// conversation has used up the room outweighs the other reason.
        /// </summary>
        public void Register(DataLimit limit)
        {
            if (limit > DataLimit) DataLimit = limit;
        }

        /// <summary>
        /// Supplies the size of the context window found out in the course of
        /// the turn (the one the service has loaded the model with).
        /// </summary>
        public void SetContextWindow(int contextWindow)
        {
            if (contextWindow > 0) _contextWindow = contextWindow;
        }

        /// <summary>
        /// Takes the cost of a response of the model into account.
        /// </summary>
        /// <param name="usage">The figures reported by the service ("null" if none).</param>
        /// <param name="keptShare">
        /// The part of the response (from 0 to 1) that stays in the conversation.
        /// The reasoning does not: it is generated (and reported) together
        /// with the rest, but it is never sent back to the model.
        /// </param>
        public void Register(ChatUsage usage, double keptShare)
        {
            // A response without the figures leaves the estimates in force.
            if (usage == null)
            {
                CutOff = false;
                return;
            }

            _reported = true;
            _generatedTokens += usage.GeneratedTokens;
            _generationDuration += usage.GenerationDuration;
            CutOff = usage.IsCutOff;

            var keptTokens = (int)Math.Ceiling(usage.GeneratedTokens * Math.Clamp(keptShare, 0, 1));

            if (usage.PromptTokens > 0)
            {
                _contextTokens = usage.PromptTokens + keptTokens;
                _pendingTokens = 0;
            }
            else
            {
                // The size of the request is missing (a service is free to
                // leave a figure out), so what is known about the conversation
                // so far must not be thrown away: it merely grows.
                _pendingTokens += keptTokens;
            }
        }

        /// <summary>
        /// Takes a message added to the conversation (the result of a tool
        /// call) into account.
        /// </summary>
        public void Register(ChatMessage message) =>
            _pendingTokens += ToolBudget.EstimateTokens(message.Content);

        /// <summary>
        /// The room the result of the next tool call is allowed to occupy.
        /// </summary>
        public ToolBudget Budget
        {
            get
            {
                if (_contextWindow is not { } window)
                    return ToolBudget.Unlimited;

                return new ToolBudget(Math.Max(0, Math.Min(GetRoom(window), (int)(window * MaxToolShare))));
            }
        }

        /// <summary>
        /// What limits the result of the next tool call, should it not fit.
        /// </summary>
        public DataLimit NextLimit => _contextWindow is { } window && GetRoom(window) < (int)(window * MaxToolShare)
            ? DataLimit.Conversation : DataLimit.Request;

        /// <summary>
        /// Returns the room the conversation has left for the data in the context window of the given size.
        /// </summary>
        private int GetRoom(int window) => window - AnswerReserve(window) - _contextTokens - _pendingTokens;

        /// <summary>
        /// Indicates that there is no room left that is worth serving a
        /// request for the data with.
        /// </summary>
        public bool IsExhausted => Budget.MaxTokens < MinToolTokens;

        /// <summary>
        /// What the turn has cost so far or "null" if the service has not reported it.
        /// </summary>
        public ChatTurnUsage Usage => _reported
            ? new ChatTurnUsage(_contextTokens + _pendingTokens, _contextWindow, _generatedTokens,
                _generationDuration, CutOff, DataLimit)
            : null;
    }

    /// <summary>
    /// Tells the observer what the turn has cost so far, if that is known.
    /// </summary>
    private static void ReportUsage(Ledger ledger, IChatTurnObserver observer)
    {
        if (ledger.Usage is { } usage)
            observer.OnUsageChanged(usage);
    }

    /// <summary>
    /// Runs a turn against the given <paramref name="history"/>, which gets
    /// extended with everything the turn produces.
    /// </summary>
    /// <remarks>
    /// The history is restored to its original state if the turn fails, so that
    /// the conversation proceeds as if the turn had never happened: a model
    /// that sees its own half-produced answer tends to get confused by it.
    /// </remarks>
    public async Task<ChatTurnResult> RunAsync(string model, List<ChatMessage> history,
        IReadOnlyList<ToolDefinition> tools, ChatRequestOptions options, IChatTurnObserver observer,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(history);
        ArgumentNullException.ThrowIfNull(observer);

        // The exact state to return to if the turn does not work out. A count
        // of the added messages would not do, because the caller can prune the
        // history in the course of preparing the turn, which leaves any
        // count-based bookkeeping pointing at the wrong messages.
        var restorePoint = history.ToList();

        var answer = new StringBuilder();
        var ledger = new Ledger(options?.ContextWindow, history);
        string error = null;

        try
        {
            await RunIterationsAsync(model, history, tools, options, observer, answer, ledger, ct)
                .ConfigureAwait(false);

            // An answer that was cut off before it began is not a mere "empty
            // answer": the user can do something about it.
            if (ledger.CutOff && string.IsNullOrWhiteSpace(answer.ToString()))
                error = CutOffError;
        }
        catch (Exception e)
        {
            // Streaming is the one operation of the client that throws.
            error = Describe(e, ct);
        }

        var result = new ChatTurnResult(answer.ToString(), error, ledger.Usage);

        if (!result.Success)
        {
            history.Clear();
            history.AddRange(restorePoint);
        }
        else history.Add(new ChatMessage(ChatRoles.Assistant, result.Answer));

        return result;
    }

    /// <summary>
    /// Runs the turn until the model stops requesting the data (or runs out of
    /// the opportunities to do so).
    /// </summary>
    private async Task RunIterationsAsync(string model, List<ChatMessage> history,
        IReadOnlyList<ToolDefinition> tools, ChatRequestOptions options, IChatTurnObserver observer,
        StringBuilder answer, Ledger ledger, CancellationToken ct)
    {
        for (var iteration = 0; ; iteration++)
        {
            var calls = await StreamAsync(model, history, tools, options, observer, answer, ledger, ct)
                .ConfigureAwait(false);

            // There is no dedicated "the model wants a tool" terminator in the
            // protocol: a turn that requests the data ends exactly like a turn
            // that answers, so the decision is made on what has been collected.
            if (calls.Count == 0) return;

            // Only now: an answer that is complete is not given up anymore.
            ct.ThrowIfCancellationRequested();

            // The request must precede its results, otherwise the model can't
            // tell which answer belongs to which question. Only the calls are
            // attributed to it: the text produced so far is accounted for by
            // the answer as a whole and repeating it here would feed the model
            // its own words twice.
            history.Add(new ChatMessage(ChatRoles.Assistant, null, calls));

            var outOfIterations = iteration >= MaxToolIterations - 1;

            if (outOfIterations || ledger.IsExhausted)
            {
                // The budget is spent (be it the number of the requests or the
                // room in the context window): nothing is executed anymore
                // and the model is merely told why.
                var note = outOfIterations ? BudgetExhaustedNote : ContextExhaustedNote;

                foreach (var call in calls)
                    history.Add(new ChatMessage(ChatRoles.Tool, note, ToolName: call.Name));

                if (!outOfIterations)
                {
                    ledger.Register(DataLimit.Conversation);
                    ReportUsage(ledger, observer);
                }

                observer.OnThinkingBreak();

                // The final pass is made with the tools withheld, so that the
                // model is unable to ask for anything else and has to answer.
                // Merely telling it to stop would not do: the request that got
                // us here proves it is willing to ignore that.
                await StreamAsync(model, history, null, options, observer, answer, ledger, ct)
                    .ConfigureAwait(false);

                return;
            }

            await ExecuteCallsAsync(calls, history, observer, ledger, ct).ConfigureAwait(false);

            // What the model thinks next is a reaction to the data it has just
            // received, i.e. a new train of thought.
            observer.OnThinkingBreak();
        }
    }

    /// <summary>
    /// Finds out the size of the context window the service has loaded the
    /// given <paramref name="model"/> with, unless the size is known already.
    /// </summary>
    /// <remarks>
    /// When the size is left up to the service, it is still the service that
    /// knows it, and once a model has responded it is loaded for sure. Without
    /// that the data could not be limited at all, which on a service set up
    /// with a small window means losing it without a trace, and nobody could
    /// tell how full the window is. If the service does not tell, the data
    /// stays unlimited.
    /// </remarks>
    private async Task ResolveContextWindowAsync(string model, Ledger ledger, CancellationToken ct)
    {
        if (ledger.KnowsContextWindow || ledger.ContextWindowLookedUp) return;

        // Once per turn is enough: the window does not change while the
        // model stays loaded, and a service that did not tell will not.
        ledger.ContextWindowLookedUp = true;

        var running = await client.GetRunningModelsAsync(ct).ConfigureAwait(false);

        var loaded = running?.Models?.FirstOrDefault(x =>
            string.Equals(x.Name, model, StringComparison.OrdinalIgnoreCase));

        if (loaded?.ContextLength is > 0 and <= int.MaxValue)
            ledger.SetContextWindow((int)loaded.ContextLength.Value);
    }

    /// <summary>
    /// Returns the size (in characters) of the given tool calls as they are
    /// kept in the conversation.
    /// </summary>
    private static int Measure(IReadOnlyList<ToolCall> calls) => calls.Sum(x =>
        (x.Name?.Length ?? 0) +
        (x.Arguments.ValueKind == System.Text.Json.JsonValueKind.Undefined ? 0 : x.Arguments.GetRawText().Length));

    /// <summary>
    /// Streams a single response of the model, reporting it to the observer and
    /// returning the tool calls it has requested (if any).
    /// </summary>
    private async Task<IReadOnlyList<ToolCall>> StreamAsync(string model, IReadOnlyList<ChatMessage> history,
        IReadOnlyList<ToolDefinition> tools, ChatRequestOptions options, IChatTurnObserver observer,
        StringBuilder answer, Ledger ledger, CancellationToken ct)
    {
        var calls = new List<ToolCall>();
        ChatUsage usage = null;
        var thinkingLength = 0;
        var contentLength = 0;

        await foreach (var chunk in client.ChatStreamAsync(model, history, tools, options, ct).ConfigureAwait(false))
        {
            if (chunk.ToolCalls != null) calls.AddRange(chunk.ToolCalls);

            if (chunk.Usage != null) usage = chunk.Usage;

            if (!string.IsNullOrEmpty(chunk.Thinking))
            {
                observer.OnThinking(chunk.Thinking);
                thinkingLength += chunk.Thinking.Length;
            }

            if (string.IsNullOrEmpty(chunk.Content)) continue;

            observer.OnContent(chunk.Content);
            answer.Append(chunk.Content);
            contentLength += chunk.Content.Length;
        }

        // The service reports what has been generated as a single figure,
        // while only a part of it (everything but the reasoning) stays in the
        // conversation. The part is told by the lengths of the texts.
        var keptLength = contentLength + Measure(calls);
        var totalLength = keptLength + thinkingLength;

        ledger.Register(usage, totalLength > 0 ? (double)keptLength / totalLength : 1);
        await ResolveContextWindowAsync(model, ledger, ct).ConfigureAwait(false);
        ReportUsage(ledger, observer);

        return calls;
    }

    /// <summary>
    /// Serves the given requests of the model for the data and puts the results
    /// into the conversation.
    /// </summary>
    private async Task ExecuteCallsAsync(IReadOnlyList<ToolCall> calls, List<ChatMessage> history,
        IChatTurnObserver observer, Ledger ledger, CancellationToken ct)
    {
        foreach (var call in calls)
        {
            observer.OnToolCallStarted();

            var limit = ledger.NextLimit;

            // The room shrinks with every result, so a request that comes late
            // in a batch can find none left. It is still answered, because a
            // model must get a reply to everything it has asked for.
            var result = ledger.IsExhausted
                ? ToolCallResult.Failure(ContextExhaustedNote, "No room left in the context", isLimitedByContext: true)
                : await toolExecutor.ExecuteAsync(call, ledger.Budget, ct).ConfigureAwait(false);

            var message = new ChatMessage(ChatRoles.Tool, result.Content, ToolName: call.Name);

            history.Add(message);
            ledger.Register(message);

            if (result.IsLimitedByContext)
                ledger.Register(limit);

            // The data the model has chosen for itself is only trustworthy if
            // the choice is visible, hence it is always reported.
            observer.OnToolCallCompleted(call.Name, result.Summary, result.Success);
            ReportUsage(ledger, observer);
        }
    }

    /// <summary>
    /// Converts an exception thrown by the streaming method into a message for the user.
    /// </summary>
    private static string Describe(Exception e, CancellationToken ct)
    {
        if (e is OperationCanceledException)
            return ct.IsCancellationRequested ? "The request was canceled." : "The request timed out.";

        return e.Message;
    }
}
