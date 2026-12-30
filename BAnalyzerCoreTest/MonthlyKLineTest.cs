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
using BAnalyzerCore.Cache;
using BAnalyzerCore.Clients;
using BAnalyzerCore.DataStructures;
using Bybit.Net.Objects.Models.V5;

namespace BAnalyzerCoreTest;

/// <summary>
/// Tests of the "one-month" k-lines, whose duration is not constant.
/// </summary>
[TestClass]
public class MonthlyKLineTest
{
    private static readonly TimeGranularity Monthly = new("1M", 30 * 24 * 3600);

    private static readonly DateTime Listing = new(2023, 7, 1, 0, 0, 0, DateTimeKind.Utc);

    private static readonly DateTime Now = new(2026, 1, 15, 12, 0, 0, DateTimeKind.Utc);

    /// <summary>
    /// An exchange providing monthly k-lines in the format of ByBit (i.e. without close time).
    /// </summary>
    private sealed class ByBitLikeExchange : IClient
    {
        public DateTime MinTime => new(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        public int MaxKLinesPerTime => 1000;

        public IReadOnlyList<TimeGranularity> Granularities { get; } =
            [new TimeGranularity("1w", 7 * 24 * 3600), Monthly];

        public Task<(IList<KLine> KLines, bool Success)> GetKLinesAsync(string symbol, TimeGranularity granularity,
            DateTime? startTime, DateTime? endTime, int? limit, CancellationToken cancellationToken = default)
        {
            var result = new List<KLine>();

            // Data of the other granularity is requested only to find out if there is something before the listing time.
            if (granularity != Monthly)
                return Task.FromResult<(IList<KLine>, bool)>((result, true));

            for (var t = Listing; t <= Now; t = t.AddMonths(1))
            {
                if (t >= startTime && t <= endTime)
                    result.Add(new KLine(new BybitKline { StartTime = t, OpenPrice = 1, ClosePrice = 2, LowPrice = 1,
                        HighPrice = 3, Volume = 10, QuoteVolume = 20 }, granularity));
            }

            return Task.FromResult<(IList<KLine>, bool)>((result, true));
        }

        public Task<IList<string>> GetSymbolsAsync() => throw new NotSupportedException();
        public Task<IPriceData> GetPriceAsync(string symbol) => throw new NotSupportedException();
        public Task<IMarketStats> GetMarketStatsAsync(string symbol) => throw new NotSupportedException();
        public Task<IOrderBook> GetOrderBookAsync(string symbol, int maxOrderItems = 50) => throw new NotSupportedException();
        public void Dispose() { }
    }

    [TestMethod]
    [DataRow(2025, 1, 31)]
    [DataRow(2025, 4, 30)]
    [DataRow(2025, 2, 28)]
    [DataRow(2024, 2, 29)]
    [DataRow(2025, 12, 31)]
    public void ByBitKLineCoversTheWholeMonth(int year, int month, int lastDay)
    {
        // Arrange
        var source = new BybitKline { StartTime = new DateTime(year, month, 1, 0, 0, 0, DateTimeKind.Utc) };

        // Act
        var kLine = new KLine(source, Monthly);

        // Assert
        Assert.AreEqual(new DateTime(year, month, lastDay, 23, 59, 59, 999, DateTimeKind.Utc), kLine.CloseTime);
    }

    [TestMethod]
    public void ByBitKLineOfConstantDurationIsNotAffected()
    {
        // Arrange
        var source = new BybitKline { StartTime = new DateTime(2025, 1, 31, 23, 0, 0, DateTimeKind.Utc) };

        // Act
        var kLine = new KLine(source, new TimeGranularity("1h", 3600));

        // Assert
        Assert.AreEqual(new DateTime(2025, 1, 31, 23, 59, 59, 999, DateTimeKind.Utc), kLine.CloseTime);
    }

    [TestMethod]
    public async Task AllTheMonthsOfByBitHistoryAreValid()
    {
        // Arrange
        var cache = new Cache();

        // Act
        var success = await ExchangeClient<ClientBinance>.CacheHistoryAsync(new ByBitLikeExchange(), "BTCUSDT",
            Monthly, DateTime.MinValue, Now, cache, null, CancellationToken.None);

        // Assert
        Assert.IsTrue(success);
        var grid = cache.GetAssetViewThreadSafe("BTCUSDT").GetGridThreadSafe(Monthly);
        var data = grid.RetrieveContiguousThreadSafe(DateTime.MinValue, DateTime.MaxValue);
        Assert.HasCount(31, data);
        Assert.IsFalse(data.Any(x => x.IsInvalid()));
        Assert.IsTrue(grid.CheckChronologicalIntegrity());
    }
}
