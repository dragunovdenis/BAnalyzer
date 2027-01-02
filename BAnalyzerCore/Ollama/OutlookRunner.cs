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

using BAnalyzerCore.Clients;

namespace BAnalyzerCore.Ollama;

/// <summary>
/// How far a regular run is.
/// </summary>
/// <param name="Number">The number of the question that is being asked, from 1 on.</param>
/// <param name="Total">The number of questions.</param>
/// <param name="Question">The question.</param>
public sealed record OutlookRunProgress(int Number, int Total, OutlookQuestion Question);

/// <summary>
/// How a regular run has ended.
/// </summary>
public enum OutlookRunEnd
{
    /// <summary>
    /// Every question was asked, except those for models the Ollama service does not have.
    /// </summary>
    Finished,

    /// <summary>
    /// The run was stopped.
    /// </summary>
    Stopped,

    /// <summary>
    /// Some models could not be asked, because the Ollama service has not said whether they can be used.
    /// </summary>
    Incomplete,

    /// <summary>
    /// The Ollama service could not be reached, so nothing was asked.
    /// </summary>
    ServiceUnavailable,

    /// <summary>
    /// The Ollama service could not be reached any more after a question had been sent.
    /// </summary>
    ServiceLost,

    /// <summary>
    /// The journal can't be saved.
    /// </summary>
    JournalFailed,
}

/// <summary>
/// What a regular run has done.
/// </summary>
/// <param name="End">How the run has ended.</param>
/// <param name="Questions">The number of questions there were to ask.</param>
/// <param name="Asked">The number of questions that were asked.</param>
/// <param name="Recorded">The number of outlooks that were recorded.</param>
/// <param name="Missing">The number of outlooks that were asked for and not given in a usable form.</param>
/// <param name="Notes">What went wrong, in sentences.</param>
public sealed record OutlookRunResult(OutlookRunEnd End, int Questions, int Asked, int Recorded, int Missing,
    IReadOnlyList<string> Notes)
{
    /// <summary>
    /// Returns what the run has done, in sentences.
    /// </summary>
    public string Describe()
    {
        if (Questions == 0)
            return "There is nothing left to ask today.";

        var end = End switch
        {
            OutlookRunEnd.Finished => Asked == 0 ? "Nothing was asked" : "Finished",
            OutlookRunEnd.Stopped => "Stopped",
            OutlookRunEnd.Incomplete => "Not finished: the Ollama service has not answered for every model",
            OutlookRunEnd.ServiceUnavailable => "Nothing was asked: the Ollama service can't be reached",
            OutlookRunEnd.ServiceLost => "Stopped: the Ollama service can't be reached any more",
            _ => "Stopped: the journal could not be saved",
        };

        var counts = Asked == 0 ? string.Empty
            : $" Questions asked: {Asked} of {Questions}. Outlooks recorded: {Recorded}" +
              (Missing > 0 ? $", not given in a usable form: {Missing}" : string.Empty) + ".";

        return end + "." + counts + string.Concat(Notes.Select(x => "\n" + x));
    }
}

/// <summary>
/// The regular run of outlooks: asks each of the chosen models the same questions about the same coins and
/// horizons and records the outlooks in the journal, so that there is something to compare the models by.
/// </summary>
/// <remarks>
/// Every question is a conversation of its own, with the instruction and the tools of the AI Helper: no
/// answer depends on one before it. An answer is recorded as soon as it is there, so a run that is stopped
/// keeps what it has. One runner is used for all the runs: it remembers what it has asked on a day, and where
/// the service was lost. Runs must not overlap.
/// </remarks>
/// <param name="ollama">The Ollama service.</param>
/// <param name="createAgent">Creates the agent of a new conversation.</param>
/// <param name="journal">The journal.</param>
/// <param name="client">The exchange the prices are fetched from.</param>
/// <param name="gate">Makes way for the user.</param>
/// <param name="time">The clock.</param>
public sealed class OutlookRunner(IOllamaClient ollama, Func<AiAgent> createAgent, VerdictJournal journal,
    IClientCached client, OutlookRunGate gate, TimeProvider time)
{
    /// <summary>
    /// How often the service can be lost at a question on one day before the daily run gives the question up:
    /// it may be what takes the service down.
    /// </summary>
    internal const int MaxLosses = 3;

    /// <summary>
    /// How often the service was lost on <see cref="_day"/> at a question to a model about a coin.
    /// </summary>
    private readonly Dictionary<(string Model, string Symbol), int> _losses = new();

    /// <summary>
    /// What was asked on <see cref="_day"/>, whatever has come of it.
    /// </summary>
    private readonly HashSet<(string Model, string Symbol, TimeSpan Horizon)> _asked = new();

    /// <summary>
    /// The day of the latest run.
    /// </summary>
    private DateTime _day;

    /// <summary>
    /// How long an answer is waited for. A model that has not finished by then is probably caught in a loop.
    /// </summary>
    public TimeSpan AnswerTimeout { get; init; } = TimeSpan.FromMinutes(10);

    /// <summary>
    /// Asks the questions of the given plan that the run of the given day has not asked yet, and records the
    /// outlooks. Never throws, also not if it is cancelled.
    /// </summary>
    /// <param name="plan">What to ask.</param>
    /// <param name="day">The day (local time) the run belongs to, also if it goes on past midnight.</param>
    /// <param name="isByUser">"True" if the user has started the run: it asks again what was asked on the day
    /// and not answered in a usable form. The daily run does not, or its retries would ask it all day.</param>
    /// <param name="getOptions">Returns the settings the given model is run with; or "null".</param>
    /// <param name="progress">Is told which question is being asked; or "null".</param>
    /// <param name="cancellationToken">Stops the run.</param>
    public async Task<OutlookRunResult> RunAsync(OutlookPlan plan, DateTime day, bool isByUser,
        Func<string, ChatRequestOptions> getOptions, IProgress<OutlookRunProgress> progress,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(plan);

        if (_day != day)
        {
            _day = day;
            _losses.Clear();
            _asked.Clear();
        }

        // Another instance of the application can have asked some of today's questions since the journal was read.
        // And what an earlier run could not save would be lost with the program, and counts as answered here.
        string failure = null;

        try
        {
            journal.Refresh();

            if (journal.HasUnsavedChanges)
                journal.Save();
        }
        catch (Exception e)
        {
            failure = e.Message;
        }

        // The questions the service was lost at come last, so that they do not keep the others from being asked.
        var questions = plan.GetOpenQuestions(journal.Records, day).Select(x => isByUser ? x : x with
        {
            Horizons = x.Horizons.Where(y => !_asked.Contains((x.Model, x.Symbol, y.Length))).ToArray(),
        }).Where(x => x.Horizons.Count > 0).OrderBy(GetLosses).ToArray();
        var (asked, recorded, missing) = (0, 0, 0);
        var notes = new List<string>();

        OutlookRunResult End(OutlookRunEnd end) => new(end, questions.Length, asked, recorded, missing, notes);

        if (failure != null)
        {
            notes.Add(failure);
            return End(OutlookRunEnd.JournalFailed);
        }

        if (questions.Length == 0)
            return End(OutlookRunEnd.Finished);

        try
        {
            var found = await ollama.TryGetModelsAsync(cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();

            if (!found.Available)
                return End(OutlookRunEnd.ServiceUnavailable);

            // A model whose abilities the service has not told can be usable: that is asked again later.
            var models = questions.Select(x => x.Model).Distinct()
                .ToDictionary(x => x, x => found.Models.FirstOrDefault(y => y.Name == x));
            var usable = models.Where(x => x.Value?.Capabilities is { } caps && AiAgent.IsChatModel(caps))
                .Select(x => x.Key).ToHashSet();
            var isComplete = models.Values.All(x => x == null || x.Capabilities != null);

            notes.AddRange(models.Where(x => !usable.Contains(x.Key)).Select(x => $"{x.Key} was not asked: " +
                (x.Value == null ? "it is not on the server."
                    : x.Value.Capabilities == null ? "the server has not said whether it can be used."
                    : "it can't use the market data or think.")));

            for (var i = 0; i < questions.Length; i++)
            {
                var question = questions[i];

                if (!usable.Contains(question.Model))
                    continue;

                if (!isByUser && GetLosses(question) >= MaxLosses)
                {
                    notes.Add($"{question.Model}, {question.Symbol}: given up for today, because the Ollama service " +
                              $"was lost at this question {MaxLosses} times.");
                    continue;
                }

                var (reading, problem) = await AskAsync(question, getOptions?.Invoke(question.Model),
                    () => progress?.Report(new OutlookRunProgress(i + 1, questions.Length, question)),
                    cancellationToken).ConfigureAwait(false);

                // A failure of the service would repeat itself with every question that is left. Those are
                // asked when the service is back, and so is this one.
                if (reading == null && !(await ollama.TryGetModelsAsync(cancellationToken).ConfigureAwait(false))
                        .Available)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    _losses[(question.Model, question.Symbol)] = GetLosses(question) + 1;
                    notes.Add($"The service was lost at the question to {question.Model} about {question.Symbol}.");
                    return End(OutlookRunEnd.ServiceLost);
                }

                asked++;
                _asked.UnionWith(question.Horizons.Select(x => (question.Model, question.Symbol, x.Length)));
                var count = 0;

                if (reading != null)
                    try
                    {
                        count = (await VerdictScorer.RecordAsync(journal, client, question.Model,
                                time.GetUtcNow().UtcDateTime, question.Text, reading, day)
                            .ConfigureAwait(false)).Count;
                    }
                    catch (Exception e)
                    {
                        notes.Add(e.Message);
                        return End(OutlookRunEnd.JournalFailed);
                    }

                recorded += count;
                missing += question.Horizons.Count - count;

                if (count < question.Horizons.Count)
                    notes.Add($"{question.Model}, {question.Symbol}: " +
                              (problem ?? reading.Lines.FirstOrDefault(x => x.Verdict == null)?.Problem ??
                                  "the answer states no outlook for what was asked."));
            }

            return End(isComplete ? OutlookRunEnd.Finished : OutlookRunEnd.Incomplete);
        }
        catch (Exception) when (cancellationToken.IsCancellationRequested)
        {
            return End(OutlookRunEnd.Stopped);
        }
        catch (Exception e)
        {
            notes.Add(e.Message);
            return End(OutlookRunEnd.Stopped);
        }
    }

    /// <summary>
    /// Returns how often the service was lost at the given question.
    /// </summary>
    private int GetLosses(OutlookQuestion question) => _losses.GetValueOrDefault((question.Model, question.Symbol));

    /// <summary>
    /// Asks the given question as soon as the user does not wait for an answer, and again if the user begins to
    /// wait for one meanwhile (see <see cref="OutlookRunGate"/>). Returns what <see cref="TryAskAsync"/> returns.
    /// </summary>
    private async Task<(VerdictReading Reading, string Problem)> AskAsync(OutlookQuestion question,
        ChatRequestOptions options, Action onAsked, CancellationToken cancellationToken)
    {
        while (true)
        {
            var interruption = await gate.EnterAsync(cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            onAsked();

            using var attempt = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, interruption);
            var result = await TryAskAsync(question, options, attempt.Token).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();

            if (result.Reading != null || !interruption.IsCancellationRequested)
                return result;
        }
    }

    /// <summary>
    /// Asks the given question and returns the verdict lines of the answer that belong to it: a verdict for
    /// another coin or horizon is none of the same outlooks every model is asked for. Returns "null" and the
    /// problem if there is no answer, also if that is because of a cancellation.
    /// </summary>
    private async Task<(VerdictReading Reading, string Problem)> TryAskAsync(OutlookQuestion question,
        ChatRequestOptions options, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(AnswerTimeout);

        AiTurnResult result;

        try
        {
            result = await createAgent().SendAsync(question.Model, question.Text, options, SilentObserver.Instance,
                timeout.Token).ConfigureAwait(false);
        }
        catch (Exception e)
        {
            return (null, timeout.IsCancellationRequested ? DescribeTimeout() : e.Message);
        }

        if (!result.Success)
            return (null, timeout.IsCancellationRequested ? DescribeTimeout()
                : result.ToolsUnavailable ? "the model can't be given the market data."
                : result.Error ?? "the answer is empty.");

        // One outlook for each horizon that was asked for, in case the answer names one in two ways.
        var lines = result.Verdicts.Lines;
        var wanted = question.Horizons.Select(x => lines.FirstOrDefault(y => y.Verdict != null &&
            y.Verdict.Symbol == question.Symbol && x.Matches(y.Verdict.Horizon))).ToHashSet();

        return (result.Verdicts with
        {
            Lines = lines.Where(x => x.Verdict == null || wanted.Contains(x)).ToArray(),
        }, null);
    }

    /// <summary>
    /// Says that the answer was not finished in time.
    /// </summary>
    private string DescribeTimeout() => $"no answer within {AnswerTimeout.TotalMinutes:0} minutes.";

    /// <summary>
    /// Follows a conversation nobody reads.
    /// </summary>
    private sealed class SilentObserver : IChatTurnObserver
    {
        /// <summary>
        /// The only instance.
        /// </summary>
        public static SilentObserver Instance { get; } = new();

        /// <inheritdoc/>
        public void OnThinking(string text) { }

        /// <inheritdoc/>
        public void OnContent(string text) { }

        /// <inheritdoc/>
        public void OnThinkingBreak() { }

        /// <inheritdoc/>
        public void OnToolCallStarted() { }

        /// <inheritdoc/>
        public void OnToolCallCompleted(string tool, string summary, bool success) { }

        /// <inheritdoc/>
        public void OnUsageChanged(ChatTurnUsage usage) { }
    }
}
