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
    /// </summary>
    private TimeInterval GetDefaultInterval(DateTime timeBegin,
        DateTime timeEnd, DateTime localNow, TimeGranularity granularity)
    {
        var kLineSpan = granularity.Span;

        var requestedSpan = timeEnd - timeBegin;
        var kLinesRequested = (int)(requestedSpan / kLineSpan) + 1;

        var kLinesSpare = _client.MaxKLinesPerTime - kLinesRequested;

        if (kLinesSpare < 0)
            throw new InvalidOperationException("Too large time interval requested");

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
    /// Returns "k-line" data.
    /// </summary>
    public async Task<(IList<KLine> Data, bool Success)> GetKLinesAsync(string symbol,
        TimeGranularity granularity, DateTime timeBegin, DateTime timeEnd,
        bool ensureLatestData)
    {
        // Binance client usually has troubles retrieving
        // k-lines that are less than a few seconds "old".
        // To mitigate this issue we make our local
        // time to lag for 1 second.
        var localNow = DateTime.UtcNow.RoundToSeconds(1);
        timeEnd = timeEnd.Min(localNow);
        timeBegin = timeBegin.Max(_client.MinTime);

        if (timeBegin >= timeEnd)
            return (new List<KLine>(), true);

        var cacheGrid = _cache.GetAssetViewThreadSafe(symbol).GetGridThreadSafe(granularity);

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
                    return (new List<KLine>(), false); 

                var updatedKline = binanceResult.KLines[^1];
                cachedResult[^1] = updatedKline;

                cacheGrid.AppendThreadSafe([updatedKline]);
            }

            return (cachedResult, true);
        }

        var interval = GetTimeIntervalToRetrieveFromServer(timeBegin, timeEnd, granularity, cacheGapInterval, localNow);

        var kLines = await _client.GetKLinesAsync(symbol, granularity,
            startTime: interval.Begin, endTime: interval.End, limit: 1500);

        if (!kLines.Success)
            return (new List<KLine>(), false);

        var kLinesArray = FillGapsGeneral(kLines.KLines, granularity, _client.MinTime);
        
        if (kLinesArray.Length > 0)
        {
            cacheGrid.AppendThreadSafe(kLinesArray);

            if (kLinesArray[0].OpenTime == interval.End)
                cacheGrid.SetZeroTimePointThreadSafe(kLinesArray[0].OpenTime);
        }

        if (kLinesArray.Length <= 1 && !cacheGapInterval.IsOpenToTheLeft())
        {
            // This is a glitch of Binance client (or server)
            // because, in fact, we have even an older data present
            // in the cache.
            // So, let's just return what we have.
            return (cacheGrid.RetrieveRobustThreadSafe(timeBegin, cacheGapInterval.Begin, out _), true);
        }

        return (cacheGrid.RetrieveRobustThreadSafe(timeBegin, timeEnd, out _), true);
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
    public IPriceData GetCachedPrice(string symbol, int acceptableStalenessMs)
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

        var gaps = new List<(DateTime Begin, DateTime End)>();

        for (var blockId = 1; blockId < grid.Blocks.Count; blockId++)
            if (grid.Blocks[blockId - 1].End < grid.Blocks[blockId].Begin)
                gaps.Add((grid.Blocks[blockId - 1].End, grid.Blocks[blockId].Begin));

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
        /// Requests k-lines in the given time interval, appends them to the grid
        /// and returns the appended collection (empty if there was no data) or
        /// null if the request has failed.
        /// </summary>
        public async Task<KLine[]> DownloadAsync(DateTime begin, DateTime end)
        {
            CancellationToken.ThrowIfCancellationRequested();

            var kLines = await Client.GetKLinesAsync(Symbol, Granularity,
                startTime: begin, endTime: end, limit: Client.MaxKLinesPerTime);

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
                CancellationToken.ThrowIfCancellationRequested();

                var begin = end.Subtract(requestSpan).Max(Client.MinTime);
                var kLines = await Client.GetKLinesAsync(Symbol, coarsest,
                    startTime: begin, endTime: end, limit: Client.MaxKLinesPerTime);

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