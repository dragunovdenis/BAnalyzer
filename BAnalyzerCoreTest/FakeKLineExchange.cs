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

using BAnalyzerCore;
using BAnalyzerCore.Clients;
using BAnalyzerCore.DataStructures;
using BAnalyzerCore.Utils;

namespace BAnalyzerCoreTest;

/// <summary>
/// Simulated exchange serving a deterministic series of hourly k-lines (Binance-like paging semantics:
/// at most <see cref="MaxKLinesPerTime"/> k-lines with open times in [start, end], oldest first).
/// The k-line that is still "forming" at <see cref="Now"/> has its close price equal to its open price,
/// a closed k-line has its close price equal to the open price plus one.
/// </summary>
internal sealed class FakeKLineExchange(DateTime listingTime, DateTime now) : IClient
{
    public static readonly TimeGranularity Hourly = new("1h", 3600);

    public static readonly TimeGranularity Weekly = new("1w", 7 * 24 * 3600);

    private static readonly TimeSpan GapSpan = TimeSpan.FromSeconds(BinanceConstants.KLineTimeGapSec);

    /// <summary>
    /// Open time of the first k-line (must be aligned to an hour).
    /// </summary>
    public DateTime ListingTime { get; } = listingTime;

    /// <summary>
    /// Current time of the exchange.
    /// </summary>
    public DateTime Now { get; set; } = now;

    /// <summary>
    /// Open times of the k-lines that are missing ("downtime" of the exchange).
    /// </summary>
    public HashSet<DateTime> Downtime { get; } = new();

    /// <summary>
    /// If "true" all the requests fail.
    /// </summary>
    public bool Fail { get; set; }

    /// <summary>
    /// Number of the first k-line request that is not answered: it only ends, as a failed one, if it is canceled.
    /// </summary>
    public int FirstHangingRequest { get; set; } = int.MaxValue;

    /// <summary>
    /// If "true", the requests that are not answered don't even end if they are canceled.
    /// </summary>
    public bool IgnoresCancellation { get; set; }

    /// <summary>
    /// The cancellation token of the latest k-line request.
    /// </summary>
    public CancellationToken LatestCancellationToken { get; private set; }

    /// <summary>
    /// Number of k-line requests received so far.
    /// </summary>
    public int RequestCount { get; set; }

    /// <summary>
    /// Invoked on each k-line request.
    /// </summary>
    public Action OnRequest { get; set; }

    public DateTime MinTime { get; } = new(2016, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    public int MaxKLinesPerTime { get; init; } = 1000;

    public IReadOnlyList<TimeGranularity> Granularities { get; } = [Hourly, Weekly];

    /// <summary>
    /// Returns the k-line with the given open time as seen at <see cref="Now"/>.
    /// </summary>
    public KLine Make(DateTime openTime)
    {
        var openPrice = 100.0 + (openTime - ListingTime).TotalHours;
        var closeTime = openTime.Add(Hourly.Span).Subtract(GapSpan);

        return new KLine
        {
            OpenTime = openTime,
            CloseTime = closeTime,
            OpenPrice = openPrice,
            ClosePrice = closeTime >= Now ? openPrice : openPrice + 1,
            HighPrice = openPrice + 2,
            LowPrice = openPrice - 1,
            Volume = 10,
            QuoteVolume = 1000,
            TradeCount = 5,
        };
    }

    /// <summary>
    /// Returns all the k-lines (as seen at <see cref="Now"/>) with open times in [<paramref name="from"/>, now],
    /// the "downtime" k-lines are represented with "invalid" ones.
    /// </summary>
    public IList<KLine> Expected(DateTime from)
    {
        var result = new List<KLine>();

        for (var t = FirstOpenTimeNotBefore(from); t <= Now; t = t.Add(Hourly.Span))
            result.Add(Downtime.Contains(t) ? KLine.Invalid(t, t.Add(Hourly.Span).Subtract(GapSpan)) : Make(t));

        return result;
    }

    private DateTime FirstOpenTimeNotBefore(DateTime time)
    {
        if (time <= ListingTime)
            return ListingTime;

        var hours = Math.Ceiling((time - ListingTime).TotalHours);

        return ListingTime.AddHours(hours);
    }

    /// <summary>
    /// Returns weekly k-lines (starting on Monday) of the weeks with at least one available hourly k-line.
    /// </summary>
    private List<KLine> GetWeeklyKLines(DateTime startTime, DateTime endTime, int maxCount)
    {
        var weeks = Expected(ListingTime).Where(x => !x.IsInvalid()).
            GroupBy(x => x.OpenTime.Date.AddDays(-(((int)x.OpenTime.DayOfWeek + 6) % 7)));

        return weeks.Where(x => x.Key >= startTime && x.Key <= endTime).OrderBy(x => x.Key).Take(maxCount).
            Select(x => x.First() with { OpenTime = x.Key, CloseTime = x.Key.Add(Weekly.Span).Subtract(GapSpan) }).ToList();
    }

    /// <summary>
    /// Waits for the cancellation and reports it the way the clients of the exchanges do: as a failure.
    /// </summary>
    private static async Task<(IList<KLine> KLines, bool Success)> HangAsync(CancellationToken cancellationToken)
    {
        await Task.Delay(Timeout.Infinite, cancellationToken).ContinueWith(_ => { }, CancellationToken.None);
        return ([], false);
    }

    public Task<(IList<KLine> KLines, bool Success)> GetKLinesAsync(string symbol, TimeGranularity granularity,
        DateTime? startTime, DateTime? endTime, int? limit, CancellationToken cancellationToken = default)
    {
        RequestCount++;
        LatestCancellationToken = cancellationToken;
        OnRequest?.Invoke();

        if (RequestCount >= FirstHangingRequest)
            return HangAsync(IgnoresCancellation ? CancellationToken.None : cancellationToken);

        if (Fail)
            return Task.FromResult<(IList<KLine>, bool)>(([], false));

        var end = (endTime ?? Now).Min(Now);
        var maxCount = Math.Min(limit ?? MaxKLinesPerTime, MaxKLinesPerTime);

        if (granularity == Weekly)
            return Task.FromResult<(IList<KLine>, bool)>((GetWeeklyKLines(startTime ?? MinTime, end, maxCount), true));

        var result = new List<KLine>();

        for (var t = FirstOpenTimeNotBefore(startTime ?? MinTime); t <= end && result.Count < maxCount;
             t = t.Add(Hourly.Span))
        {
            if (!Downtime.Contains(t))
                result.Add(Make(t));
        }

        return Task.FromResult<(IList<KLine>, bool)>((result, true));
    }

    public Task<IList<string>> GetSymbolsAsync() => throw new NotSupportedException();
    public Task<IPriceData> GetPriceAsync(string symbol) => throw new NotSupportedException();
    public Task<IMarketStats> GetMarketStatsAsync(string symbol) => throw new NotSupportedException();
    public Task<IOrderBook> GetOrderBookAsync(string symbol, int maxOrderItems = 50) => throw new NotSupportedException();
    public void Dispose() { }
}
