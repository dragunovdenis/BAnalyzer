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

using System.Collections.Concurrent;

namespace BAnalyzerCore.Prediction.Search;

/// <summary>
/// Progress of a search.
/// </summary>
/// <param name="Round">The current (1-based) round; the final comparison follows the last one.</param>
/// <param name="Completed">Number of completed trainings of the round.</param>
/// <param name="Total">Number of trainings in the round.</param>
public sealed record SearchProgress(int Round, int Completed, int Total);

/// <summary>
/// Searches for hyper-parameters by training many candidates in parallel and eliminating the weak ones in rounds
/// (see "docs/rnn-hyperparameter-search-design.md").
/// </summary>
public static class HyperParameterSearch
{
    /// <summary>
    /// Number of the round of the final comparison in <see cref="SearchProgress"/>.
    /// </summary>
    public const int FinalRound = 5;

    /// <summary>
    /// Runs (or continues) the given search. Returns "false" if it has been cancelled; the completed trainings are
    /// kept in <paramref name="state"/>, so the search can be continued later. The result does not depend on
    /// the number of threads and on interruptions.
    /// </summary>
    /// <param name="state">State of the search.</param>
    /// <param name="data">Data built for the candidates and the options of <paramref name="state"/>.</param>
    /// <param name="threadCount">Number of nets trained in parallel.</param>
    /// <param name="save">Called (never concurrently) after each training to persist the state; can be "null".</param>
    /// <param name="progress">Progress; can be "null".</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public static bool Run(SearchState state, SearchData data, int threadCount, Action<SearchState> save,
        IProgress<SearchProgress> progress, CancellationToken cancellationToken)
    {
        Prepare(state, data);

        for (var round = 0; round < FinalRound - 1; round++)
        {
            if (round == 2 && !state.IsRefined)
            {
                state.Refine(SearchRanking.SelectParents(state));
                save?.Invoke(state);
            }

            var trainings = SearchRanking.PlanRounds(state)[round];
            var completed = state.Trials.Select(x => (x.Candidate, x.Fold, x.SeedIndex)).ToHashSet();
            var pending = trainings.Where(x => !completed.Contains(x)).OrderByDescending(x => Cost(state.Candidates[x.Candidate])).ToArray();
            var done = trainings.Length - pending.Length;
            progress?.Report(new SearchProgress(round + 1, done, trainings.Length));

            var trainedAll = RunParallel(pending, threadCount, (x, token) => Train(state, data, x.Candidate, x.Fold, x.SeedIndex, token),
                trial =>
                {
                    state.Trials.Add(trial);
                    save?.Invoke(state);
                    progress?.Report(new SearchProgress(round + 1, ++done, trainings.Length));
                }, cancellationToken);

            if (!trainedAll)
                return false;
        }

        return true;
    }

    /// <summary>
    /// Compares the winner of a completed search with the current settings on the holdout and stores the outcome in
    /// <paramref name="state"/>. Returns the trained nets of the winner, one per seed, or "null" if cancelled.
    /// </summary>
    public static IReadOnlyList<TrainingResult> CompareOnHoldout(SearchState state, SearchData data, int threadCount,
        Action<SearchState> save, IProgress<SearchProgress> progress, CancellationToken cancellationToken)
    {
        Prepare(state, data);
        var winner = SearchRanking.FindWinner(state) ?? throw new InvalidOperationException("The search is not complete");
        var trainings = new[] { winner, 0 }.Distinct()
            .SelectMany(id => Enumerable.Range(0, state.Options.FinalSeedCount).Select(seed => (Id: id, Seed: seed))).ToArray();
        var results = new Dictionary<(int Id, int Seed), (TrainingResult Training, Score Score)>();
        progress?.Report(new SearchProgress(FinalRound, 0, trainings.Length));

        var trainedAll = RunParallel(trainings, threadCount, (x, token) =>
        {
            var candidate = state.Candidates[x.Id];
            var dataset = data.BuildFinal(candidate);
            var result = RnnTrainer.Train(dataset, SearchOptions.WithSeed(candidate.Training, x.Seed), null, token);
            return (Key: x, Result: result, Score: ComputeScore(state.Options, data, dataset, result, SearchOptions.HoldoutBlockCount));
        }, x =>
        {
            results.Add(x.Key, (x.Result, x.Score));
            progress?.Report(new SearchProgress(FinalRound, results.Count, trainings.Length));
        }, cancellationToken);

        if (!trainedAll)
            return null;

        if (results.Values.Any(x => x.Score == null))
            throw new InvalidOperationException("Some of the final trainings have diverged");

        (TrainingResult Training, Score Score)[] Select(int id) =>
            Enumerable.Range(0, state.Options.FinalSeedCount).Select(seed => results[(id, seed)]).ToArray();

        var first = Select(winner);
        var second = Select(0);
        var comparison = PairedComparison.Create(SearchRanking.AverageBlocks(first.Select(x => x.Score.BlockSkills)),
            SearchRanking.AverageBlocks(second.Select(x => x.Score.BlockSkills)),
            SeedVariance(first) + SeedVariance(second));

        state.Final = new FinalComparison
        {
            Winner = winner,
            HoldoutBegin = data.HoldoutBegin,
            HoldoutEnd = data.HoldoutEnd,
            WinnerResults = first.Select(ToHoldoutResult).ToArray(),
            BaselineResults = second.Select(ToHoldoutResult).ToArray(),
            Difference = comparison.Difference,
            StandardError = comparison.StandardError,
        };
        save?.Invoke(state);
        return first.Select(x => x.Training).ToArray();

        static double SeedVariance((TrainingResult, Score Score)[] results) =>
            PairedComparison.Variance(results.Select(x => x.Score.BlockSkills.Average()).ToArray()) / results.Length;

        static HoldoutResult ToHoldoutResult((TrainingResult Training, Score Score) x) => new()
        {
            Skill = x.Score.BlockSkills.Average(),
            RawSkill = x.Training.TestReport.LogLossSkill,
            Accuracy = x.Training.TestReport.Accuracy.Value,
            Auc = x.Training.TestReport.Auc,
            BacktestReturn = x.Training.TestReport.Backtest.LongShortReturn,
            BacktestTrades = x.Training.TestReport.Backtest.LongShortTrades,
            ScoredBacktestReturn = x.Score.Report.Backtest.LongShortReturn,
            ScoredBacktestTrades = x.Score.Report.Backtest.LongShortTrades,
        };
    }

    /// <summary>
    /// Checks that the state and the data belong together.
    /// </summary>
    private static void Prepare(SearchState state, SearchData data)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(data);

        if (state.NativeSinglePrecision != Rnn.IsNativeSinglePrecision)
            throw new InvalidOperationException("The search was started with a native library of a different precision");

        state.DataSignature ??= data.Signature;

        if (state.DataSignature != data.Signature)
            throw new InvalidOperationException($"The search was started with different data ({state.DataSignature})");
    }

    /// <summary>
    /// Trains the given candidate and scores it; returns "null" if cancelled.
    /// </summary>
    private static TrialResult Train(SearchState state, SearchData data, int id, int fold, int seedIndex, CancellationToken token)
    {
        var candidate = state.Candidates[id];
        var dataset = data.BuildFold(candidate, fold);
        var result = RnnTrainer.Train(dataset, SearchOptions.WithSeed(candidate.Training, seedIndex), null, token);

        return new TrialResult
        {
            Candidate = id,
            Fold = fold,
            SeedIndex = seedIndex,
            BlockSkills = ComputeScore(state.Options, data, dataset, result, SearchOptions.BlockCount)?.BlockSkills,
            RawSkill = result.TestReport?.LogLossSkill ?? double.NaN,
            Accuracy = result.TestReport?.Accuracy.Value ?? double.NaN,
            BestEpoch = result.BestEpoch,
            Seconds = result.Elapsed.TotalSeconds,
        };
    }

    /// <summary>
    /// Score of a net on the test segment of its dataset.
    /// </summary>
    /// <param name="BlockSkills">Log-loss skills on equal blocks of the segment.</param>
    /// <param name="Report">Evaluation of the scored probabilities.</param>
    private sealed record Score(double[] BlockSkills, DirectionReport Report);

    /// <summary>
    /// Scores the best net on the given number of blocks of the test segment (returns "null" if there is no net).
    /// The correction of the confidence uses only the validation segment and the past of the test segment.
    /// </summary>
    private static Score ComputeScore(SearchOptions options, SearchData searchData, PredictionDataset data, TrainingResult result, int blockCount)
    {
        if (!result.HasNet)
            return null;

        using var net = Rnn.Deserialize(result.BestNet);
        var test = searchData.Predict(net, data, data.Test);
        var corrected = options.ScoreCorrected
            ? CorrectedEvaluation.Create(searchData.Predict(net, data, data.Validation), test) : null;
        var losses = (corrected?.PUp ?? test.PUp).Select((p, i) => DirectionEvaluator.CrossEntropy(p, test.Labels[i])).ToArray();

        return new Score(PairedComparison.BlockMeans(losses, blockCount).Select(x => 1 - x / result.TestReport.BaselineLogLoss).ToArray(),
            corrected?.Report ?? result.TestReport);
    }

    /// <summary>
    /// Relative duration of an epoch of the given candidate.
    /// </summary>
    private static double Cost(Candidate candidate) => (double)candidate.Depth * candidate.WeightCount;

    /// <summary>
    /// Processes the given items on dedicated threads of reduced priority; <paramref name="complete"/> is called under
    /// a lock. Results of the items interrupted by the cancellation are dropped, and then "false" is returned.
    /// </summary>
    private static bool RunParallel<T, R>(IEnumerable<T> items, int threadCount, Func<T, CancellationToken, R> process,
        Action<R> complete, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(threadCount, 1);
        var queue = new ConcurrentQueue<T>(items);
        var completionLock = new object();
        using var failure = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

        var workers = Enumerable.Range(0, Math.Min(threadCount, queue.Count)).Select(_ => Task.Factory.StartNew(() =>
        {
            Thread.CurrentThread.Priority = ThreadPriority.BelowNormal;

            try
            {
                while (!failure.IsCancellationRequested && queue.TryDequeue(out var item))
                {
                    var result = process(item, failure.Token);

                    // The training might have been interrupted.
                    if (failure.IsCancellationRequested)
                        return;

                    lock (completionLock)
                        complete(result);
                }
            }
            catch
            {
                // The other workers must not go on for minutes before the error is reported.
                failure.Cancel();
                throw;
            }
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default)).ToArray();

        try
        {
            Task.WaitAll(workers, CancellationToken.None);
        }
        catch (AggregateException e)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(e.Flatten().InnerExceptions[0]);
        }

        return !cancellationToken.IsCancellationRequested;
    }
}
