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
using BAnalyzerCore.Cache;
using BAnalyzerCore.Clients;
using BAnalyzerCore.DataStructures;
using static BAnalyzerCore.Cache.ProgressReportDelegates;

namespace BAnalyzerCore.Prediction;

/// <summary>
/// Summary of the cached history of a symbol at a certain granularity.
/// </summary>
/// <param name="Begin">Open time of the first cached k-line.</param>
/// <param name="End">Close time of the last cached k-line.</param>
/// <param name="CandleCount">Total number of k-lines (including the "invalid" ones).</param>
/// <param name="InvalidCount">Number of "invalid" k-lines (exchange "downtime" gaps).</param>
/// <param name="SizeInBytes">Size of the cached data in bytes.</param>
public sealed record HistorySummary(DateTime Begin, DateTime End, int CandleCount, int InvalidCount, long SizeInBytes)
{
    /// <summary>
    /// Summary of an empty history.
    /// </summary>
    public static HistorySummary Empty { get; } = new(DateTime.MinValue, DateTime.MinValue, 0, 0, 0);

    /// <summary>
    /// "True" if there is no cached data.
    /// </summary>
    public bool IsEmpty => CandleCount == 0;
}

/// <summary>
/// Persistent storage of k-line histories. Keeps one <see cref="Cache.Cache"/> per exchange in
/// "&lt;root&gt;\&lt;exchange&gt;\" folder (a regular cache folder). Data of each symbol is loaded lazily
/// and saved separately, so that the data of the other symbols is never touched.
/// </summary>
public sealed class HistoryStore
{
    private readonly Dictionary<string, Cache.Cache> _caches = new();
    private readonly HashSet<(string Exchange, string Symbol)> _loaded = new();
    private readonly object _lock = new();

    /// <summary>
    /// Makes the updates of a symbol take turns; the downloads of different symbols don't wait for each other.
    /// </summary>
    private readonly ConcurrentDictionary<(string Exchange, string Symbol), SemaphoreSlim> _updateGates = new();

    /// <summary>
    /// Root folder of the store.
    /// </summary>
    public string RootFolder { get; }

    /// <summary>
    /// Constructor.
    /// </summary>
    public HistoryStore(string rootFolder)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rootFolder);
        RootFolder = rootFolder;
    }

    /// <summary>
    /// Returns path to the cache folder of the given <paramref name="exchange"/>.
    /// </summary>
    private string GetExchangeFolder(string exchange) => Path.Combine(RootFolder, exchange);

    /// <summary>
    /// Returns the given symbol in upper case (the form used as a key of the caches and as a folder name).
    /// </summary>
    private static string NormalizeSymbol(string symbol)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(symbol);
        return symbol.ToUpperInvariant();
    }

    /// <summary>
    /// Returns the cache of the given <paramref name="exchange"/> which is guaranteed
    /// to contain the persisted data (if any) of the given <paramref name="symbol"/>.
    /// </summary>
    private Cache.Cache GetCache(string exchange, string symbol)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(exchange);

        lock (_lock)
        {
            if (!_caches.TryGetValue(exchange, out var cache))
                _caches[exchange] = cache = new Cache.Cache { Exchange = exchange };

            if (_loaded.Add((exchange, symbol)))
            {
                try
                {
                    cache.LoadSymbol(GetExchangeFolder(exchange), symbol);
                }
                catch
                {
                    _loaded.Remove((exchange, symbol));
                    throw;
                }
            }

            return cache;
        }
    }

    /// <summary>
    /// Returns the block-grid holding the data of the given symbol and granularity.
    /// </summary>
    private BlockGrid GetGrid(string exchange, string symbol, TimeGranularity granularity) =>
        GetCache(exchange, symbol).GetAssetViewThreadSafe(symbol).GetGridThreadSafe(granularity);

    /// <summary>
    /// Downloads the missing history of the given <paramref name="symbol"/> and <paramref name="granularity"/>
    /// starting from <paramref name="from"/> using the given <paramref name="client"/> and persists the result.
    /// The (partially) downloaded data is persisted even if the operation has failed or has been canceled.
    /// Different symbols can be downloaded at the same time; the updates of the same symbol take turns.
    /// Returns "false" if some of the requests to the exchange have failed.
    /// </summary>
    public async Task<bool> UpdateAsync(IClientCached client, string exchange, string symbol,
        TimeGranularity granularity, DateTime from, CachingProgressReport progressReport,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(client);
        symbol = NormalizeSymbol(symbol);

        var gate = _updateGates.GetOrAdd((exchange, symbol), _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken);

        try
        {
            var cache = await Task.Run(() => GetCache(exchange, symbol), cancellationToken);

            try
            {
                return await client.CacheHistoryAsync(symbol, granularity, from, cache,
                    progressReport, cancellationToken);
            }
            finally
            {
                await Task.Run(() => cache.SaveSymbol(GetExchangeFolder(exchange), symbol), CancellationToken.None);
            }
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>
    /// Brings the history up to date (see <see cref="UpdateAsync"/>) and returns the same candles as
    /// <see cref="GetClosedKLines"/>. If the update fails, the candles stored so far are returned together with a
    /// short description of the problem, which is "null" otherwise. Only a cancellation ends in an exception, and
    /// stored data that can't be read.
    /// </summary>
    /// <param name="client">Client of the exchange, "null" if the exchange is not available.</param>
    /// <param name="exchange">Name of the exchange.</param>
    /// <param name="symbol">The symbol.</param>
    /// <param name="granularity">The granularity.</param>
    /// <param name="from">The earliest open time of the candles.</param>
    /// <param name="to">The open times of the candles are before this moment.</param>
    /// <param name="now">The moment the candles are to be closed at; not later than the call, because
    /// a candle that closes during the download may have been stored before that.</param>
    /// <param name="progressReport">Gets the progress of the download (can be "null").</param>
    /// <param name="cancellationToken">Cancels the download; what has been downloaded so far is kept.</param>
    public async Task<(IReadOnlyList<KLine> Candles, string Problem)> UpdateAndGetClosedKLinesAsync(
        IClientCached client, string exchange, string symbol, TimeGranularity granularity, DateTime from, DateTime to,
        DateTime now, CachingProgressReport progressReport, CancellationToken cancellationToken)
    {
        string problem;

        try
        {
            problem = client == null ? $"{exchange} is not available"
                : await UpdateAsync(client, exchange, symbol, granularity, from, progressReport, cancellationToken)
                    .ConfigureAwait(false) ? null : $"some requests to {exchange} have failed";
        }
        catch (Exception e) when (!cancellationToken.IsCancellationRequested)
        {
            problem = e.Message;
        }

        return await Task.Run(() =>
        {
            // The last stored candle may have been stored while it was still forming. Only a successful
            // update replaces it with what it closed at, so without one it can't be relied on.
            var end = problem == null ? now : Describe(exchange, symbol, granularity).End;
            return (GetClosedKLines(exchange, symbol, granularity, from, to, end < now ? end : now), problem);
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Returns contiguous chronological collection of closed (as of <paramref name="now"/>) k-lines of the
    /// given symbol and granularity whose open times belong to [<paramref name="from"/>, <paramref name="to"/>).
    /// Gaps in the cached data are represented with "invalid" k-lines (see <see cref="KLine.IsInvalid"/>).
    /// </summary>
    public IReadOnlyList<KLine> GetClosedKLines(string exchange, string symbol, TimeGranularity granularity,
        DateTime from, DateTime to, DateTime now)
    {
        symbol = NormalizeSymbol(symbol);
        var data = GetGrid(exchange, symbol, granularity).RetrieveContiguousThreadSafe(from, to);

        var closedCount = data.Count;

        while (closedCount > 0 && data[closedCount - 1].CloseTime >= now)
            closedCount--;

        return data.Take(closedCount).ToArray();
    }

    /// <summary>
    /// Returns summary of the cached history of the given symbol and granularity.
    /// </summary>
    public HistorySummary Describe(string exchange, string symbol, TimeGranularity granularity)
    {
        symbol = NormalizeSymbol(symbol);
        var data = GetGrid(exchange, symbol, granularity).RetrieveContiguousThreadSafe(DateTime.MinValue, DateTime.MaxValue);

        if (data.Count == 0)
            return HistorySummary.Empty;

        return new HistorySummary(data[0].OpenTime, data[^1].CloseTime, data.Count,
            data.Count(x => x.IsInvalid()), (long)data.Count * KLine.SizeInBytes);
    }
}
