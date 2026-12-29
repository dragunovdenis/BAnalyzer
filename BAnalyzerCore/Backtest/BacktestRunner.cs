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
using BAnalyzerCore.DataStructures;
using BAnalyzerCore.Prediction;

namespace BAnalyzerCore.Backtest;

/// <summary>
/// What to backtest.
/// </summary>
/// <param name="Exchange">Name of the exchange the history is taken from, e.g. "Binance".</param>
/// <param name="Symbol">The symbol, e.g. "BTCUSDT".</param>
/// <param name="Granularity">The size of the candles the strategies decide on (a day at most).</param>
/// <param name="FromUtc">The beginning of the period to test (UTC).</param>
/// <param name="ToUtc">The end of the period to test (UTC, exclusive).</param>
/// <param name="Options">The settings of the backtest.</param>
/// <param name="ModelPath">Path to the file of the network to test as a strategy, or "null" for none.</param>
/// <param name="ModelThreshold">The probability of "up" above which the network holds the coin.</param>
public sealed record BacktestRequest(string Exchange, string Symbol, TimeGranularity Granularity,
    DateTime FromUtc, DateTime ToUtc, BacktestOptions Options, string ModelPath = null,
    double ModelThreshold = BacktestRunner.DefaultModelThreshold);

/// <summary>
/// The outcome of a requested backtest.
/// </summary>
/// <param name="Report">The report, or "null" if the backtest could not be made.</param>
/// <param name="Problem">Why the backtest could not be made, or "null".</param>
/// <param name="Warning">What to keep in mind when reading the report, or "null".</param>
public sealed record BacktestOutcome(BacktestReport Report, string Problem, string Warning);

/// <summary>
/// Makes a backtest from a request: brings the history up to date, prepares the strategies and replays them.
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
    /// Makes the requested backtest; unexpected failures are left to the caller.
    /// </summary>
    private static async Task<BacktestOutcome> RunCheckedAsync(HistoryStore store, IClientCached client,
        BacktestRequest request, DateTime utcNow, IProgress<string> progress, CancellationToken cancellationToken)
    {
        var (exchange, symbol, granularity) = (request.Exchange, request.Symbol?.Trim().ToUpperInvariant(),
            request.Granularity);

        if (string.IsNullOrEmpty(exchange) || string.IsNullOrEmpty(symbol))
            return Fail("Select an exchange and a symbol.");

        if (!IsSupported(granularity))
            return Fail("Candles of this size can't be backtested: select a size of a day or less.");

        if (request.ToUtc <= request.FromUtc)
            return Fail("The period to test is empty.");

        // What is wrong with the request is said before anything is downloaded.
        var options = request.Options;

        if (options == null || !(options.FeeRate >= 0 && options.FeeRate < 1))
            return Fail("The fee is not valid: it must be at least 0 % and less than 100 %.");

        if (!(options.RegimeThreshold > 0 && options.RegimeThreshold < 1))
            return Fail("The change of the price that makes a month a rising or a falling one is not valid.");

        if (request.ModelPath != null && !(request.ModelThreshold >= 0 && request.ModelThreshold < 1))
            return Fail("The probability the network has to exceed is not valid: " +
                        "it must be at least 0 and less than 1.");

        string modelProblem = null;
        using var model = request.ModelPath != null ? LoadModel(request, exchange, symbol, out modelProblem) : null;

        if (request.ModelPath != null && model == null)
            return Fail(modelProblem);

        var strategies = BacktestStrategies.CreateStandard().ToList();

        // Every strategy is to make its first decision right before the period, so the history
        // starts as many candles earlier as the slowest of them needs.
        var warmUp = Math.Max(strategies.Max(x => x.WarmUp), model != null ? model.Info.RequiredCandles + 1 : 0) + 1;
        var margin = granularity.Span * warmUp;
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
                var stored = store.GetClosedKLines(exchange, loadedSymbol, granularity, loadFrom, DateTime.MaxValue,
                    utcNow);
                return stored.Take(Math.Max(0, stored.Count - 1)).Where(x => x.OpenTime < request.ToUtc).ToArray();
            }, cancellationToken).ConfigureAwait(false);
        }

        var candles = TrimInvalidStart(await LoadAsync(symbol).ConfigureAwait(false));
        var auxiliaryCandles = model is { Info.HasAuxiliary: true }
            ? await LoadAsync(model.Info.AuxiliarySymbol).ConfigureAwait(false) : null;

        // The first decision is made after the candle before the period, so the period can't start at the first one.
        var first = Math.Max(1, candles.TakeWhile(x => x.OpenTime < request.FromUtc).Count());

        if (first >= candles.Count)
            return Fail($"There are no candles of {symbol} in the period to test.");

        cancellationToken.ThrowIfCancellationRequested();
        progress?.Report("Replaying the strategies…");

        return await Task.Run(() =>
        {
            var modelStrategy = model != null
                ? CreateModelStrategy(model, candles, auxiliaryCandles, request.ModelThreshold) : null;
            string predictionWarning = null;
            var predictionProblem = model != null
                ? CheckPredictions(model, modelStrategy, candles, first, out predictionWarning) : null;

            if (modelStrategy != null && predictionProblem == null)
                strategies.Add(modelStrategy);

            var report = Backtester.Run(candles, first, strategies, options);

            // A network that could not predict is not a strategy that made nothing: it was not tested.
            if (predictionProblem != null)
                report = report with
                {
                    Strategies = report.Strategies.Append(new StrategyResult
                    {
                        Name = modelStrategy.Name, Rule = modelStrategy.Rule, Problem = predictionProblem,
                    }).ToArray(),
                };
            else if (predictionWarning != null && report.Strategies[^1].IsAvailable)
                warnings.Add(predictionWarning);

            if (report.Begin > request.FromUtc + granularity.Span)
                warnings.Add($"The history of {symbol} begins later than the period to test.");

            return new BacktestOutcome(report, null, warnings.Count > 0 ? string.Join(" ", warnings) : null);
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Checks that the given network has predictions for the candles it has to decide after.
    /// Returns the reason the network can't be tested if it has none of them, and "null" otherwise;
    /// if only some of them are missing, says so in <paramref name="warning"/>.
    /// </summary>
    /// <param name="model">The network.</param>
    /// <param name="strategy">The strategy that follows the predictions of the network.</param>
    /// <param name="candles">The candles the strategy is replayed on.</param>
    /// <param name="first">Index of the first candle of the tested period.</param>
    /// <param name="warning">What to keep in mind about the result of the network, or "null".</param>
    private static string CheckPredictions(PredictorModel model, ProbabilityStrategy strategy,
        IReadOnlyList<KLine> candles, int first, out string warning)
    {
        warning = null;

        // The decisions that count are those made after the candles from the one before the period
        // to the last but one; at a candle without trading nothing can be decided anyway.
        var deciding = Enumerable.Range(first - 1, candles.Count - first)
            .Where(x => candles[x] != null && !candles[x].IsInvalid()).ToArray();
        var missing = deciding.Count(x => !strategy.HasPrediction(x));

        if (missing == 0)
            return null;

        var needs = $"It needs the {model.Info.RequiredCandles} candles before each prediction without gaps" +
                    (model.Info.HasAuxiliary ? $", those of {model.Info.AuxiliarySymbol} included." : ".");

        if (missing == deciding.Length)
            return $"The network could not predict any candle of the period. {needs}";

        warning = FormattableString.Invariant(
            $"The network had no prediction after {missing:N0} of {deciding.Length:N0} candles ") +
                  $"and holds USDT then. {needs}";
        return null;
    }

    /// <summary>
    /// Loads the network of the given request and checks that it predicts the requested market;
    /// returns "null" and the reason if it can't be used.
    /// </summary>
    private static PredictorModel LoadModel(BacktestRequest request, string exchange, string symbol, out string problem)
    {
        problem = null;
        PredictorModel model;

        try
        {
            model = PredictorModelStore.Load(request.ModelPath);
        }
        catch (Exception e)
        {
            problem = $"The network could not be loaded: {e.Message}";
            return null;
        }

        if (Matches(model.Info, exchange, symbol, request.Granularity))
            return model;

        problem = model.Info.Test is { Count: > 0 }
            ? $"The network predicts {model.Info.Symbol} at {model.Info.Granularity.Name} on " +
              $"{model.Info.Exchange}, not the market to test."
            : "The network has no test period, so there are no candles it can be tested on.";
        model.Dispose();
        return null;
    }

    /// <summary>
    /// Returns the given candles without the invalid ones at the beginning.
    /// </summary>
    private static IReadOnlyList<KLine> TrimInvalidStart(IReadOnlyList<KLine> candles) =>
        candles.SkipWhile(x => x == null || x.IsInvalid()).ToArray();

    /// <summary>
    /// Returns the strategy that follows the predictions of the given network for the given candles.
    /// </summary>
    /// <param name="model">The network.</param>
    /// <param name="candles">The candles the strategy is going to be replayed on.</param>
    /// <param name="auxiliaryCandles">The candles of the auxiliary coin of the network,
    /// or "null" if it has none.</param>
    /// <param name="threshold">The probability of "up" above which the coin is held.</param>
    public static ProbabilityStrategy CreateModelStrategy(PredictorModel model, IReadOnlyList<KLine> candles,
        IReadOnlyList<KLine> auxiliaryCandles, double threshold)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(candles);

        // The prediction made after a candle is that of the next one, which is what a strategy decides on.
        var probabilities = model.PredictSeries(candles, auxiliaryCandles);
        var name = FormattableString.Invariant($"RNN (P(up) > {threshold:0.00})");

        return new ProbabilityStrategy(name, probabilities, threshold, GetFirstUnseenTime(model.Info));
    }
}
