//Copyright (c) 2024 Denys Dragunov, dragunovdenis@gmail.com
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

using BAnalyzerCore.Cache;
using BAnalyzerCore.Clients;
using BAnalyzerCore.DataStructures;
using BAnalyzerCore.Utils;
using System.Collections.Concurrent;
using static BAnalyzerCore.Cache.ProgressReportDelegates;

namespace BAnalyzerCore;

/// <summary>
/// Wrapper of an <see cref="IClient"/>.
/// </summary>
public class ExchangeClient<C> : IClientCached
    where C : IClient, new()
{
    private readonly IClient _client = new C();

    /// <summary>
    /// The source of the current (UTC) time. Can be substituted in tests, so
    /// that what depends on the moment a k-line closes can be checked
    /// without waiting for it.
    /// </summary>
    internal Func<DateTime> UtcNow { get; init; } = () => DateTime.UtcNow;

    /// <summary>
    /// Constructor.
    /// </summary>
    public virtual void Dispose() => _client.Dispose();

    /// <summary>
    /// Returns all the available coin pairs (in form of strings, called symbols)
    /// </summary>
    public async Task<IList<string>> GetSymbolsAsync() => await _client.GetSymbolsAsync();

    /// <summary>
    /// Returns all the available coin pairs (in form of strings, called symbols)
    /// </summary>
    public IList<string> GetSymbols() => Task.Run(async () => await GetSymbolsAsync()).Result;

    /// <summary>
    /// Returns collection of supported granularities ordered in
    /// ascending order with respect to the time-spans they represent.
    /// </summary>
    public IReadOnlyList<TimeGranularity> Granularities => _client.Granularities;

    /// <summary>
    /// Returns boundaries of the maximal possible time interval
    /// which is centered around the given time interval
    /// represented with its begin-end points and which can be
    /// retrieved via a single call from Binance server.
    /// If the given interval itself is more than a single call can deliver,
    /// the most recent part of it that a single call can deliver is returned.
    /// </summary>
    private TimeInterval GetDefaultInterval(DateTime timeBegin,
        DateTime timeEnd, DateTime localNow, TimeGranularity granularity)
    {
        var kLineSpan = granularity.Span;

        var requestedSpan = timeEnd - timeBegin;
        var kLinesRequested = (int)(requestedSpan / kLineSpan) + 1;

        var kLinesSpare = _client.MaxKLinesPerTime - kLinesRequested;

        if (kLinesSpare < 0)
        {
            // The rest is going to be retrieved by the requests that follow:
            // each of them extends what is cached by then further back in time
            // (see GetKLinesAsync).
            return new TimeInterval(
                timeEnd.Subtract(kLineSpan * (_client.MaxKLinesPerTime - 1)).Max(_client.MinTime), timeEnd);
        }

        var kLinesToAddToTheEnd = Math.Min((int)((localNow - timeEnd).Duration() / kLineSpan), kLinesSpare / 2);
        var kLinesToAddToTheBegin = kLinesSpare - kLinesToAddToTheEnd;

        if (kLinesRequested + kLinesToAddToTheEnd + kLinesToAddToTheBegin > _client.MaxKLinesPerTime)
            throw new InvalidOperationException("Something went wrong!");

        var timeBeginExtended = timeBegin.Subtract(kLineSpan * kLinesToAddToTheBegin);
        var timeEndExtended = timeEnd.Add(kLineSpan * kLinesToAddToTheEnd);

        return new TimeInterval(timeBeginExtended.Max(_client.MinTime), timeEndExtended);
    }

    /// <summary>
    /// Returns a time interval that needs to be retrieved from server
    /// given the <param name="timeBegin"/> and <param name="timeEnd"/> boundaries
    /// of the interval requested by the caller.The returned interval is
    /// optimized with respect to <param name="cacheGapInterval"/>
    /// which tells us about the boundaries of the data missing in the cache.
    /// </summary>
    private TimeInterval GetTimeIntervalToRetrieveFromServer(DateTime timeBegin, DateTime timeEnd,
        TimeGranularity granularity, TimeInterval cacheGapInterval, DateTime localNow)
    {
        if (cacheGapInterval.IsBothSideOpen())
            return GetDefaultInterval(timeBegin, timeEnd, localNow, granularity);

        var kLineSpan = granularity.Span;

        if (!cacheGapInterval.IsOpen()) return cacheGapInterval.Copy();

        var span = kLineSpan * (_client.MaxKLinesPerTime - 1);

        return !cacheGapInterval.IsOpenToTheLeft() ?
            new TimeInterval(cacheGapInterval.Begin, cacheGapInterval.Begin.Add(span).Min(localNow)) :
            new TimeInterval(cacheGapInterval.End.Subtract(span).Max(_client.MinTime), cacheGapInterval.End);
    }

    private Cache.Cache _cache = new();

    /// <summary>
    /// Keeps track of the cached k-lines that were still forming when they
    /// were retrieved from the exchange.
    /// </summary>
    /// <remarks>
    /// Such a k-line holds a price from the middle of its interval. While it
    /// is forming, that is all there is to know. Once it has closed, it must
    /// be retrieved anew, or else the cache would pass the stale price off as
    /// the closing one forever: nothing else corrects it, because the
    /// requests that fill the cache in go on from where the cached data ends.
    /// <para/>
    /// Whether a k-line has closed is not for the clock of this computer to
    /// say: the clock of the exchange can be behind it. The clock is good
    /// enough to make an attempt, but the proof is the exchange reporting the
    /// next k-line. So the newest k-line known is retrieved once more as
    /// soon as a newer one turns up, whatever has been done about it before.
    /// </remarks>
    private sealed class FormingKLines
    {
        /// <summary>
        /// How long a k-line is left alone after an attempt to retrieve it
        /// anew has failed or has brought nothing. After an empty answer the
        /// delay doubles with every further one, up to <see cref="MaxRetryDelay"/>.
        /// </summary>
        public static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(10);

        /// <summary>
        /// The longest a k-line is left alone after an empty answer.
        /// </summary>
        public static readonly TimeSpan MaxRetryDelay = TimeSpan.FromSeconds(60);

        /// <summary>
        /// The number of the empty answers after which the exchange is
        /// believed not to have the k-line (any more). With the delays above
        /// that is about ten minutes after the first one.
        /// </summary>
        public const int MaxEmptyAnswers = 12;

        /// <summary>
        /// What is known about a k-line that is to be retrieved anew.
        /// </summary>
        private sealed class Entry
        {
            public DateTime CloseTime;
            public DateTime NotBefore;
            public int EmptyAnswers;
            public bool InProgress;
        }

        private readonly object _lock = new();

        /// <summary>
        /// The k-lines in question, keyed by their open times.
        /// </summary>
        private readonly Dictionary<DateTime, Entry> _entries = new();

        /// <summary>
        /// Open time of the newest k-line the exchange has reported so far.
        /// </summary>
        private DateTime _newestOpenTime = DateTime.MinValue;

        /// <summary>
        /// Close time of the newest k-line the exchange has reported so far.
        /// </summary>
        private DateTime _newestCloseTime;

        /// <summary>
        /// Remembers the k-line with the given open and close times as one to be retrieved anew.
        /// </summary>
        private void Remember(DateTime openTime, DateTime closeTime)
        {
            if (!_entries.TryGetValue(openTime, out var entry))
                _entries[openTime] = entry = new Entry();

            entry.CloseTime = closeTime;
            entry.NotBefore = DateTime.MinValue;
            entry.EmptyAnswers = 0;
        }

        /// <summary>
        /// Takes the given k-lines, retrieved with a single request at the
        /// given moment, into account.
        /// </summary>
        public void Register(IEnumerable<KLine> retrieved, DateTime retrievedAt)
        {
            var kLines = retrieved.Where(x => x != null).OrderBy(x => x.OpenTime).ToArray();

            if (kLines.Length == 0) return;

            lock (_lock)
            {
                var last = kLines[^1];

                // Whatever is followed by a newer k-line (in this answer or
                // in an earlier one) had closed by the time it was retrieved.
                foreach (var kLine in kLines)
                    if (kLine != last || kLine.OpenTime < _newestOpenTime)
                        _entries.Remove(kLine.OpenTime);

                if (last.OpenTime < _newestOpenTime) return;

                // The newest k-line known. All there is to go by is our clock.
                if (last.CloseTime >= retrievedAt) Remember(last.OpenTime, last.CloseTime);
                else _entries.Remove(last.OpenTime);

                if (last.OpenTime == _newestOpenTime) return;

                // The exchange has moved on, so the k-line that has been the
                // newest one until now is closed there for sure. Unless it
                // has come with this very answer, it is retrieved once more.
                if (_newestOpenTime != DateTime.MinValue && kLines.All(x => x.OpenTime != _newestOpenTime))
                    Remember(_newestOpenTime, _newestCloseTime);

                _newestOpenTime = last.OpenTime;
                _newestCloseTime = last.CloseTime;
            }
        }

        /// <summary>
        /// Returns the remembered k-lines (as pairs of the open and the close
        /// times, oldest first) that have closed, belong to the given
        /// interval and are due to be retrieved anew. They are marked as
        /// being taken care of, so that the callers served at the same time
        /// do not all retrieve them: each of them must be released with
        /// <see cref="EndCorrection"/>.
        /// </summary>
        public IReadOnlyList<(DateTime OpenTime, DateTime CloseTime)> BeginCorrection(DateTime now,
            DateTime timeBegin, DateTime timeEnd, int maxCount)
        {
            lock (_lock)
            {
                var due = _entries
                    .Where(x => (x.Value.CloseTime < now || x.Key < _newestOpenTime) &&
                                !x.Value.InProgress && x.Value.NotBefore <= now &&
                                x.Key <= timeEnd && x.Value.CloseTime >= timeBegin)
                    .OrderBy(x => x.Key).Take(maxCount).ToArray();

                foreach (var item in due)
                    item.Value.InProgress = true;

                return due.Select(x => (x.Key, x.Value.CloseTime)).ToArray();
            }
        }

        /// <summary>
        /// Releases the k-line with the given open time (see <see cref="BeginCorrection"/>).
        /// </summary>
        /// <param name="openTime">Open time of the k-line.</param>
        /// <param name="now">The moment the attempt is over.</param>
        /// <param name="answered">Whether the exchange has answered the request.</param>
        /// <param name="found">Whether the answer contained the k-line.</param>
        public void EndCorrection(DateTime openTime, DateTime now, bool answered, bool found)
        {
            lock (_lock)
            {
                // A k-line that has been found is final by now, unless the
                // registration of what was found has decided otherwise.
                if (!_entries.TryGetValue(openTime, out var entry))
                    return;

                entry.InProgress = false;

                if (found) return;

                if (!answered)
                {
                    // The exchange could not be reached, which says nothing
                    // about the k-line: the attempts go on at a steady pace.
                    entry.NotBefore = now + RetryDelay;
                    return;
                }

                // A single empty answer proves nothing: right after a k-line
                // has closed the exchange can be slow to report it.
                if (++entry.EmptyAnswers >= MaxEmptyAnswers)
                {
                    _entries.Remove(openTime);
                    return;
                }

                var delay = RetryDelay * Math.Pow(2, entry.EmptyAnswers - 1);

                entry.NotBefore = now + (delay < MaxRetryDelay ? delay : MaxRetryDelay);
            }
        }
    }

    /// <summary>
    /// The k-lines to be retrieved anew once they have closed, per asset and granularity.
    /// </summary>
    private readonly ConcurrentDictionary<(string Symbol, TimeGranularity Granularity), FormingKLines> _formingKLines = new();

    /// <summary>
    /// What makes the callers that need more than a single request to the
    /// exchange take turns, per asset and granularity. Otherwise each of the
    /// callers that ask for the same data at the same time would issue the
    /// whole series of the requests on its own.
    /// </summary>
    private readonly ConcurrentDictionary<(string Symbol, TimeGranularity Granularity), SemaphoreSlim> _gates = new();

    /// <summary>
    /// The largest number of the k-lines that were cached while forming to be
    /// corrected by a single call. There is one of them at a time as a rule.
    /// </summary>
    private const int MaxCorrectionsPerCall = 3;

    /// <summary>
    /// The number of the requests a single call of <see cref="GetKLinesAsync"/>
    /// can issue on top of those the amount of the requested data calls for.
    /// One of them is what it takes to find out where the history of an asset
    /// begins (or ends), the others are a reserve.
    /// </summary>
    private const int ExtraPasses = 3;

    /// <summary>
    /// The largest number of the requests the amount of the data requested
    /// with a single call of <see cref="GetKLinesAsync"/> can call for.
    /// Guards the exchange against a caller that asks for years of minutes.
    /// </summary>
    private const int MaxPassesLimit = 20;

    /// <summary>
    /// The longest period without the data (in the requests it takes to look
    /// through it) that is still regarded as a halt of the trading and
    /// recorded as such. Whatever follows a longer one is treated as the
    /// beginning of the history: the k-lines of the halt are kept in the
    /// cache, so its length must have a limit.
    /// </summary>
    private const int MaxHaltRequests = 20;

    /// <summary>
    /// Returns the largest number of the k-lines a halt of the trading can
    /// last for to be recorded as such (see <see cref="MaxHaltRequests"/>).
    /// </summary>
    private int MaxHaltKLines => MaxHaltRequests * Math.Max(1, _client.MaxKLinesPerTime - 1);

    /// <summary>
    /// Returns the largest number of the requests it can take to retrieve the
    /// data of the given interval.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// The interval is longer than a single call is allowed to retrieve.
    /// </exception>
    private int GetMaxPasses(TimeGranularity granularity, DateTime timeBegin, DateTime timeEnd)
    {
        var begin = timeBegin.Max(_client.MinTime);

        if (begin >= timeEnd)
            return 1;

        var kLinesRequested = (timeEnd - begin) / granularity.Span + 1;

        // A request that extends the cache repeats the k-line it starts from.
        var kLinesPerPass = Math.Max(1, _client.MaxKLinesPerTime - 1);
        var passes = Math.Ceiling(kLinesRequested / kLinesPerPass);

        // Refused before anything is requested: a caller that is not going to
        // get the data must not cost the exchange a series of requests.
        if (passes > MaxPassesLimit)
            throw new InvalidOperationException("Too large time interval requested");

        return (int)passes + ExtraPasses;
    }

    /// <summary>
    /// Returns "true" if the cache covers the given interval as it is.
    /// </summary>
    private bool IsCached(string symbol, TimeGranularity granularity, DateTime timeBegin, DateTime timeEnd)
    {
        timeBegin = timeBegin.Max(_client.MinTime);

        return timeBegin < timeEnd && _cache.GetAssetViewThreadSafe(symbol).GetGridThreadSafe(granularity)
            .RetrieveRobustThreadSafe(timeBegin, timeEnd, out _) != null;
    }

    /// <summary>
    /// Outcome of a single pass of <see cref="GetKLinesAsync"/>.
    /// </summary>
    /// <param name="Data">
    /// The requested k-lines or "null" if the cache does not cover the requested interval (yet).
    /// </param>
    /// <param name="Success">Indicates that the exchange could be reached.</param>
    /// <param name="Progress">
    /// Indicates that the pass has changed what the cache lacks, so that
    /// another one can be expected to get further. A pass that has changed
    /// nothing is not worth repeating: the exchange has nothing else to give.
    /// </param>
    private readonly record struct PassResult(IList<KLine> Data, bool Success, bool Progress);

    /// <summary>
    /// What the passes of a single call of <see cref="GetKLinesAsync"/> learn
    /// along the way and pass on to the ones that follow.
    /// </summary>
    private sealed class PassState
    {
        /// <summary>
        /// The moment the data of the exchange ends at, if it turns out to
        /// end before the requested interval does (the trading is halted,
        /// the asset is delisted, or the clock of the exchange is behind
        /// ours). There is nothing to wait for beyond it.
        /// </summary>
        public DateTime? DataEnd { get; set; }

        /// <summary>
        /// The moment the data is served from, if it could not be found out
        /// whether the history of the asset begins there or merely resumes
        /// after a long halt (the exchange did not answer the question).
        /// The call is served with what is known; the question is asked
        /// again by the next one.
        /// </summary>
        public DateTime? DataBegin { get; set; }
    }

    /// <summary>
    /// Returns "k-line" data.
    /// </summary>
    /// <remarks>
    /// A single request to the exchange does not always suffice. One case is
    /// an interval that begins before the asset was listed: the first request
    /// brings whatever history there is, and only the second one (which finds
    /// nothing older) reveals that the history begins there. The other case is
    /// an interval longer than what the exchange delivers at once: it is
    /// retrieved piece by piece. The caller is not supposed to know about
    /// either, hence the repetition.
    /// </remarks>
    /// <exception cref="InvalidOperationException">
    /// The interval is longer than a single call is allowed to retrieve
    /// (and the cache does not happen to cover it).
    /// </exception>
    public async Task<(IList<KLine> Data, bool Success)> GetKLinesAsync(string symbol,
        TimeGranularity granularity, DateTime timeBegin, DateTime timeEnd,
        bool ensureLatestData)
    {
        int maxPasses;

        try
        {
            maxPasses = GetMaxPasses(granularity, timeBegin, timeEnd.Min(UtcNow()));
        }
        catch (InvalidOperationException) when (IsCached(symbol, granularity, timeBegin, timeEnd.Min(UtcNow())))
        {
            // What is in the cache already costs the exchange nothing, however long it is.
            maxPasses = 1;
        }

        var state = new PassState();

        var result = await GetKLinesSinglePassAsync(symbol, granularity, timeBegin, timeEnd, ensureLatestData, state);

        if (!NeedsAnotherPass(result))
            return (result.Data, result.Success);

        // The rest of the requests is issued by one caller at a time. Those
        // that wait find the data in the cache once it is their turn.
        var gate = _gates.GetOrAdd((symbol, granularity), _ => new SemaphoreSlim(1, 1));

        await gate.WaitAsync();

        try
        {
            for (var pass = 1; pass < maxPasses && NeedsAnotherPass(result); pass++)
                result = await GetKLinesSinglePassAsync(symbol, granularity, timeBegin, timeEnd,
                    ensureLatestData, state);
        }
        finally
        {
            gate.Release();
        }

        return (result.Data, result.Success);
    }

    /// <summary>
    /// Returns "true" if the given outcome of a pass calls for another pass.
    /// </summary>
    private static bool NeedsAnotherPass(PassResult result) => result is { Data: null, Success: true, Progress: true };

    /// <summary>
    /// Retrieves anew the k-lines of the given interval that were cached
    /// while they were forming and have closed since (see <see cref="FormingKLines"/>).
    /// </summary>
    /// <remarks>
    /// This is done on the "best effort" basis: if the exchange can't be
    /// reached or has nothing to say, the caller is served with what is
    /// cached, and another attempt is made later.
    /// </remarks>
    private async Task CorrectClosedKLinesAsync(string symbol, TimeGranularity granularity,
        BlockGrid cacheGrid, FormingKLines forming, DateTime timeBegin, DateTime timeEnd, DateTime localNow)
    {
        var due = forming.BeginCorrection(localNow, timeBegin, timeEnd, MaxCorrectionsPerCall);
        var unreachable = false;

        foreach (var (openTime, closeTime) in due)
        {
            var answered = false;
            var found = false;

            try
            {
                // An exchange that has just failed to answer is not asked
                // again within the same call: the caller is waiting.
                if (unreachable) continue;

                var result = await _client.GetKLinesAsync(symbol, granularity,
                    startTime: openTime, endTime: closeTime, limit: null);

                answered = result.Success;
                unreachable = !answered;

                var corrected = answered
                    ? result.KLines?.Where(x => x != null && x.OpenTime == openTime).ToArray() ?? []
                    : [];

                if (corrected.Length > 0)
                {
                    found = true;
                    cacheGrid.AppendThreadSafe(corrected);
                    forming.Register(corrected, localNow);
                }
            }
            finally
            {
                // The delay before the next attempt counts from the moment
                // this one is over: a request can take long to fail.
                forming.EndCorrection(openTime, UtcNow(), answered, found);
            }
        }
    }

    /// <summary>
    /// Returns "true" if the given intervals have the same boundaries.
    /// </summary>
    private static bool AreSame(TimeInterval first, TimeInterval second) =>
        first?.Begin == second?.Begin && first?.End == second?.End;

    /// <summary>
    /// Returns the cached k-line that the given gap of the cache begins
    /// after, provided the given k-lines (retrieved to fill the gap in) can
    /// be anchored to it: whatever lies between that k-line and the first
    /// retrieved one is then missing on the exchange (it was down or the
    /// trading was halted) and is to be filled with the "invalid" k-lines
    /// like any other gap of the kind. Without that the two parts of the
    /// cache would never join. Returns "null" if there is nothing to anchor to.
    /// </summary>
    /// <remarks>
    /// Only applicable if the answer of the exchange is complete. When there
    /// is more than a single request delivers, what is missing from the
    /// answer has merely not been delivered yet.
    /// </remarks>
    private KLine FindAnchor(IList<KLine> retrieved, TimeInterval cacheGapInterval,
        TimeGranularity granularity, BlockGrid cacheGrid)
    {
        if (cacheGapInterval.IsOpenToTheLeft() || retrieved == null || retrieved.Count == 0 ||
            retrieved.Count >= _client.MaxKLinesPerTime)
            return null;

        // A couple of spans back, because the span of a "month" is an approximation.
        var preceding = cacheGrid.RetrieveRobustThreadSafe(
            cacheGapInterval.Begin.Subtract(granularity.Span * 2), cacheGapInterval.Begin, out _);

        return preceding?.LastOrDefault(x => x != null && !x.IsInvalid() && x.OpenTime < retrieved[0].OpenTime);
    }

    /// <summary>
    /// Looks for the k-lines that precede the given moment, before which the
    /// exchange has just reported to have nothing within a single request.
    /// That is how the beginning of the history of an asset looks, but also
    /// a halt of the trading that is longer than a single request covers.
    /// </summary>
    /// <returns>
    /// The k-lines of the latest period with the data that precedes the given
    /// moment (empty if there is none, i.e. the history does begin there, or
    /// if it is too far back, see <see cref="MaxHaltRequests"/>), and whether
    /// the exchange has answered at all ("false" means the question remains open).
    /// </returns>
    private async Task<(IList<KLine> KLines, bool Answered)> FindKLinesBeforeAsync(string symbol,
        TimeGranularity granularity, DateTime time)
    {
        if (time <= _client.MinTime)
            return ([], true);

        // The cheap question first: is there anything at all? In by far the
        // most of the cases there is not, and that is the end of it.
        var any = await _client.GetKLinesAsync(symbol, granularity,
            startTime: _client.MinTime, endTime: time.Subtract(GapSpan), limit: 1);

        if (!any.Success)
            return (null, false);

        if (any.KLines is not { Count: > 0 })
            return ([], true);

        // There is. The search goes back in time, a request worth of k-lines
        // at a step, so every answer is complete and its last k-line is the
        // one the halt has begun after.
        var span = granularity.Span * Math.Max(1, _client.MaxKLinesPerTime - 1);
        var end = time.Subtract(GapSpan);

        for (var request = 0; request < MaxHaltRequests && end > _client.MinTime; request++)
        {
            var begin = end.Subtract(span).Max(_client.MinTime);

            var found = await _client.GetKLinesAsync(symbol, granularity, startTime: begin, endTime: end, limit: 1500);

            if (!found.Success)
                return (null, false);

            if (found.KLines is { Count: > 0 })
                return (found.KLines, true);

            end = begin.Subtract(GapSpan);
        }

        return ([], true);
    }

    /// <summary>
    /// Returns "k-line" data from the cache, having issued at most one
    /// request to the exchange to fill the cache in (the corrections of the
    /// k-lines that were cached while forming and the questions about the
    /// periods without the data aside).
    /// </summary>
    private async Task<PassResult> GetKLinesSinglePassAsync(string symbol,
        TimeGranularity granularity, DateTime timeBegin, DateTime timeEnd,
        bool ensureLatestData, PassState state)
    {
        // Binance client usually has troubles retrieving
        // k-lines that are less than a few seconds "old".
        // To mitigate this issue we make our local
        // time to lag for 1 second.
        var localNow = UtcNow().RoundToSeconds(1);
        timeEnd = timeEnd.Min(localNow);
        timeBegin = timeBegin.Max(_client.MinTime);

        // The end of the interval as the caller sees it: what follows can
        // shorten the interval to what the exchange actually has.
        var requestedEnd = timeEnd;

        if (state.DataEnd is { } dataEnd)
            timeEnd = timeEnd.Min(dataEnd);

        if (state.DataBegin is { } dataBegin)
            timeBegin = timeBegin.Max(dataBegin);

        if (timeBegin >= timeEnd)
            return new PassResult(new List<KLine>(), true, false);

        var cacheGrid = _cache.GetAssetViewThreadSafe(symbol).GetGridThreadSafe(granularity);
        var forming = _formingKLines.GetOrAdd((symbol, granularity), _ => new FormingKLines());

        await CorrectClosedKLinesAsync(symbol, granularity, cacheGrid, forming, timeBegin, timeEnd, localNow);

        var cachedResult = cacheGrid.RetrieveRobustThreadSafe(timeBegin, timeEnd, out var cacheGapInterval);

        if (cachedResult != null)
        {
            if (ensureLatestData && cachedResult.Last().CloseTime >= localNow)
            {
                var lastKline = cachedResult.Last();
                // We need to update the last "k-line"

                var binanceResult = await _client.GetKLinesAsync(symbol, granularity,
                    startTime: lastKline.OpenTime, endTime: lastKline.CloseTime, limit: null);

                if (!binanceResult.Success)
                    return new PassResult(new List<KLine>(), false, false);

                // An answer without the k-line (the exchange can be slow to
                // report one that has just opened) leaves what is cached in place.
                if (binanceResult.KLines is { Count: > 0 })
                {
                    var updatedKline = binanceResult.KLines[^1];
                    cachedResult[^1] = updatedKline;

                    cacheGrid.AppendThreadSafe([updatedKline]);
                    forming.Register([updatedKline], localNow);
                }
            }

            return new PassResult(cachedResult, true, false);
        }

        var interval = GetTimeIntervalToRetrieveFromServer(timeBegin, timeEnd, granularity, cacheGapInterval, localNow);
        var zeroTimeBefore = cacheGrid.ZeroTime;

        var kLines = await _client.GetKLinesAsync(symbol, granularity,
            startTime: interval.Begin, endTime: interval.End, limit: 1500);

        if (!kLines.Success)
            return new PassResult(new List<KLine>(), false, false);

        var retrieved = kLines.KLines ?? [];

        if (retrieved.Count == 0 && !cacheGapInterval.IsOpenToTheLeft() && cacheGapInterval.IsOpenToTheRight() &&
            interval.End < timeEnd)
        {
            // The cache is extended forward a request worth of k-lines at a
            // time, and this time there is nothing: the trading was halted
            // for at least that long. Whether it has resumed since is another
            // question, which is asked about the rest of the interval at once.
            var beyond = await _client.GetKLinesAsync(symbol, granularity,
                startTime: cacheGapInterval.Begin, endTime: timeEnd, limit: 1500);

            if (beyond.Success && beyond.KLines is { Count: > 0 })
                retrieved = beyond.KLines;
        }

        var retrievedCount = retrieved.Count;

        // What this pass has found out apart from the k-lines themselves.
        var learned = false;

        var anchor = FindAnchor(retrieved, cacheGapInterval, granularity, cacheGrid);

        if (anchor != null)
        {
            var holeBegin = granularity.GetNextOpenTime(anchor.OpenTime);
            var holeEnd = retrieved[0].OpenTime;

            if (holeBegin < holeEnd && (holeEnd - holeBegin) / granularity.Span > MaxHaltKLines)
            {
                // Too long a period to keep in the cache k-line by k-line:
                // what follows it is treated as the beginning of the history.
                cacheGrid.SetZeroTimePointThreadSafe(holeEnd);
                anchor = null;
            }
            else if (holeBegin < holeEnd)
            {
                // The answer does not continue where the cache ends. Before
                // that is recorded as a period the exchange has no data for
                // (the record is permanent), the exchange is asked about that
                // very period: an answer can also lack its beginning for no
                // good reason.
                var confirmation = await _client.GetKLinesAsync(symbol, granularity,
                    startTime: holeBegin, endTime: holeEnd.Subtract(GapSpan), limit: null);

                if (!confirmation.Success)
                    anchor = null;
                else if (confirmation.KLines is { Count: > 0 })
                {
                    // There is data after all. It is cached as it is, and the
                    // next pass sees what is still missing.
                    var confirmed = FillGapsGeneral(confirmation.KLines, granularity, _client.MinTime);

                    if (confirmed.Length > 0)
                    {
                        cacheGrid.AppendThreadSafe(confirmed);
                        forming.Register(confirmation.KLines, localNow);
                    }

                    anchor = null;
                }
            }
        }

        var kLinesArray = FillGapsGeneral(anchor == null ? retrieved : [anchor, .. retrieved],
            granularity, _client.MinTime);

        // The anchor itself is not written back: it comes from the cache, and
        // in the meantime it could have been replaced there with a newer
        // version of itself (see FormingKLines).
        if (anchor != null && kLinesArray.Length > 0)
            kLinesArray = kLinesArray[1..];
        
        if (kLinesArray.Length > 0)
        {
            cacheGrid.AppendThreadSafe(kLinesArray);

            // Only what has actually been retrieved just now.
            forming.Register(retrieved, localNow);

            // A request for what precedes the cached data that brings nothing
            // but the k-line it ends at: either the history begins there, or
            // the trading was halted for longer than a single request covers.
            // (A request that fills in a gap between two cached parts can
            // bring the same without meaning anything of the kind.)
            if (cacheGapInterval.IsOpenToTheLeft() && kLinesArray[0].OpenTime == interval.End)
            {
                var first = kLinesArray[0];
                var (older, answered) = await FindKLinesBeforeAsync(symbol, granularity, interval.Begin);

                if (!answered)
                {
                    // The question remains open. This call is served with
                    // what there is; the next one asks again.
                    state.DataBegin = first.OpenTime;
                    learned = true;
                }
                else if (older.Count == 0)
                    cacheGrid.SetZeroTimePointThreadSafe(first.OpenTime);
                else
                {
                    // A long halt: what precedes it is cached together with
                    // the record of the halt itself, which joins the two parts.
                    var bridged = FillGapsGeneral([.. older, first], granularity, _client.MinTime);

                    if (bridged.Length > 0)
                    {
                        cacheGrid.AppendThreadSafe(bridged);
                        forming.Register(older, localNow);
                    }
                }
            }

            // What has just been retrieved could have revealed that a k-line
            // cached while forming has closed (see FormingKLines).
            await CorrectClosedKLinesAsync(symbol, granularity, cacheGrid, forming, timeBegin, timeEnd, localNow);
        }

        // What has been learned changes the interval itself, so it is for
        // the next pass to retrieve it.
        if (learned)
            return new PassResult(null, true, true);

        var data = cacheGrid.RetrieveRobustThreadSafe(timeBegin, timeEnd, out var gapAfter);

        if (data != null)
            return new PassResult(data, true, false);

        if (retrievedCount <= 1 && !cacheGapInterval.IsOpenToTheLeft())
        {
            // The exchange has (next to) nothing to add to what is cached:
            // it has not produced the next k-line yet (its clock is behind
            // ours, or the trading is halted), or this is a glitch of its
            // client or server. So, let's just return what we have.
            return new PassResult(cacheGrid.RetrieveRobustThreadSafe(timeBegin, cacheGapInterval.Begin, out _),
                true, false);
        }

        // The request has reached the end of the interval and the answer is
        // complete, yet the data ends earlier: there is nothing newer on the
        // exchange. What remains is to retrieve the interval up to there.
        if (kLinesArray.Length > 0 && interval.End >= requestedEnd && retrievedCount < _client.MaxKLinesPerTime)
        {
            var end = granularity.GetNextOpenTime(kLinesArray[^1].OpenTime);

            if (end < timeEnd && end > timeBegin)
            {
                state.DataEnd = end;

                return new PassResult(null, true, true);
            }
        }

        // Another pass is only worth making if this one has changed what is
        // missing: the gap has moved, or the beginning of the history has
        // been found.
        var progress = !AreSame(cacheGapInterval, gapAfter) || cacheGrid.ZeroTime != zeroTimeBefore;

        return new PassResult(null, true, progress);
    }

    /// <summary>
    /// Returns an order book for the given exchange symbol.
    /// </summary>
    public async Task<IOrderBook> GetOrderBookAsync(string symbol, int maxOrderItems = 50) => 
        await _client.GetOrderBookAsync(symbol, maxOrderItems);

    /// <summary>
    /// Cache of a spot-price data.
    /// </summary>
    private readonly ConcurrentDictionary<string, IPriceData> _priceCache = new();

    /// <summary>
    /// Returns cached spot-price object for the given <paramref name="symbol"/>
    /// if it exists in the cache or null, otherwise.
    /// </summary>
    private IPriceData GetCachedPrice(string symbol, int acceptableStalenessMs)
    {
        if (!_priceCache.TryGetValue(symbol, out var priceCached) ||
            priceCached == null) return null;

        return DateTime.UtcNow.Subtract(priceCached.TimeStamp).
            Duration().TotalMilliseconds < acceptableStalenessMs ? priceCached : null;
    }

    /// <summary>
    /// Returns current price for the given symbol.
    /// </summary>
    public async Task<IPriceData> GetPriceAsync(string symbol, int acceptableStalenessMs = 500)
    {
        if (symbol is null or "")
            return null;

        var priceCached = GetCachedPrice(symbol, acceptableStalenessMs);

        if (priceCached != null)
            return priceCached;

        var price = await _client.GetPriceAsync(symbol);

        return _priceCache[symbol] = price;
    }

    /// <summary>
    /// Returns the rolling 24-hour statistics for the given symbol.
    /// </summary>
    /// <remarks>
    /// Deliberately not cached: the statistics are only ever requested on
    /// demand and become stale as quickly as the price does.
    /// </remarks>
    public async Task<IMarketStats> GetMarketStatsAsync(string symbol) =>
        symbol is null or "" ? null : await _client.GetMarketStatsAsync(symbol);

    /// <summary>
    /// Saves the cache to the folder with the given <paramref name="folderPath"/>.
    /// </summary>
    public async Task SaveCacheAsync(string folderPath, GeneralProgressReportingDelegate progressReporter = null) =>
        await Task.Run(() => _cache.Save(folderPath, progressReporter));

    /// <summary>
    /// Loads cache from the data in the given <paramref name="folderPath"/>
    /// saved there previously by <see cref="SaveCacheAsync"/>.
    /// </summary>
    public async Task LoadCacheAsync(string folderPath, GeneralProgressReportingDelegate progressReporter = null) =>
        _cache = await Task.Run(() => Cache.Cache.Load(folderPath, progressReporter));

    /// <summary>
    /// Reads out all the "k-line" data that corresponds to the given <paramref name="symbol"/>
    /// starting from "now" back to the "first placement" moment and puts the data into the
    /// given <paramref name="storage"/> provided by the caller (only the data missing in the
    /// <paramref name="storage"/> gets downloaded).
    /// </summary>
    public async Task ReadOutData(string symbol, Cache.Cache storage, CachingProgressReport progressReportCallback)
    {
        foreach (var granularity in _client.Granularities)
            await ReadOutData(symbol, granularity, storage, _client, progressReportCallback);
    }

    /// <inheritdoc/>
    public Task<bool> CacheHistoryAsync(string symbol, TimeGranularity granularity, DateTime from,
        Cache.Cache storage, CachingProgressReport progressReportCallback, CancellationToken cancellationToken) =>
        CacheHistoryAsync(_client, symbol, granularity, from, DateTime.UtcNow, storage,
            progressReportCallback, cancellationToken);

    /// <summary>
    /// Ensures that the given <paramref name="storage"/> contains k-lines of the given <paramref name="symbol"/>
    /// and <paramref name="granularity"/> covering the time interval from <paramref name="from"/> (or the
    /// "listing" time, if it is later) up to <paramref name="now"/>. Only missing data is downloaded:
    /// forward from the last cached k-line (which is re-downloaded since it might have been cached while
    /// still being "formed"), gaps in-between the cached blocks and backward from the first cached k-line.
    /// Periods without any data on the exchange (e.g. trading halts) that are surrounded by the cached
    /// data are filled with "invalid" k-lines.
    /// Returns "false" if some of the requests to the exchange have failed.
    /// </summary>
    internal static async Task<bool> CacheHistoryAsync(IClient client, string symbol, TimeGranularity granularity,
        DateTime from, DateTime now, Cache.Cache storage, CachingProgressReport progressReportCallback,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(storage);
        from = from.Max(client.MinTime);

        var grid = storage.GetAssetViewThreadSafe(symbol).GetGridThreadSafe(granularity);
        var context = new HistoryCachingContext(client, symbol, granularity, grid, progressReportCallback,
            cancellationToken);

        if (!await DownloadMissingDataAsync(context, from, now))
            return false;

        // All the requests have succeeded, so the exchange has no data for the remaining gaps.
        grid.FillGapsThreadSafe();

        return true;
    }

    /// <summary>
    /// Downloads the data missing in the grid of the given <paramref name="context"/>
    /// (see <see cref="CacheHistoryAsync(IClient, string, TimeGranularity, DateTime, DateTime, Cache.Cache, CachingProgressReport, CancellationToken)"/>).
    /// </summary>
    private static async Task<bool> DownloadMissingDataAsync(HistoryCachingContext context, DateTime from, DateTime now)
    {
        var grid = context.Grid;

        if (grid.Blocks.Count == 0)
            return await FillBackwardAsync(context, end: now, stopAt: from);

        var lastCachedOpenTime = grid.Blocks[^1].Data[^1].OpenTime;

        if (!await FillForwardAsync(context, lastCachedOpenTime, now))
            return false;

        // A gap begins with the last k-line before it, which might have been cached while still being "formed".
        var gaps = new List<(DateTime Begin, DateTime End)>();

        for (var blockId = 1; blockId < grid.Blocks.Count; blockId++)
            if (grid.Blocks[blockId - 1].End < grid.Blocks[blockId].Begin)
                gaps.Add((grid.Blocks[blockId - 1].Data[^1].OpenTime, grid.Blocks[blockId].Begin));

        foreach (var gap in gaps)
            if (!await FillBackwardAsync(context, end: gap.End, stopAt: gap.Begin))
                return false;

        if (grid.Begin > from && grid.ZeroTime < grid.Begin)
            return await FillBackwardAsync(context, end: grid.Begin, stopAt: from);

        return true;
    }

    /// <summary>
    /// Data shared by the history caching routines.
    /// </summary>
    private sealed class HistoryCachingContext(IClient client, string symbol, TimeGranularity granularity,
        BlockGrid grid, CachingProgressReport progressReportCallback, CancellationToken cancellationToken)
    {
        public IClient Client { get; } = client;
        public string Symbol { get; } = symbol;
        public TimeGranularity Granularity { get; } = granularity;
        public BlockGrid Grid { get; } = grid;
        public CancellationToken CancellationToken { get; } = cancellationToken;

        private long _downloadedBytes;

        /// <summary>
        /// Requests k-lines in the given time interval. A cancellation takes effect at once and always results in
        /// an exception, whereas the clients can report a canceled request as a failed one, and don't react
        /// to a cancellation at all while the data is being received.
        /// </summary>
        private async Task<(IList<KLine> KLines, bool Success)> RequestAsync(TimeGranularity granularity,
            DateTime begin, DateTime end)
        {
            CancellationToken.ThrowIfCancellationRequested();

            var result = await Client.GetKLinesAsync(Symbol, granularity, startTime: begin, endTime: end,
                limit: Client.MaxKLinesPerTime, CancellationToken).WaitAsync(CancellationToken);

            if (!result.Success)
                CancellationToken.ThrowIfCancellationRequested();

            return result;
        }

        /// <summary>
        /// Requests k-lines in the given time interval, appends them to the grid
        /// and returns the appended collection (empty if there was no data) or
        /// null if the request has failed.
        /// </summary>
        public async Task<KLine[]> DownloadAsync(DateTime begin, DateTime end)
        {
            var kLines = await RequestAsync(Granularity, begin, end);

            if (!kLines.Success)
                return null;

            var result = FillGapsGeneral(kLines.KLines, Granularity, Client.MinTime);

            if (result.Length == 0)
                return result;

            Grid.AppendThreadSafe(result);
            _downloadedBytes += result.Length * KLine.SizeInBytes;
            progressReportCallback?.Invoke(Granularity, Grid.Begin, Grid.End, _downloadedBytes);

            return result;
        }

        /// <summary>
        /// Looks for the latest k-line opened before the given <paramref name="time"/> using the coarsest
        /// granularity of the exchange, so that a single request covers years of history.
        /// The time interval of the k-line found might contain no data of the "main" granularity
        /// before the given <paramref name="time"/>. Returns "null" as a k-line if there is no older data.
        /// </summary>
        public async Task<(KLine KLine, bool Success)> FindLatestCoarseKLineAsync(DateTime time)
        {
            var coarsest = Client.Granularities.Where(x => x.IsValid && !x.IsMonth).MaxBy(x => x.Seconds);
            var requestSpan = coarsest.Span * (Client.MaxKLinesPerTime - 1);
            var end = time;

            while (end > Client.MinTime)
            {
                var begin = end.Subtract(requestSpan).Max(Client.MinTime);
                var kLines = await RequestAsync(coarsest, begin, end);

                if (!kLines.Success)
                    return (null, false);

                var latest = kLines.KLines.Where(x => x.OpenTime < time).MaxBy(x => x.OpenTime);

                if (latest != null)
                    return (latest, true);

                end = begin;
            }

            return (null, true);
        }
    }

    /// <summary>
    /// Downloads k-lines starting from the one with the given <paramref name="openTime"/> up to <paramref name="now"/>.
    /// </summary>
    private static async Task<bool> FillForwardAsync(HistoryCachingContext context, DateTime openTime, DateTime now)
    {
        var requestSpan = context.Granularity.Span * (context.Client.MaxKLinesPerTime - 1);
        var begin = openTime;

        while (begin <= now)
        {
            var end = begin.Add(requestSpan);
            var kLines = await context.DownloadAsync(begin, end);

            if (kLines == null)
                return false;

            var last = kLines.Length > 0 ? kLines[^1] : null;

            if (last != null && last.CloseTime >= now)
                break;

            // If nothing new has been received, the exchange might have had a long "downtime";
            // in this case we jump over the requested interval.
            begin = last != null && last.OpenTime > begin ? last.OpenTime : end;
        }

        return true;
    }

    /// <summary>
    /// Downloads k-lines backward in time starting from <paramref name="end"/> until
    /// <paramref name="stopAt"/> or the "listing" time of the asset is reached. An interval without data is
    /// not necessarily preceded by the "listing" time: it can also be a long trading halt (or the asset can be
    /// delisted), so the exchange is explicitly asked whether it has older data.
    /// </summary>
    private static async Task<bool> FillBackwardAsync(HistoryCachingContext context, DateTime end, DateTime stopAt)
    {
        var span = context.Granularity.Span;
        var requestSpan = span * (context.Client.MaxKLinesPerTime - 1);
        // One k-line before "stop-at" point is requested as well so that "downtime" gaps
        // adjacent to an already cached block could be filled with "invalid" k-lines.
        var lowerBound = stopAt.Subtract(span).Max(context.Client.MinTime);

        // Open time of the latest "coarse" k-line known to precede the current "end"; there is
        // no need to ask the exchange about older data until this point is reached.
        var olderDataTime = DateTime.MaxValue;

        while (end > stopAt)
        {
            var begin = end.Subtract(requestSpan).Max(lowerBound);
            var kLines = await context.DownloadAsync(begin, end);

            if (kLines == null)
                return false;

            if (kLines.Length > 0 && kLines[0].OpenTime < end)
            {
                end = kLines[0].OpenTime;
                continue;
            }

            // There is no data between "begin" and "end".
            end = begin;

            if (end > olderDataTime)
                continue;

            var (olderKLine, success) = await context.FindLatestCoarseKLineAsync(end);

            if (!success)
                return false;

            if (olderKLine == null)
            {
                // The "listing" time of the asset has been reached.
                if (context.Grid.Blocks.Count > 0)
                    context.Grid.SetZeroTimePointThreadSafe(context.Grid.Begin);

                break;
            }

            olderDataTime = olderKLine.OpenTime;
            end = end.Min(olderKLine.CloseTime.Add(GapSpan));
        }

        return true;
    }

    /// <summary>
    /// Time-span representation of the time-gap between the close-time
    /// of previous k-line and open-time of the following k-line.
    /// </summary>
    private static readonly TimeSpan GapSpan = TimeSpan.FromSeconds(BinanceConstants.KLineTimeGapSec);

    /// <summary>
    /// Returns boundaries of chronologically contiguous blocks of k-lines
    /// in the given collection <paramref name="kLines"/>.
    /// </summary>
    private static IList<(int BeginIdInclusive, int EndIdExclusive)> FindBlockBoundaries(IList<KLine> kLines,
        Func<KLine, bool> validityPredicate)
    {
        var result = new List<(int, int)>();

        var currentItemId = 0;

        while (currentItemId < kLines.Count)
        {
            // skip invalid items if there are any
            while (currentItemId < kLines.Count && !validityPredicate(kLines[currentItemId]))
                currentItemId++;

            var blockStart = currentItemId;

            var blockItemCount = 0;

            while (currentItemId < kLines.Count && validityPredicate(kLines[currentItemId]) &&
                   (blockItemCount == 0 || kLines[currentItemId - 1].CloseTime.Add(GapSpan) ==
                       kLines[currentItemId].OpenTime))
            {
                blockItemCount++;
                currentItemId++;
            }

            if (blockItemCount > 0)
                result.Add((blockStart, blockStart + blockItemCount));
        }

        return result;
    }

    /// <summary>
    /// Returns "true" if the given <paramref name="kLine"/>,
    /// corresponding to a "one-month" granularity, is valid.
    /// </summary>
    private static bool IsValidMonth(KLine kLine)
    {
        if (kLine.OpenTime.Month != kLine.CloseTime.Month) return false;

        var daysInMonth = DateTime.DaysInMonth(kLine.OpenTime.Year, kLine.OpenTime.Month);
        var expectedMonthSpan = TimeSpan.FromDays((double)daysInMonth);

        return kLine.CloseTime.Subtract(kLine.OpenTime).Add(GapSpan) == expectedMonthSpan;
    }

    /// <summary>
    /// Fills chronological gaps in the given collection <paramref name="kLines"/>
    /// caused by invalid and/or missing k-lines of "one-month" granularity.
    /// </summary>
    private static KLine[] FillMonthGaps(IList<KLine> kLines, DateTime minTime)
    {
        var validSubBlocks = FindBlockBoundaries(kLines, IsValidMonth);

        if (validSubBlocks.Count == 0)
            return [];

        var initialOpenTime = kLines[validSubBlocks.First().BeginIdInclusive].OpenTime;

        var finalCloseTime = kLines[validSubBlocks.Last().EndIdExclusive - 1].CloseTime;

        var resultSize = (finalCloseTime.Year - initialOpenTime.Year) * 12 + finalCloseTime.Month - initialOpenTime.Month + 1;

        int OpenTimeToIndex(DateTime openTime) => (openTime.Year - initialOpenTime.Year) * 12 + openTime.Month - initialOpenTime.Month;

        var result = new KLine[resultSize];

        var currentKlineIndex = 0;
        DateTime prevSubBlockCloseTime = minTime;

        foreach (var subBlock in validSubBlocks)
        {
            var subBlockBeginId = OpenTimeToIndex(kLines[subBlock.BeginIdInclusive].OpenTime);

            while (currentKlineIndex < subBlockBeginId)
            {
                var opeTime = prevSubBlockCloseTime + GapSpan;
                prevSubBlockCloseTime += TimeSpan.FromDays((double)DateTime.DaysInMonth(opeTime.Year, opeTime.Month));
                result[currentKlineIndex++] = KLine.Invalid(opeTime, prevSubBlockCloseTime);
            }

            for (var originalId = subBlock.BeginIdInclusive; originalId < subBlock.EndIdExclusive; originalId++)
                result[currentKlineIndex++] = kLines[originalId];

            prevSubBlockCloseTime = kLines[subBlock.EndIdExclusive - 1].CloseTime;
        }

        return result;
    }

    /// <summary>
    /// Fills chronological gaps in the given collection <paramref name="kLines"/>
    /// caused by invalid and/or missing k-lines of the given <paramref name="granularity"/>.
    /// Can't handle a "one-month" granularity.
    /// </summary>
    private static KLine[] FillGaps(IList<KLine> kLines, TimeGranularity granularity, DateTime minTime)
    {
        if (granularity.IsMonth)
            throw new InvalidOperationException("Can't handle \"one-month\" granularity");

        var span = granularity.Span;
        bool IsValid(KLine kLine) => kLine.CloseTime.Subtract(kLine.OpenTime).Add(GapSpan) == span;

        var validSubBlocks = FindBlockBoundaries(kLines, IsValid);

        if (validSubBlocks.Count == 0)
            return [];

        var baseOpenTime = kLines[validSubBlocks.First().BeginIdInclusive].OpenTime;

        var resultSize = (int)Math.Round((kLines[validSubBlocks.Last().EndIdExclusive - 1].CloseTime - baseOpenTime).Add(GapSpan) / span);

        int OpenTimeToIndex(DateTime openTime) => (int)Math.Round((openTime - baseOpenTime) / span);

        var result = new KLine[resultSize];

        var currentKlineIndex = 0;
        DateTime prevSubBlockCloseTime = minTime;

        foreach (var subBlock in validSubBlocks)
        {
            var subBlockBeginId = OpenTimeToIndex(kLines[subBlock.BeginIdInclusive].OpenTime);

            while (currentKlineIndex < subBlockBeginId)
            {
                var opeTime = prevSubBlockCloseTime + GapSpan;
                prevSubBlockCloseTime += span;
                result[currentKlineIndex++] = KLine.Invalid(opeTime, prevSubBlockCloseTime);
            }

            for (var originalId = subBlock.BeginIdInclusive; originalId < subBlock.EndIdExclusive; originalId++)
                result[currentKlineIndex++] = kLines[originalId];

            prevSubBlockCloseTime = kLines[subBlock.EndIdExclusive - 1].CloseTime;
        }

        return result;
    }

    /// <summary>
    /// Fills chronological gaps in the given collection <paramref name="kLines"/>
    /// caused by invalid and/or missing k-lines of the given <paramref name="granularity"/>.
    /// </summary>
    private static KLine[] FillGapsGeneral(IList<KLine> kLines, TimeGranularity granularity, DateTime minTime) =>
        granularity.IsMonth ? FillMonthGaps(kLines, minTime) : FillGaps(kLines, granularity, minTime);

    /// <summary>
    /// Reads out all the "k-line" data that corresponds to the given <paramref name="symbol"/>
    /// and given <paramref name="granularity"/> starting from "now" back to the "first placement"
    /// moment and puts the data into the given <paramref name="storage"/> provided by the caller
    /// (only the data missing in the <paramref name="storage"/> gets downloaded).
    /// </summary>
    private static async Task ReadOutData(string symbol, TimeGranularity granularity, Cache.Cache storage,
        IClient client, CachingProgressReport progressReportCallback)
    {
        if (!await CacheHistoryAsync(client, symbol, granularity, DateTime.MinValue, DateTime.UtcNow, storage,
                progressReportCallback, CancellationToken.None))
            throw new Exception($"Failed to download {symbol} / {granularity}");

        if (!storage.GetAssetViewThreadSafe(symbol).GetGridThreadSafe(granularity).CheckChronologicalIntegrity())
            throw new InvalidOperationException("Block-grid has failed the chronological integrity test");
    }
}