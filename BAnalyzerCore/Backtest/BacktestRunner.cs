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

using BAnalyzerCore.Bots;
using BAnalyzerCore.Clients;
using BAnalyzerCore.DataStructures;
using BAnalyzerCore.Prediction;

namespace BAnalyzerCore.Backtest;

/// <summary>
/// What to backtest.
/// </summary>
/// <param name="Exchange">Name of the exchange the history is taken from, e.g. "Binance".</param>
/// <param name="Symbol">The symbol, e.g. "BTCUSDT".</param>
/// <param name="Granularity">The size of the candles the bots decide on (a day at most).</param>
/// <param name="FromUtc">The beginning of the period to test (UTC).</param>
/// <param name="ToUtc">The end of the period to test (UTC, exclusive).</param>
/// <param name="Options">The settings of the backtest.</param>
/// <param name="Bots">The bots to test, in the order of the report; "null" for the bots that need
/// nothing but the prices, with their default parameters.</param>
/// <param name="ModelsFolder">The folder the networks of RnnPredictor are stored in, or "null" if none
/// of the bots follows a network.</param>
public sealed record BacktestRequest(string Exchange, string Symbol, TimeGranularity Granularity,
    DateTime FromUtc, DateTime ToUtc, BacktestOptions Options, IReadOnlyList<BotDefinition> Bots = null,
    string ModelsFolder = null);

/// <summary>
/// The outcome of a requested backtest.
/// </summary>
/// <param name="Report">The report, or "null" if the backtest could not be made. Its strategies are
/// the requested bots, in the requested order.</param>
/// <param name="Problem">Why the backtest could not be made, or "null".</param>
/// <param name="Warning">What to keep in mind when reading the report, or "null".</param>
public sealed record BacktestOutcome(BacktestReport Report, string Problem, string Warning);

/// <summary>
/// Makes a backtest from a request: brings the history up to date, prepares the bots and replays them.
/// </summary>
public static class BacktestRunner
{
    /// <summary>
    /// The probability of "up" a network has to exceed to hold the coin, unless another one is requested.
    /// It is the one the backtest of RnnPredictor uses, so that the two agree.
    /// </summary>
    public const double DefaultModelThreshold = 0.55;

    /// <summary>
    /// Number of seconds in a day.
    /// </summary>
    private const int SecondsInDay = 24 * 60 * 60;

    /// <summary>
    /// Returns "true" if candles of the given size can be backtested: a day must be a multiple of the size.
    /// </summary>
    public static bool IsSupported(TimeGranularity granularity) =>
        granularity.IsValid && granularity.Seconds <= SecondsInDay && SecondsInDay % granularity.Seconds == 0;

    /// <summary>
    /// Returns "true" if the given network predicts the candles of the given market
    /// and has a test period, i.e. candles it can be tested on.
    /// </summary>
    public static bool Matches(PredictorModelInfo model, string exchange, string symbol, TimeGranularity granularity) =>
        model is { Test.Count: > 0 } && string.Equals(model.Exchange, exchange, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(model.Symbol, symbol, StringComparison.OrdinalIgnoreCase) &&
        model.Granularity.Seconds == granularity.Seconds;

    /// <summary>
    /// Returns the networks stored in the given folder that predict the candles of the given market, the newest first.
    /// </summary>
    public static IReadOnlyList<PredictorModelEntry> FindModels(string folder, string exchange, string symbol,
        TimeGranularity granularity) => string.IsNullOrWhiteSpace(folder)
        ? []
        : new PredictorModelStore(folder).List().Where(x => Matches(x.Info, exchange, symbol, granularity)).ToArray();

    /// <summary>
    /// Returns the open time of the first candle the given network may be tested on: the beginning of its
    /// test period. The candles before it took part in the training of the network or in the choice
    /// of the moment the training was stopped at.
    /// </summary>
    /// <remarks>
    /// A network without a test period can't be tested at all: the latest possible time is returned for it.
    /// </remarks>
    public static DateTime GetFirstUnseenTime(PredictorModelInfo model)
    {
        ArgumentNullException.ThrowIfNull(model);

        return model.Test is { Count: > 0 }
            ? DateTime.SpecifyKind(model.Test.Begin, DateTimeKind.Utc)
            : DateTime.SpecifyKind(DateTime.MaxValue, DateTimeKind.Utc);
    }

    /// <summary>
    /// Makes the requested backtest. Never throws, except for a cancellation.
    /// </summary>
    /// <param name="store">The storage the history is kept in.</param>
    /// <param name="client">The exchange the missing history is downloaded from.</param>
    /// <param name="request">What to backtest.</param>
    /// <param name="utcNow">The current time (UTC).</param>
    /// <param name="progress">Is told what is going on, or "null".</param>
    /// <param name="cancellationToken">Cancels the backtest.</param>
    public static async Task<BacktestOutcome> RunAsync(HistoryStore store, IClientCached client,
        BacktestRequest request, DateTime utcNow, IProgress<string> progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(request);

        try
        {
            return await RunCheckedAsync(store, client, request, utcNow, progress, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception e)
        {
            return Fail($"The backtest has failed: {e.Message}");
        }
    }

    /// <summary>
    /// Returns the outcome of a backtest that could not be made.
    /// </summary>
    private static BacktestOutcome Fail(string problem) => new(null, problem, null);

    /// <summary>
    /// Returns what is wrong with the given request, or "null" if it can be carried out.
    /// What is wrong is said before anything is downloaded.
    /// </summary>
    private static string GetProblem(BacktestRequest request, string symbol, IReadOnlyList<BotDefinition> bots)
    {
        if (string.IsNullOrEmpty(request.Exchange) || string.IsNullOrEmpty(symbol))
            return "Select an exchange and a symbol.";

        if (!IsSupported(request.Granularity))
            return "Candles of this size can't be backtested: select a size of a day or less.";

        if (request.ToUtc <= request.FromUtc)
            return "The period to test is empty.";

        var options = request.Options;

        if (options == null || !(options.FeeRate >= 0 && options.FeeRate < 1))
            return "The fee is not valid: it must be at least 0 % and less than 100 %.";

        if (!(options.RegimeThreshold > 0 && options.RegimeThreshold < 1))
            return "The change of the price that makes a month a rising or a falling one is not valid.";

        if (!(options.CheckShare >= 0 && options.CheckShare <= BacktestOptions.MaxCheckShare))
            return "The part of the period that is set aside for checking is not valid: " +
                   "it must be from 0 % to 90 %.";

        if (bots.Count == 0)
            return "Add at least one bot to test.";

        if (bots.Any(x => x == null))
            return "The list of bots has an empty entry.";

        return bots.Count > BotCatalog.MaxBots
            ? $"No more than {BotCatalog.MaxBots} bots can be tested at once."
            : null;
    }

    /// <summary>
    /// Makes the requested backtest; unexpected failures are left to the caller.
    /// </summary>
    private static async Task<BacktestOutcome> RunCheckedAsync(HistoryStore store, IClientCached client,
        BacktestRequest request, DateTime utcNow, IProgress<string> progress, CancellationToken cancellationToken)
    {
        var (exchange, symbol, granularity) = (request.Exchange, request.Symbol?.Trim().ToUpperInvariant(),
            request.Granularity);
        var definitions = request.Bots ?? BotCatalog.CreateDefaultDefinitions();

        if (GetProblem(request, symbol, definitions) is { } problem)
            return Fail(problem);

        // What the bots share (a network that several of them follow) lives as long as the context.
        using var context = new BotContext(exchange, symbol, granularity, request.ModelsFolder);
        var bots = new List<PreparedBot>();

        try
        {
            // A bot that can't be tested does not stop the others: it is reported with the reason.
            foreach (var definition in definitions)
                bots.Add(BotCatalog.Find(definition)?.Prepare(definition, context) ??
                         new UnusableBot("This kind of bot is not known to this version of the program."));

            var usable = bots.Where(x => x.Problem == null).ToArray();

            if (usable.Length == 0)
                return Fail(definitions.Count == 1
                    ? $"{BotCatalog.Describe(definitions[0])} can't be tested. {bots[0].Problem}"
                    : $"None of the bots can be tested. {BotCatalog.Describe(definitions[0])}: {bots[0].Problem}");

            // Every bot is to make its first decision right before the period, so the history
            // starts as many candles earlier as the slowest of them needs. Each of them is then
            // given its own part of that history (see "Backtester").
            var margin = granularity.Span * (usable.Max(x => x.WarmUp) + 1);
            var loadFrom = request.FromUtc - DateTime.MinValue > margin ? request.FromUtc - margin : DateTime.MinValue;
            var warnings = new List<string>();

            async Task<IReadOnlyList<KLine>> LoadAsync(string loadedSymbol)
            {
                progress?.Report($"Updating the history of {loadedSymbol}…");
                bool updated;

                try
                {
                    updated = await store.UpdateAsync(client, exchange, loadedSymbol, granularity, loadFrom, null,
                        cancellationToken).ConfigureAwait(false);
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    updated = false;
                }

                if (updated)
                    return await Task.Run(() => store.GetClosedKLines(exchange, loadedSymbol, granularity, loadFrom,
                        request.ToUtc, utcNow), cancellationToken).ConfigureAwait(false);

                warnings.Add($"The history of {loadedSymbol} could not be brought up to date; " +
                             "the backtest uses what was stored before.");

                // The last stored candle may have been stored while it was still forming. Only a successful
                // update replaces it with what it closed at, so without one it can't be relied on.
                return await Task.Run(() =>
                {
                    var stored = store.GetClosedKLines(exchange, loadedSymbol, granularity, loadFrom,
                        DateTime.MaxValue, utcNow);
                    return stored.Take(Math.Max(0, stored.Count - 1)).Where(x => x.OpenTime < request.ToUtc)
                        .ToArray();
                }, cancellationToken).ConfigureAwait(false);
            }

            var candles = TrimInvalidStart(await LoadAsync(symbol).ConfigureAwait(false));
            var auxiliaryCandles = new Dictionary<string, IReadOnlyList<KLine>>(StringComparer.OrdinalIgnoreCase);

            foreach (var auxiliarySymbol in usable.Select(x => x.AuxiliarySymbol).Where(x => !string.IsNullOrEmpty(x)))
                if (!auxiliaryCandles.ContainsKey(auxiliarySymbol))
                    auxiliaryCandles[auxiliarySymbol] = await LoadAsync(auxiliarySymbol).ConfigureAwait(false);

            // The first decision is made after the candle before the period,
            // so the period can't start at the first candle.
            var first = Math.Max(1, candles.TakeWhile(x => x.OpenTime < request.FromUtc).Count());

            if (first >= candles.Count)
                return Fail($"There are no candles of {symbol} in the period to test.");

            cancellationToken.ThrowIfCancellationRequested();
            progress?.Report("Replaying the bots…");

            return await Task.Run(() =>
            {
                var report = Replay(definitions, bots, candles, auxiliaryCandles, first, request.Options, warnings);

                if (report.Begin > request.FromUtc + granularity.Span)
                    warnings.Add($"The history of {symbol} begins later than the period to test.");

                return new BacktestOutcome(report, null, warnings.Count > 0 ? string.Join(" ", warnings) : null);
            }, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            foreach (var bot in bots)
                bot.Dispose();
        }
    }

    /// <summary>
    /// Replays the given prepared bots on the given candles and returns the report with a result for
    /// each of the given definitions, in their order.
    /// </summary>
    /// <param name="definitions">The definitions of the bots.</param>
    /// <param name="bots">The prepared bots of the definitions.</param>
    /// <param name="candles">The candles, the oldest first.</param>
    /// <param name="auxiliaryCandles">The candles of the second coins the bots need, by symbol.</param>
    /// <param name="first">Index of the first candle of the tested period.</param>
    /// <param name="options">The settings of the backtest.</param>
    /// <param name="warnings">Gets what to keep in mind about the results of the bots.</param>
    private static BacktestReport Replay(IReadOnlyList<BotDefinition> definitions, IReadOnlyList<PreparedBot> bots,
        IReadOnlyList<KLine> candles, IReadOnlyDictionary<string, IReadOnlyList<KLine>> auxiliaryCandles, int first,
        BacktestOptions options, List<string> warnings)
    {
        var strategies = new IBacktestStrategy[bots.Count];
        var problems = new string[bots.Count];
        var botWarnings = new string[bots.Count];

        for (var i = 0; i < bots.Count; i++)
        {
            problems[i] = bots[i].Problem;

            if (problems[i] != null)
                continue;

            try
            {
                var auxiliary = bots[i].AuxiliarySymbol is { Length: > 0 } auxiliarySymbol
                    ? auxiliaryCandles.GetValueOrDefault(auxiliarySymbol) ?? []
                    : null;

                strategies[i] = bots[i].CreateStrategy(candles, auxiliary);
                // A bot that could not decide anything is not a bot that made nothing: it was not tested.
                problems[i] = bots[i].Check(strategies[i], candles, first, out botWarnings[i]);
            }
            catch (Exception e)
            {
                problems[i] = e.Message;
            }
        }

        var tested = Enumerable.Range(0, bots.Count).Where(x => problems[x] == null).ToArray();
        var report = Backtester.Run(candles, first, tested.Select(x => strategies[x]).ToArray(), options);
        var results = new StrategyResult[bots.Count];

        for (var i = 0; i < tested.Length; i++)
        {
            results[tested[i]] = report.Strategies[i];

            if (botWarnings[tested[i]] != null && report.Strategies[i].IsAvailable)
                warnings.Add($"{report.Strategies[i].Name}: {botWarnings[tested[i]]}");
        }

        var shortOfHistory = report.Strategies.Where(x => x.IsAvailable && x.MissingHistory > 0)
            .Select(x => FormattableString.Invariant($"{x.Name} (by {x.MissingHistory:N0} candles)")).ToArray();

        if (shortOfHistory.Length > 0)
            warnings.Add($"The history before the period is too short for {string.Join(", ", shortOfHistory)}: " +
                         "for that many candles at the beginning of the period such a bot decides with less " +
                         "history than it needs, or not at all. Start the period later to compare fairly.");

        for (var i = 0; i < results.Length; i++)
            results[i] ??= new StrategyResult
            {
                Name = BotCatalog.Describe(definitions[i]),
                Rule = BotCatalog.Find(definitions[i])?.Help.Meaning,
                Problem = problems[i],
            };

        return report with { Strategies = results };
    }

    /// <summary>
    /// Returns the given candles without the invalid ones at the beginning.
    /// </summary>
    private static IReadOnlyList<KLine> TrimInvalidStart(IReadOnlyList<KLine> candles) =>
        candles.SkipWhile(x => x == null || x.IsInvalid()).ToArray();
}
