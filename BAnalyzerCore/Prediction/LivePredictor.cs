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
using BAnalyzerCore.Utils;

namespace BAnalyzerCore.Prediction;

/// <summary>
/// Source of up-to-date closed candles of a certain symbol and granularity.
/// </summary>
public interface ICandleSource
{
    /// <summary>
    /// Returns the chronological contiguous closed (as of <paramref name="now"/>) candles with open times not before
    /// <paramref name="from"/>, gaps being represented with invalid candles. <c>Success</c> is "false" if the data
    /// could not be brought up to date (the returned candles may then be outdated).
    /// </summary>
    Task<(IReadOnlyList<KLine> Candles, bool Success)> GetClosedCandlesAsync(DateTime from, DateTime now, CancellationToken cancellationToken);
}

/// <summary>
/// Candle source that tops up a <see cref="HistoryStore"/> from an exchange.
/// </summary>
public sealed class HistoryCandleSource(HistoryStore store, IClientCached client, string exchange, string symbol,
    TimeGranularity granularity) : ICandleSource
{
    /// <inheritdoc/>
    public async Task<(IReadOnlyList<KLine> Candles, bool Success)> GetClosedCandlesAsync(DateTime from, DateTime now,
        CancellationToken cancellationToken)
    {
        var success = await store.UpdateAsync(client, exchange, symbol, granularity, from, null, cancellationToken)
            .ConfigureAwait(false);
        return (store.GetClosedKLines(exchange, symbol, granularity, from, DateTime.MaxValue, now), success);
    }
}

/// <summary>
/// Result of an update of a <see cref="LivePredictor"/>.
/// </summary>
/// <param name="Prediction">Prediction of the candle following the last closed one (new or made earlier); "null" if there is none.</param>
/// <param name="IsNew">"True" if <paramref name="Prediction"/> has been made by this update.</param>
/// <param name="Resolved">Predictions resolved by this update.</param>
/// <param name="Candles">The recent closed candles.</param>
/// <param name="Message">Explanation why no prediction could be made, or a warning ("null" if none).</param>
/// <param name="TimeUtc">Time of the update.</param>
public sealed record LiveUpdate(LivePrediction Prediction, bool IsNew, IReadOnlyList<ResolvedPrediction> Resolved,
    IReadOnlyList<KLine> Candles, string Message, DateTime TimeUtc);

/// <summary>
/// Applies a model to the latest closed candles: predicts the direction of each new candle exactly once (from the closed
/// candles preceding it, never from a forming one) and resolves the predictions when their candles close (§5.7).
/// </summary>
public sealed class LivePredictor : IAsyncDisposable
{
    /// <summary>Default period of checking whether a new candle has closed.</summary>
    public static readonly TimeSpan DefaultInterval = TimeSpan.FromSeconds(5);

    /// <summary>Delay after the close of a candle before the next update (to let the exchange publish the candle).</summary>
    public static readonly TimeSpan CloseDelay = TimeSpan.FromSeconds(2);

    /// <summary>Delay before retrying an unsuccessful update.</summary>
    public static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(15);

    /// <summary>
    /// Maximal age (in candles) of a pending prediction that is still scored. Older predictions
    /// are resolved with an undefined label.
    /// </summary>
    public const int MaxResolveLookbackCandles = 5_000;

    private readonly PredictorModel _model;
    private readonly ICandleSource _source;
    private readonly ICandleSource _auxiliarySource;
    private readonly TimeProvider _time;
    private readonly int _historyCandles;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly object _loopLock = new();
    private CancellationTokenSource _loopCancellation;
    private Task _loop;
    private Task _stopTask = Task.CompletedTask;
    private DateTime _nextUpdateUtc = DateTime.MinValue;
    private ConfidenceCorrection _correction;
    private DateTime _nextCorrectionUtc = DateTime.MinValue;
    private bool _disposed;

    /// <summary>
    /// Constructor; the predictor works with its own copy of the net of the given <paramref name="model"/>.
    /// </summary>
    /// <param name="model">The model.</param>
    /// <param name="source">Source of the candles of the model's symbol and granularity.</param>
    /// <param name="journal">Journal of the model.</param>
    /// <param name="time">Time provider.</param>
    /// <param name="historyCandles">Number of recent candles to retrieve on each update (at least what the model needs).</param>
    /// <param name="auxiliarySource">Source of the candles of the model's auxiliary coin (required if and only if the model has one).</param>
    public LivePredictor(PredictorModel model, ICandleSource source, PredictionJournal journal, TimeProvider time,
        int historyCandles = 200, ICandleSource auxiliarySource = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(journal);
        ArgumentNullException.ThrowIfNull(time);

        if (journal.ModelId != model.Info.Id)
            throw new ArgumentException("The journal belongs to another model", nameof(journal));

        if (model.Info.HasAuxiliary != (auxiliarySource != null))
            throw new ArgumentException(model.Info.HasAuxiliary ? $"A source of the candles of {model.Info.AuxiliarySymbol} is required"
                : "The model has no auxiliary coin", nameof(auxiliarySource));

        _auxiliarySource = auxiliarySource;

        _model = new PredictorModel(model.Info, model.Net.Clone());
        _source = source;
        _time = time;
        Journal = journal;
        _historyCandles = Math.Max(historyCandles, model.Info.RequiredCandles + 2);
    }

    /// <summary>The journal.</summary>
    public PredictionJournal Journal { get; }

    /// <summary>"True" if the live loop is running.</summary>
    public bool IsRunning => _loop != null;

    /// <summary>Raised (on a thread-pool thread) after each update.</summary>
    public event EventHandler<LiveUpdate> Updated;

    /// <summary>Raised (on a thread-pool thread) when an update of the live loop fails.</summary>
    public event EventHandler<Exception> Failed;

    /// <summary>
    /// Brings the candles up to date, resolves the pending predictions whose candles have closed and predicts
    /// the candle following the last closed one (unless it is already predicted).
    /// </summary>
    public async Task<LiveUpdate> UpdateAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            // What an earlier update could not save must not wait for the candles: getting them can fail. If saving
            // fails now, it is tried again below.
            TrySaveJournal();

            var now = _time.GetUtcNow().UtcDateTime;
            var span = _model.Info.Granularity.Span;
            var from = now - span * _historyCandles;
            var expirationTime = now - span * MaxResolveLookbackCandles;
            var oldestPending = Journal.Pending.FirstOrDefault(x => x.ForCandleOpenUtc >= expirationTime);

            if (oldestPending != null && oldestPending.ForCandleOpenUtc - span < from)
                from = (oldestPending.ForCandleOpenUtc - span).Max(expirationTime);

            var (candles, success) = await _source.GetClosedCandlesAsync(from, now, cancellationToken).ConfigureAwait(false);
            IReadOnlyList<KLine> auxiliaryCandles = null;

            if (success && _auxiliarySource != null)
                (auxiliaryCandles, success) = await _auxiliarySource.GetClosedCandlesAsync(from, now, cancellationToken)
                    .ConfigureAwait(false);

            if (!success)
            {
                // The last cached candle may have been cached while still forming and is reliable only after a
                // successful top-up; nothing is resolved or predicted from it.
                _nextUpdateUtc = now + RetryDelay;
                var failed = new LiveUpdate(Journal.Pending.LastOrDefault(), false, [], candles,
                    AddSavingError("Failed to bring the data up to date; retrying shortly.", TrySaveJournal()), now);
                Updated?.Invoke(this, failed);
                return failed;
            }

            await UpdateCorrectionAsync(now, cancellationToken).ConfigureAwait(false);
            var resolved = Resolve(candles, expirationTime, now);
            var (prediction, isNew, message) = Predict(candles, auxiliaryCandles, now);

            var savingError = TrySaveJournal();

            var retryUtc = now + RetryDelay;
            _nextUpdateUtc = prediction != null && prediction.ForCandleOpenUtc + span > now
                ? prediction.ForCandleOpenUtc + span + CloseDelay
                : retryUtc;

            if (savingError != null)
                _nextUpdateUtc = _nextUpdateUtc.Min(retryUtc);

            message = AddSavingError(message, savingError);
            var update = new LiveUpdate(prediction, isNew, resolved, candles, message, now);
            Updated?.Invoke(this, update);
            return update;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Saves the journal if it has unsaved changes, also those of an earlier update that could not be saved, e.g.
    /// because another program held the file. Returns the error if this fails and "null" otherwise.
    /// </summary>
    private Exception TrySaveJournal()
    {
        try
        {
            if (Journal.HasUnsavedChanges)
                Journal.Save();

            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return e;
        }
    }

    /// <summary>
    /// Adds a warning to the given message (can be "null") if the journal could not be saved.
    /// </summary>
    private string AddSavingError(string message, Exception error)
    {
        if (error == null)
            return message;

        var warning = $"The journal \"{Journal.FilePath}\" can't be saved ({error.Message}); this is tried again at " +
                      "the next update and before another model is loaded or the program is closed.";
        return message == null ? warning : $"{message} {warning}";
    }

    /// <summary>
    /// Fits the confidence correction to the recent outcomes if it is time to do so. The outcomes are obtained by applying
    /// the model to the history that follows its training period. If the history can't be brought up to date, the
    /// previous correction (if any) stays and the next update tries again: predictions do not depend on it.
    /// </summary>
    private async Task UpdateCorrectionAsync(DateTime now, CancellationToken cancellationToken)
    {
        var info = _model.Info;

        if (now < _nextCorrectionUtc || info.Validation == null || !ConfidenceCorrection.IsAvailable(info.Granularity))
            return;

        var span = info.Granularity.Span;
        var firstTarget = (now - ConfidenceCorrection.Window).Max(now - span * ConfidenceCorrection.MaxSampleCount)
            .Max(info.Validation.Begin);

        if ((now - firstTarget) / span >= ConfidenceCorrection.MinSampleCount)
        {
            var from = firstTarget - span * (info.RequiredCandles + 1);
            var (candles, success) = await _source.GetClosedCandlesAsync(from, now, cancellationToken).ConfigureAwait(false);
            IReadOnlyList<KLine> auxiliaryCandles = null;

            if (success && _auxiliarySource != null)
                (auxiliaryCandles, success) = await _auxiliarySource.GetClosedCandlesAsync(from, now, cancellationToken)
                    .ConfigureAwait(false);

            if (!success)
                return;

            // The first part of the update may have completed synchronously on the thread of the caller.
            _correction = await Task.Run(() => ConfidenceCorrection.FitBefore(now,
                ModelEvaluator.Evaluate(_model, candles, firstTarget, now, auxiliaryCandles)), cancellationToken).ConfigureAwait(false);
        }

        // Enough outcomes may accumulate soon if the candles are short.
        _nextCorrectionUtc = now + (_correction == null ? TimeSpan.FromDays(1) : ConfidenceCorrection.RefitInterval);
    }

    /// <summary>
    /// Resolves the pending predictions whose candles are among the given closed candles; the predictions of the
    /// candles opened before <paramref name="expirationTime"/> are resolved with an undefined label.
    /// </summary>
    private List<ResolvedPrediction> Resolve(IReadOnlyList<KLine> candles, DateTime expirationTime, DateTime now)
    {
        var result = new List<ResolvedPrediction>();

        var indices = new Dictionary<DateTime, int>();

        for (var i = 0; i < candles.Count; i++)
            indices[candles[i].OpenTime] = i;

        foreach (var prediction in Journal.Pending)
        {
            if (!indices.TryGetValue(prediction.ForCandleOpenUtc, out var id))
            {
                if (prediction.ForCandleOpenUtc < expirationTime)
                    result.Add(Journal.Resolve(prediction, double.NaN, double.NaN, now));

                continue;
            }

            var candle = candles[id];
            var actualReturn = FeatureExtractor.IsUsable(candle)
                ? Math.Log(candle.ClosePrice / prediction.CloseAtPrediction) : double.NaN;
            var label = double.IsFinite(actualReturn) ? DatasetBuilder.ToLabel(actualReturn, _model.Info.TieThreshold) : double.NaN;
            result.Add(Journal.Resolve(prediction, actualReturn, label, now));
        }

        return result;
    }

    /// <summary>
    /// Predicts the candle following the last of the given closed candles.
    /// </summary>
    private (LivePrediction Prediction, bool IsNew, string Message) Predict(IReadOnlyList<KLine> candles,
        IReadOnlyList<KLine> auxiliaryCandles, DateTime now)
    {
        if (candles.Count == 0)
            return (null, false, "No closed candles are available.");

        var span = _model.Info.Granularity.Span;
        var last = candles[^1];
        var target = last.OpenTime + span;
        var existing = Journal.Find(target);

        if (target + span <= now)
            return (existing, false, $"The candle opened at {target:yyyy-MM-dd HH:mm} UTC has closed but is not available yet.");

        if (existing != null)
            return (existing, false, null);

        var pUp = _model.PredictNext(candles, auxiliaryCandles);

        if (pUp == null)
        {
            var info = _model.Info;

            if (info.HasAuxiliary && !auxiliaryCandles.Any(x => x.OpenTime == last.OpenTime && FeatureExtractor.IsUsable(x)))
                return (null, false, $"The candle of {info.AuxiliarySymbol} opened at {last.OpenTime:yyyy-MM-dd HH:mm} UTC is not available yet.");

            return (null, false, $"The last {info.RequiredCandles} candles" + (info.HasAuxiliary ? $" of {info.Symbol} or {info.AuxiliarySymbol}" : "") +
                                 " contain gaps (exchange downtime); no prediction is possible.");
        }

        var prediction = new LivePrediction
        {
            ModelId = _model.Info.Id,
            ForCandleOpenUtc = target,
            MadeUtc = now,
            PUp = pUp.Value,
            CorrectedPUp = _correction?.Apply(pUp.Value),
            CorrectionSlope = _correction?.Slope,
            CloseAtPrediction = last.ClosePrice,
            LastReturn = Math.Log(last.ClosePrice / candles[^2].ClosePrice),
            Implied = ImpliedMove.FromBuckets(_model.Info.TestReport?.ConfidenceBuckets, pUp.Value),
        };

        Journal.Add(prediction);
        return (prediction, true, null);
    }

    /// <summary>
    /// Starts the live loop: updates whenever a new candle is expected to have closed.
    /// </summary>
    public void Start(TimeSpan? interval = null)
    {
        lock (_loopLock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            if (_loop != null)
                return;

            _nextUpdateUtc = DateTime.MinValue;
            var cancellation = new CancellationTokenSource();
            _loopCancellation = cancellation;
            _loop = RunLoopAsync(interval ?? DefaultInterval, cancellation.Token);
        }
    }

    private Task RunLoopAsync(TimeSpan period, CancellationToken token) => Task.Run(async () =>
    {
        using var timer = new PeriodicTimer(period, _time);

        do
        {
            if (_time.GetUtcNow().UtcDateTime < _nextUpdateUtc)
                continue;

            try
            {
                await UpdateAsync(token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                return;
            }
            catch (Exception e)
            {
                _nextUpdateUtc = _time.GetUtcNow().UtcDateTime + RetryDelay;
                Failed?.Invoke(this, e);
            }
        } while (await WaitAsync(timer, token).ConfigureAwait(false));
    }, CancellationToken.None);

    private static async Task<bool> WaitAsync(PeriodicTimer timer, CancellationToken token)
    {
        try
        {
            return await timer.WaitForNextTickAsync(token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }

    /// <summary>
    /// Stops the live loop; the returned task completes when the loop has finished (safe to call concurrently).
    /// </summary>
    public Task StopAsync()
    {
        lock (_loopLock)
        {
            if (_loop == null)
                return _stopTask;

            var loop = _loop;
            var cancellation = _loopCancellation;
            _loop = null;
            _loopCancellation = null;
            cancellation.Cancel();
            _stopTask = FinishAsync(_stopTask, loop, cancellation);
            return _stopTask;
        }
    }

    private static async Task FinishAsync(Task previousStop, Task loop, CancellationTokenSource cancellation)
    {
        try
        {
            await previousStop.ConfigureAwait(false);
            await loop.ConfigureAwait(false);
        }
        finally
        {
            cancellation.Dispose();
        }
    }

    /// <summary>
    /// Stops the live loop and releases the model. Predictions and scores that could not be saved so far are saved now;
    /// throws <see cref="IOException"/> if this fails again.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
            return;

        await StopAsync().ConfigureAwait(false);
        await _gate.WaitAsync().ConfigureAwait(false);

        try
        {
            _disposed = true;
            _model.Dispose();

            if (TrySaveJournal() is { } error)
                throw new IOException($"The latest predictions or scores of the model of {_model.Info.Symbol} are " +
                                      $"not saved, because the journal \"{Journal.FilePath}\" can't be written " +
                                      $"({error.Message}).", error);
        }
        finally
        {
            _gate.Release();
        }
    }
}
