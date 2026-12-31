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
using BAnalyzerCore.Bots;
using BAnalyzerCore.Clients;
using BAnalyzerCore.DataStructures;
using BAnalyzerCore.Optimization;
using BAnalyzerCore.Prediction;

namespace BAnalyzerCore.Backtest;

/// <summary>
/// What a search for the best parameters of a bot has found.
/// </summary>
/// <param name="Original">The bot as it was.</param>
/// <param name="Optimized">The bot with the best parameters that were found; the original one if none are
/// better, or if the bot was not optimized.</param>
/// <param name="SkippedBecause">Why the bot was not optimized, or "null" if it was.</param>
/// <param name="TuningReturn">The return of the optimized bot in the part of the period its parameters were
/// tuned on, as the backtest of the optimized bots shows it; "null" if the bot was not optimized.</param>
/// <param name="Tries">The number of sets of parameters that were tried.</param>
/// <param name="IsComplete">"True" if all the sets of the searched values were tried, so that the result is
/// the best of them for the tuning part. Values the bot had from outside of what is searched (a longer
/// period) are tried as they are, not their neighbours.</param>
/// <param name="IsLocalBest">"True" if no searched parameter of the result can be changed by one step for
/// the better; "false" if the tries ran out before that was known.</param>
public sealed record OptimizedBot(BotDefinition Original, BotDefinition Optimized, string SkippedBecause,
    double? TuningReturn, int Tries, bool IsComplete, bool IsLocalBest)
{
    /// <summary>
    /// "True" if the search has found better parameters than the bot had.
    /// </summary>
    public bool IsChanged => !Optimized.IsSameAs(Original);
}

/// <summary>
/// How far an optimization has come.
/// </summary>
/// <param name="Message">What is going on, in words.</param>
/// <param name="BotsDone">The number of bots that are dealt with.</param>
/// <param name="BotCount">The number of bots.</param>
/// <param name="Tries">The number of sets of parameters tried so far, of all the bots.</param>
public sealed record OptimizationProgress(string Message, int BotsDone, int BotCount, int Tries);

/// <summary>
/// The outcome of a requested optimization.
/// </summary>
/// <param name="Bots">What was found for each of the requested bots, in the requested order; "null" if the
/// optimization could not be made.</param>
/// <param name="Before">The backtest of the bots as they were.</param>
/// <param name="After">The backtest of the optimized bots: exactly what a backtest of them shows.</param>
/// <param name="Problem">Why the optimization could not be made, or "null".</param>
/// <param name="Warning">What to keep in mind when reading the two reports, or "null".</param>
public sealed record OptimizationOutcome(IReadOnlyList<OptimizedBot> Bots, BacktestReport Before,
    BacktestReport After, string Problem, string Warning);

/// <summary>
/// Searches for the parameters of bots that give the highest return on a part of the history.
/// </summary>
/// <remarks>
/// <para>
/// What is maximized is a number a backtest shows: the return of the bot in the tuning part of the period
/// (<see cref="BotResult.Tuning"/>), after fees; the return of the whole period if the period is not split.
/// Every try is an ordinary replay of the bot (<see cref="Backtester"/>) over the whole period, of which the
/// tuning part is read. The check part is never looked at: neither by the search nor for the values the
/// parameters are tried with.
/// </para>
/// <para>
/// Only numbers are searched (see <see cref="BotPreset.GetSearchSpace"/>); what a bot is, i.e. its kind, its
/// choices and its network, stays. Each bot has its own money, so the bots are optimized independently, at
/// the same time, with <see cref="ParameterSearch"/>. The parameters a bot has now are one of the tries, so
/// the result is never worse in the tuning part; they are kept also if they lie outside of what is searched,
/// such as a period that is longer than the search goes.
/// </para>
/// <para>
/// One case is beyond the search. A backtest loads as much history before the period as the slowest bot of
/// its list needs, and candles without trading at the very beginning of that history are left out, since
/// there is no price before them. If trading was halted shortly before the period, what a bot earns can
/// therefore depend on the other bots of its list, which a search of one bot can't know. The tries are
/// replayed on all the history there is. Where the backtest of the optimized bots then shows another return
/// than the search has seen, the return of the backtest is reported, a bot that would be worse than it was
/// or could not be tested any more is left as it was, and the outcome carries a warning. Whether all the
/// values were tried and whether a step improves the result is said of what the search has seen.
/// </para>
/// <para>
/// The best of thousands of tries looks good on the history it was picked on, mostly by luck. What it is
/// worth shows in the check part of <see cref="OptimizationOutcome.After"/>.
/// </para>
/// </remarks>
public static class BotOptimizer
{
    /// <summary>
    /// What a bot without a second coin gets in the place of its candles.
    /// </summary>
    private static readonly IReadOnlyList<KLine> NoCandles = [];

    /// <summary>
    /// Optimizes the bots of the given request. Never throws, except for a cancellation.
    /// </summary>
    /// <param name="store">The storage the history is kept in.</param>
    /// <param name="client">The exchange the missing history is downloaded from.</param>
    /// <param name="request">The bots, the market, the period and the settings of the backtest.</param>
    /// <param name="utcNow">The current time (UTC).</param>
    /// <param name="options">The settings of the search of each bot, or "null" for the default ones.</param>
    /// <param name="progress">Is told how far the optimization is, or "null".</param>
    /// <param name="cancellationToken">Cancels the optimization; nothing is returned then.</param>
    public static async Task<OptimizationOutcome> RunAsync(HistoryStore store, IClientCached client,
        BacktestRequest request, DateTime utcNow, ParameterSearchOptions options,
        IProgress<OptimizationProgress> progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(request);

        try
        {
            return await RunCheckedAsync(store, client, request, utcNow, options ?? new ParameterSearchOptions(),
                progress, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception) when (cancellationToken.IsCancellationRequested)
        {
            // Whatever a cancelled optimization ends with, it was cancelled.
            throw new OperationCanceledException(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception e)
        {
            return Fail($"The optimization has failed: {e.Message}");
        }
    }

    /// <summary>
    /// Returns the outcome of an optimization that could not be made.
    /// </summary>
    private static OptimizationOutcome Fail(string problem) => new(null, null, null, problem, null);

    /// <summary>
    /// Makes the requested optimization; unexpected failures are left to the caller.
    /// </summary>
    private static async Task<OptimizationOutcome> RunCheckedAsync(HistoryStore store, IClientCached client,
        BacktestRequest request, DateTime utcNow, ParameterSearchOptions options,
        IProgress<OptimizationProgress> progress, CancellationToken cancellationToken)
    {
        var symbol = request.Symbol?.Trim().ToUpperInvariant();
        var definitions = request.Bots ?? BotCatalog.CreateDefaultDefinitions();

        if (BacktestRunner.GetProblem(request, symbol, definitions) is { } problem)
            return Fail(problem);

        using var context = new BotContext(request.Exchange, symbol, request.Granularity, request.ModelsFolder);
        var bots = new List<PreparedBot>();

        try
        {
            foreach (var definition in definitions)
                bots.Add(BacktestRunner.Prepare(definition, context));

            var usable = Enumerable.Range(0, bots.Count).Where(x => bots[x].Problem == null).ToArray();

            if (usable.Length == 0)
                return Fail(BacktestRunner.DescribeNoneUsable(definitions, bots));

            // The history has to reach back far enough for the slowest bot that is going to be tried,
            // not only for the bots as they are.
            var messages = progress == null
                ? null
                : new Messages(x => progress.Report(new OptimizationProgress(x, 0, bots.Count, 0)));
            var history = await BacktestRunner.LoadAsync(store, client, request, symbol,
                BacktestRunner.GetLoadFrom(request,
                    usable.Max(x => GetLongestWarmUp(definitions[x], bots[x], context))),
                usable.Select(x => bots[x].AuxiliarySymbol), utcNow, messages, cancellationToken).ConfigureAwait(false);

            cancellationToken.ThrowIfCancellationRequested();
            return await Task.Run(() => new Run(request, symbol, definitions, bots, context, history, options,
                progress, cancellationToken).Optimize(), cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            foreach (var bot in bots)
                bot.Dispose();
        }
    }

    /// <summary>
    /// Passes messages on at once, on the thread they come from.
    /// </summary>
    private sealed class Messages(Action<string> report) : IProgress<string>
    {
        /// <inheritdoc/>
        public void Report(string value) => report(value);
    }

    /// <summary>
    /// Returns the number of candles the given bot needs before the candle of its first decision if its
    /// periods are as long as they are allowed to be: no try of a search needs more.
    /// </summary>
    private static int GetLongestWarmUp(BotDefinition definition, PreparedBot bot, BotContext context)
    {
        var preset = BotCatalog.Find(definition);
        var slowest = definition.Clone();

        foreach (var parameter in preset.Parameters.Where(x => x.IsSearched && x.IsPeriod && x.AppliesTo(definition)))
            slowest.SetValue(parameter.Key, BotParameter.Format(parameter.Max, 0));

        using var prepared = preset.Prepare(slowest, context);
        return prepared.Problem == null ? Math.Max(prepared.WarmUp, bot.WarmUp) : bot.WarmUp;
    }

    /// <summary>
    /// Returns what the search of the parameters of the given bot knows of the market: the candles of
    /// the tuning part, and what the bot watches in them.
    /// </summary>
    /// <param name="bot">The bot as it is.</param>
    /// <param name="candles">The candles the tries are replayed on.</param>
    /// <param name="auxiliaryCandles">The candles of the second coin of the bot, or "null".</param>
    /// <param name="first">Index of the first candle of the tested period.</param>
    /// <param name="tuningEnd">Index of the candle after the last one of the tuning part.</param>
    internal static BotSearchMarket GetMarket(PreparedBot bot, IReadOnlyList<KLine> candles,
        IReadOnlyList<KLine> auxiliaryCandles, int first, int tuningEnd)
    {
        // The closing prices the way a backtest sees them: a candle without trading repeats the price of
        // the one before.
        var closes = new double[candles.Count];

        for (var i = 0; i < closes.Length; i++)
            closes[i] = IsTradable(candles[i]) ? candles[i].ClosePrice : i > 0 ? closes[i - 1] : double.NaN;

        var tuning = Enumerable.Range(first, tuningEnd - first).Where(x => IsTradable(candles[x])).ToArray();
        var (lowest, highest) = (double.NaN, double.NaN);

        try
        {
            // An indicator is given the candles up to the end of the history, as in a backtest. Its
            // values in the tuning part depend on that part and on what was before it only. A bot decides
            // after a candle what it does in the next one, so the values that count are those from the
            // candle before the period to the last but one of the tuning part.
            var setup = bot.CreateSetup(candles, auxiliaryCandles);
            var start = Math.Max(0, first - 1 - Math.Max(0, setup.WarmUp));
            var values = setup.Indicator.Compute(new ArraySegment<double>(closes, start, closes.Length - start));
            var seen = Enumerable.Range(first - 1, tuningEnd - first).Select(x => values[x - start])
                .Where(double.IsFinite).ToArray();

            if (seen.Length > 0)
                (lowest, highest) = (seen.Min(), seen.Max());
        }
        catch (Exception)
        {
            // A bot whose indicator can't be calculated is refused by the backtest, with the reason.
        }

        return new BotSearchMarket(tuningEnd - first, closes[first - 1],
            tuning.Select(x => candles[x].LowPrice).DefaultIfEmpty(double.NaN).Min(),
            tuning.Select(x => candles[x].HighPrice).DefaultIfEmpty(double.NaN).Max(), lowest, highest);
    }

    /// <summary>
    /// Returns "true" if the given candle has prices.
    /// </summary>
    private static bool IsTradable(KLine candle) => candle != null && !candle.IsInvalid();

    /// <summary>
    /// Returns the given bot with the given values of the given parameters. The values the bot has make the
    /// bot as it is. Otherwise every one of the values is written, also one that is the same as before: a value
    /// that is not stored can stand for another one (the level a network bot sells at is the one it buys at
    /// then).
    /// </summary>
    /// <param name="definition">The bot.</param>
    /// <param name="parameters">The searched parameters.</param>
    /// <param name="start">The values of these parameters the bot has.</param>
    /// <param name="values">The values of these parameters the returned bot has.</param>
    internal static BotDefinition With(BotDefinition definition, IReadOnlyList<BotParameter> parameters,
        IReadOnlyList<decimal> start, IReadOnlyList<decimal> values)
    {
        if (values.SequenceEqual(start))
            return definition;

        var result = definition.Clone();

        for (var i = 0; i < parameters.Count; i++)
            result.SetValue(parameters[i].Key, BotParameter.Format(values[i], parameters[i].Decimals));

        return result;
    }

    /// <summary>
    /// An optimization in progress, with its history loaded.
    /// </summary>
    private sealed class Run(BacktestRequest request, string symbol, IReadOnlyList<BotDefinition> definitions,
        IReadOnlyList<PreparedBot> bots, BotContext context, BacktestHistory history, ParameterSearchOptions options,
        IProgress<OptimizationProgress> progress, CancellationToken cancellationToken)
    {
        /// <summary>
        /// The candles all the tries are replayed on.
        /// </summary>
        private readonly IReadOnlyList<KLine> _candles = history.Candles;

        /// <summary>
        /// Index of the first candle of the tested period.
        /// </summary>
        private int _first;

        /// <summary>
        /// The candles made ready for the tries: what is the same for all of them is done once.
        /// </summary>
        private Backtester.Prepared _prepared;

        /// <summary>
        /// Index of the candle after the last one of the tuning part.
        /// </summary>
        private int _tuningEnd;

        /// <summary>
        /// The number of tries of each bot so far.
        /// </summary>
        private readonly int[] _tries = new int[bots.Count];

        /// <summary>
        /// The number of bots that are dealt with.
        /// </summary>
        private int _done;

        /// <summary>
        /// Makes the optimization and returns its outcome.
        /// </summary>
        public OptimizationOutcome Optimize()
        {
            // The bots as they are, exactly as a backtest shows them: on the history a backtest would load.
            var before = Replay(definitions, bots);

            if (before.Report == null)
                return Fail(before.Problem);

            // The tries are replayed on all the loaded history, and the tuning part is that of these replays.
            _first = BacktestRunner.GetFirstIndex(_candles, request.FromUtc);
            _prepared = Backtester.Prepare(_candles, _first, request.Options);
            _tuningEnd = _prepared.Header.CheckBegin is { } checkBegin
                ? _candles.TakeWhile(x => x.OpenTime < checkBegin).Count()
                : _candles.Count;

            // What a bot watches is calculated here, one bot after the other: a network that several bots
            // follow makes its predictions once, and no two networks are at work at the same time.
            var spaces = new SearchSpace[bots.Count];
            var reasons = new string[bots.Count];

            for (var i = 0; i < bots.Count; i++)
            {
                reasons[i] = bots[i].Problem ?? before.Report.Bots[i].Problem;

                if (reasons[i] != null)
                    continue;

                cancellationToken.ThrowIfCancellationRequested();
                var dimensions = BotCatalog.Find(definitions[i]).GetSearchSpace(definitions[i],
                    GetMarket(bots[i], _candles, GetAuxiliaryCandles(bots[i]), _first, _tuningEnd));

                if (dimensions.All(x => x.IsFixed))
                    reasons[i] = "It has no parameter that can be optimized.";
                else
                    spaces[i] = new SearchSpace(dimensions);
            }

            var results = new OptimizedBot[bots.Count];
            Report();
            Parallel.For(0, bots.Count, new ParallelOptions
            {
                // One processor is left to the user interface.
                MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount - 1),
                CancellationToken = cancellationToken,
            }, x =>
            {
                try
                {
                    results[x] = spaces[x] == null ? Skip(x, reasons[x]) : Search(x, spaces[x]);
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    // A bot whose search fails does not stop the others.
                    results[x] = Skip(x, $"The search has failed: {e.Message}", Volatile.Read(ref _tries[x]));
                }

                Interlocked.Increment(ref _done);
                Report();
            });

            cancellationToken.ThrowIfCancellationRequested();
            var after = ReplayOptimized(results);

            // A bot that the backtest shows worse than it was, or can't test any more, is left as it was (see
            // the remarks of the class).
            var worse = Enumerable.Range(0, results.Length).Where(x => after.Report != null && results[x].IsChanged &&
                !(GetTuningReturn(after.Report.Bots[x]) >= GetTuningReturn(before.Report.Bots[x]))).ToArray();

            foreach (var i in worse)
                results[i] = results[i] with
                {
                    Optimized = results[i].Original, IsComplete = false, IsLocalBest = false,
                };

            if (worse.Length > 0)
                after = ReplayOptimized(results);

            if (after.Report == null)
                return Fail(after.Problem);

            // What is reported is what the backtest shows.
            var differs = worse.Length > 0;

            for (var i = 0; i < results.Length; i++)
                if (results[i].SkippedBecause == null && GetTuningReturn(after.Report.Bots[i]) is var shown &&
                    shown != results[i].TuningReturn)
                    (results[i], differs) = (results[i] with { TuningReturn = shown }, true);

            var warnings = new[] { before.Warning, after.Warning, differs ? HaltWarning : null }
                .Where(x => x != null).Distinct().ToArray();
            cancellationToken.ThrowIfCancellationRequested();
            return new OptimizationOutcome(results, before.Report, after.Report, null,
                warnings.Length > 0 ? string.Join(" ", warnings) : null);
        }

        /// <summary>
        /// What is said if a backtest shows another return than the search has seen.
        /// </summary>
        private const string HaltWarning =
            "There are candles without trading shortly before the period. What a bot earns then depends on how " +
            "much history a backtest loads for the other bots of its list, which the search could not allow " +
            "for: the returns are those the backtest shows, and a bot that would have been worse than it was, or " +
            "could not have been tested any more, is left as it was. Start the period later to avoid this.";

        /// <summary>
        /// Returns the return of the given result in the part of the period the parameters are tuned on: the
        /// tuning part, or the whole period if it is not split. Returns "null" if the bot could not be tested.
        /// </summary>
        private static double? GetTuningReturn(BotResult result) => (result.Tuning ?? result.Total)?.TotalReturn;

        /// <summary>
        /// Makes the backtest of the optimized bots of the given results.
        /// </summary>
        private BacktestOutcome ReplayOptimized(IReadOnlyList<OptimizedBot> results)
        {
            var optimized = results.Select(x => x.Optimized).ToArray();
            var prepared = optimized.Select(x => BacktestRunner.Prepare(x, context)).ToArray();

            try
            {
                return Replay(optimized, prepared);
            }
            finally
            {
                foreach (var bot in prepared)
                    bot.Dispose();
            }
        }

        /// <summary>
        /// Makes the backtest of the given bots that <see cref="BacktestRunner"/> makes of them: on the part
        /// of the history it would load for them.
        /// </summary>
        private BacktestOutcome Replay(IReadOnlyList<BotDefinition> replayed, IReadOnlyList<PreparedBot> prepared)
        {
            var warmUp = prepared.Where(x => x.Problem == null).Select(x => x.WarmUp).DefaultIfEmpty(0).Max();
            return BacktestRunner.Replay(request, symbol, replayed, prepared,
                history.From(BacktestRunner.GetLoadFrom(request, warmUp)));
        }

        /// <summary>
        /// Tells how far the optimization is.
        /// </summary>
        private void Report()
        {
            if (progress == null)
                return;

            var (done, tries) = (Volatile.Read(ref _done), _tries.Sum());
            progress.Report(new OptimizationProgress(string.Create(CultureInfo.InvariantCulture,
                $"Optimizing: {done} of {bots.Count} bots done, {tries:N0} tries"), done, bots.Count, tries));
        }

        /// <summary>
        /// Returns the candles of the second coin the given bot needs, or "null" if it needs none.
        /// </summary>
        private IReadOnlyList<KLine> GetAuxiliaryCandles(PreparedBot bot) =>
            bot.AuxiliarySymbol is { Length: > 0 } auxiliarySymbol
                ? history.AuxiliaryCandles.GetValueOrDefault(auxiliarySymbol) ?? NoCandles
                : null;

        /// <summary>
        /// Returns the outcome for a bot that is not optimized, for the given reason.
        /// </summary>
        private OptimizedBot Skip(int index, string reason, int tries = 0) =>
            new(definitions[index], definitions[index], reason, null, tries, false, false);

        /// <summary>
        /// Searches the given space for the best parameters of the bot with the given index.
        /// </summary>
        private OptimizedBot Search(int index, SearchSpace space)
        {
            var definition = definitions[index];
            var preset = BotCatalog.Find(definition);
            var parameters = space.Dimensions.Select(x => preset.Parameters.First(y => y.Key == x.Key)).ToArray();

            // The parameters the bot has now are tried first; they need not be among the searched values.
            var start = new decimal[parameters.Length];

            for (var i = 0; i < parameters.Length; i++)
                if (!parameters[i].TryGetNumber(preset.GetValue(definition, parameters[i]), out start[i]))
                    return Skip(index, $"{parameters[i].Label} is not a number.");

            BotDefinition With(IReadOnlyList<decimal> values) =>
                BotOptimizer.With(definition, parameters, start, values);

            var result = ParameterSearch.Maximize(space, start, x => GetTuningReturn(preset, With(x)), options,
                new Counter(this, index), cancellationToken);
            return result.Best == null
                ? Skip(index, "None of the tried values gives a bot that can be tested.", result.Tries)
                : new OptimizedBot(definition, With(result.Best), null, result.BestValue, result.Tries,
                    result.IsComplete, result.IsLocalBest);
        }

        /// <summary>
        /// Returns the return the bot with the given definition makes in the tuning part of the period, or
        /// "null" if it can't be tested.
        /// </summary>
        private double? GetTuningReturn(BotPreset preset, BotDefinition definition)
        {
            using var bot = preset.Prepare(definition, context);

            if (bot.Problem != null)
                return null;

            try
            {
                var setup = bot.CreateSetup(_candles, GetAuxiliaryCandles(bot));

                if (bot.Check(setup, _candles, _first, out _) != null)
                    return null;

                return GetTuningReturn(_prepared.Replay(setup));
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                return null;
            }
        }

        /// <summary>
        /// Counts the tries of a bot.
        /// </summary>
        private sealed class Counter(Run run, int index) : IProgress<int>
        {
            /// <inheritdoc/>
            public void Report(int value)
            {
                Volatile.Write(ref run._tries[index], value);
                run.Report();
            }
        }
    }
}
