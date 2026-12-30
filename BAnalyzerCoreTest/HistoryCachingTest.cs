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
using BAnalyzerCore.Prediction;

namespace BAnalyzerCoreTest;

/// <summary>
/// Tests of the incremental history caching functionality.
/// </summary>
[TestClass]
public class HistoryCachingTest
{
    private const string Symbol = "BTCUSDT";

    private static readonly DateTime Now = new(2026, 1, 1, 12, 30, 0, DateTimeKind.Utc);

    private static readonly TimeGranularity Hourly = FakeKLineExchange.Hourly;

    private static Task<bool> CacheHistoryAsync(FakeKLineExchange exchange, Cache cache, DateTime from,
        CancellationToken cancellationToken = default) =>
        ExchangeClient<ClientBinance>.CacheHistoryAsync(exchange, Symbol, Hourly, from, exchange.Now,
            cache, null, cancellationToken);

    private static BlockGrid Grid(Cache cache) => cache.GetAssetViewThreadSafe(Symbol).GetGridThreadSafe(Hourly);

    private static void AssertSameKLines(IList<KLine> expected, IList<KLine> actual)
    {
        Assert.HasCount(expected.Count, actual);

        for (var i = 0; i < expected.Count; i++)
        {
            Assert.AreEqual(expected[i].OpenTime, actual[i].OpenTime, $"Open time mismatch at {i}");
            Assert.AreEqual(expected[i].CloseTime, actual[i].CloseTime, $"Close time mismatch at {i}");
            Assert.AreEqual(expected[i].ClosePrice, actual[i].ClosePrice, $"Close price mismatch at {i}");
            Assert.AreEqual(expected[i].IsInvalid(), actual[i].IsInvalid(), $"Validity mismatch at {i}");
        }
    }

    private static FakeKLineExchange CreateExchange(int historyHours) =>
        new(new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc).AddHours(-historyHours), Now);

    [TestMethod]
    public async Task EmptyCacheGetsFullHistory()
    {
        // Arrange
        var exchange = CreateExchange(3500);
        var cache = new Cache();

        // Act
        var success = await CacheHistoryAsync(exchange, cache, DateTime.MinValue);

        // Assert
        Assert.IsTrue(success);
        var grid = Grid(cache);
        Assert.IsTrue(grid.CheckChronologicalIntegrity());
        AssertSameKLines(exchange.Expected(exchange.ListingTime),
            grid.RetrieveContiguousThreadSafe(DateTime.MinValue, DateTime.MaxValue));
        Assert.AreEqual(exchange.ListingTime, grid.ZeroTime, "Listing time must be detected");
    }

    [TestMethod]
    public async Task HistoryIsLimitedByFromTime()
    {
        // Arrange
        var exchange = CreateExchange(10000);
        var cache = new Cache();
        var from = Now.AddHours(-1500);

        // Act
        var success = await CacheHistoryAsync(exchange, cache, from);

        // Assert
        Assert.IsTrue(success);
        var grid = Grid(cache);
        Assert.IsLessThanOrEqualTo(from, grid.Begin);
        Assert.IsGreaterThanOrEqualTo(from.AddHours(-1), grid.Begin);
        Assert.IsLessThanOrEqualTo(3, exchange.RequestCount);
    }

    [TestMethod]
    public async Task IncrementalUpdateReplacesFormingKLine()
    {
        // Arrange
        var exchange = CreateExchange(1500);
        var cache = new Cache();
        await CacheHistoryAsync(exchange, cache, DateTime.MinValue);
        var formingKLine = Grid(cache).RetrieveContiguousThreadSafe(DateTime.MinValue, DateTime.MaxValue)[^1];
        Assert.AreEqual(formingKLine.OpenPrice, formingKLine.ClosePrice, "The k-line is expected to be forming");

        exchange.Now = Now.AddHours(30);
        exchange.RequestCount = 0;

        // Act
        var success = await CacheHistoryAsync(exchange, cache, DateTime.MinValue);

        // Assert
        Assert.IsTrue(success);
        Assert.AreEqual(1, exchange.RequestCount, "Only the forward update is expected");
        var data = Grid(cache).RetrieveContiguousThreadSafe(DateTime.MinValue, DateTime.MaxValue);
        AssertSameKLines(exchange.Expected(exchange.ListingTime), data);
        var formerlyForming = data.Single(x => x.OpenTime == formingKLine.OpenTime);
        Assert.AreEqual(formingKLine.OpenPrice + 1, formerlyForming.ClosePrice);
    }

    /// <summary>
    /// The last candle before a gap has been downloaded while it was still being formed.
    /// </summary>
    /// <param name="gapSize">Number of missing candles; a request covers 999 candle intervals.</param>
    [TestMethod]
    [DataRow(1)]
    [DataRow(998)]
    [DataRow(999)]
    [DataRow(1000)]
    [DataRow(1998)]
    public async Task UnfinishedCandleBeforeAGapIsReplaced(int gapSize)
    {
        // Arrange
        var exchange = CreateExchange(3000);
        var cache = new Cache();
        var expected = exchange.Expected(exchange.ListingTime);
        var grid = Grid(cache);
        var old = expected.Take(500).ToArray();
        old[^1] = old[^1] with { ClosePrice = old[^1].OpenPrice };
        grid.Append(old);
        grid.Append(expected.Skip(500 + gapSize).ToArray());

        // Act
        var success = await CacheHistoryAsync(exchange, cache, exchange.ListingTime);

        // Assert
        Assert.IsTrue(success);
        AssertSameKLines(expected, grid.RetrieveContiguousThreadSafe(DateTime.MinValue, DateTime.MaxValue));
    }

    [TestMethod]
    public async Task InternalGapsAreFilled()
    {
        // Arrange
        var exchange = CreateExchange(3000);
        var cache = new Cache();
        var expected = exchange.Expected(exchange.ListingTime);
        var grid = Grid(cache);
        grid.Append(expected.Take(500).ToArray());
        grid.Append(expected.Skip(800).Take(400).ToArray());
        grid.Append(expected.Skip(2500).Take(10).ToArray());

        // Act
        var success = await CacheHistoryAsync(exchange, cache, exchange.ListingTime);

        // Assert
        Assert.IsTrue(success);
        Assert.IsTrue(grid.CheckChronologicalIntegrity());
        AssertSameKLines(expected, grid.RetrieveContiguousThreadSafe(DateTime.MinValue, DateTime.MaxValue));
    }

    [TestMethod]
    public async Task ExchangeDowntimeIsRepresentedWithInvalidKLines()
    {
        // Arrange
        var exchange = CreateExchange(3000);
        var lastOpenTime = exchange.Expected(exchange.ListingTime)[^1].OpenTime;

        // One "downtime" interval crosses the boundary of the first request, the other one does not.
        for (var h = 995; h <= 1003; h++)
            exchange.Downtime.Add(lastOpenTime.AddHours(-h));

        for (var h = 2000; h < 2005; h++)
            exchange.Downtime.Add(lastOpenTime.AddHours(-h));

        var cache = new Cache();

        // Act
        var success = await CacheHistoryAsync(exchange, cache, DateTime.MinValue);

        // Assert
        Assert.IsTrue(success);
        var grid = Grid(cache);
        Assert.IsTrue(grid.CheckChronologicalIntegrity());
        var data = grid.RetrieveContiguousThreadSafe(DateTime.MinValue, DateTime.MaxValue);
        AssertSameKLines(exchange.Expected(exchange.ListingTime), data);
        Assert.AreEqual(14, data.Count(x => x.IsInvalid()));
    }

    [TestMethod]
    [DataRow(900)]
    [DataRow(1100)]
    [DataRow(4000)]
    public async Task HistoryBeforeLongTradingHaltIsDownloaded(int haltHours)
    {
        // Arrange
        var exchange = CreateExchange(10000);
        var lastOpenTime = exchange.Expected(exchange.ListingTime)[^1].OpenTime;

        for (var h = 1500; h < 1500 + haltHours; h++)
            exchange.Downtime.Add(lastOpenTime.AddHours(-h));

        var cache = new Cache();

        // Act
        var success = await CacheHistoryAsync(exchange, cache, DateTime.MinValue);
        var requestCount = exchange.RequestCount;
        await CacheHistoryAsync(exchange, cache, DateTime.MinValue);

        // Assert
        Assert.IsTrue(success);
        var grid = Grid(cache);
        Assert.IsTrue(grid.CheckChronologicalIntegrity());
        AssertSameKLines(exchange.Expected(exchange.ListingTime),
            grid.RetrieveContiguousThreadSafe(DateTime.MinValue, DateTime.MaxValue));
        Assert.AreEqual(exchange.ListingTime, grid.ZeroTime);
        Assert.IsLessThanOrEqualTo(20, requestCount, "The halt must not be scanned page by page");
        Assert.AreEqual(requestCount + 1, exchange.RequestCount, "Only the forward update is expected");
    }

    [TestMethod]
    public async Task HistoryOfDelistedAssetIsDownloaded()
    {
        // Arrange
        var exchange = CreateExchange(8000);
        var data = exchange.Expected(exchange.ListingTime);

        foreach (var kLine in data.TakeLast(5000))
            exchange.Downtime.Add(kLine.OpenTime);

        var cache = new Cache();

        // Act
        var success = await CacheHistoryAsync(exchange, cache, DateTime.MinValue);

        // Assert
        Assert.IsTrue(success);
        AssertSameKLines(data.SkipLast(5000).ToList(),
            Grid(cache).RetrieveContiguousThreadSafe(DateTime.MinValue, DateTime.MaxValue));
    }

    [TestMethod]
    public async Task TradingHaltAfterTheCachedDataIsFilled()
    {
        // Arrange: the halt starts after the first update and is over before the second one.
        var exchange = CreateExchange(500);
        var cache = new Cache();
        await CacheHistoryAsync(exchange, cache, DateTime.MinValue);

        for (var h = 10; h < 2500; h++)
            exchange.Downtime.Add(new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc).AddHours(h));

        exchange.Now = Now.AddHours(3000);

        // Act
        var success = await CacheHistoryAsync(exchange, cache, DateTime.MinValue);

        // Assert
        Assert.IsTrue(success);
        Assert.IsTrue(Grid(cache).CheckChronologicalIntegrity());
        AssertSameKLines(exchange.Expected(exchange.ListingTime),
            Grid(cache).RetrieveContiguousThreadSafe(DateTime.MinValue, DateTime.MaxValue));
    }

    [TestMethod]
    public async Task CancellationLeavesConsistentDataThatCanBeCompletedLater()
    {
        // Arrange
        var exchange = CreateExchange(5000);
        var cache = new Cache();
        using var cts = new CancellationTokenSource();
        exchange.OnRequest = () =>
        {
            if (exchange.RequestCount == 2)
                cts.Cancel();
        };

        // Act
        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            CacheHistoryAsync(exchange, cache, DateTime.MinValue, cts.Token));

        // Assert
        var grid = Grid(cache);
        Assert.IsTrue(grid.CheckChronologicalIntegrity());
        var partialData = grid.RetrieveContiguousThreadSafe(DateTime.MinValue, DateTime.MaxValue);
        // The 1st request returns "max - 1" k-lines, the second one "max" k-lines, one of which is a duplicate.
        Assert.HasCount(2 * exchange.MaxKLinesPerTime - 2, partialData);

        exchange.OnRequest = null;
        Assert.IsTrue(await CacheHistoryAsync(exchange, cache, DateTime.MinValue));
        AssertSameKLines(exchange.Expected(exchange.ListingTime),
            grid.RetrieveContiguousThreadSafe(DateTime.MinValue, DateTime.MaxValue));
    }

    [TestMethod]
    public async Task FailedRequestIsReported()
    {
        // Arrange
        var exchange = CreateExchange(100);
        exchange.Fail = true;
        var cache = new Cache();

        // Act
        var success = await CacheHistoryAsync(exchange, cache, DateTime.MinValue);

        // Assert
        Assert.IsFalse(success);
        Assert.IsEmpty(Grid(cache).Blocks);
    }

    [TestMethod]
    public void ContiguousRetrievalFillsGapsBetweenBlocks()
    {
        // Arrange
        var exchange = CreateExchange(100);
        var expected = exchange.Expected(exchange.ListingTime);
        var grid = new BlockGrid(Hourly);
        grid.Append(expected.Take(10).ToArray());
        grid.Append(expected.Skip(15).Take(10).ToArray());

        // Act
        var data = grid.RetrieveContiguousThreadSafe(expected[5].OpenTime, expected[20].OpenTime);

        // Assert
        Assert.HasCount(15, data);
        Assert.AreEqual(expected[5].OpenTime, data[0].OpenTime);
        Assert.AreEqual(expected[19].OpenTime, data[^1].OpenTime);
        Assert.AreEqual(5, data.Count(x => x.IsInvalid()));
        Assert.IsTrue(data.Skip(5).Take(5).All(x => x.IsInvalid()));

        for (var i = 1; i < data.Count; i++)
            Assert.AreEqual(data[i - 1].OpenTime.Add(Hourly.Span), data[i].OpenTime);
    }

    [TestMethod]
    public async Task HistoryStorePersistsOnlyTheUpdatedSymbol()
    {
        // Arrange
        var root = Path.Combine(Path.GetTempPath(), "BAnalyzerHistoryStoreTest-" + Guid.NewGuid().ToString("N"));

        try
        {
            const string exchangeName = "Binance";
            var exchange = CreateExchange(1200);
            var client = new StubToolClient([])
            {
                CacheHistoryHandler = (symbol, granularity, from, cache, progress, ct) =>
                    ExchangeClient<ClientBinance>.CacheHistoryAsync(exchange, symbol, granularity, from,
                        exchange.Now, cache, progress, ct)
            };

            var otherSymbolFile = Path.Combine(root, exchangeName, "ETHUSDT", "marker.txt");
            Directory.CreateDirectory(Path.GetDirectoryName(otherSymbolFile)!);
            File.WriteAllText(otherSymbolFile, "keep me");

            var store = new HistoryStore(root);

            // Act
            var success = await store.UpdateAsync(client, exchangeName, "btcusdt", Hourly, DateTime.MinValue,
                null, CancellationToken.None);
            var summary = store.Describe(exchangeName, Symbol, Hourly);
            var reloadedStore = new HistoryStore(root);
            var reloadedSummary = reloadedStore.Describe(exchangeName, Symbol, Hourly);
            var closedKLines = reloadedStore.GetClosedKLines(exchangeName, Symbol, Hourly,
                DateTime.MinValue, DateTime.MaxValue, exchange.Now);

            // Assert
            Assert.IsTrue(success);
            Assert.IsTrue(File.Exists(otherSymbolFile), "Data of the other symbols must not be touched");
            Assert.AreEqual(summary, reloadedSummary);
            Assert.AreEqual(1201, summary.CandleCount);
            Assert.AreEqual(0, summary.InvalidCount);
            AssertSameKLines(exchange.Expected(exchange.ListingTime).SkipLast(1).ToList(), closedKLines.ToList());
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>
    /// Runs the given test with a folder for a store which is deleted afterwards.
    /// </summary>
    private static async Task WithStoreFolderAsync(Func<string, Task> test)
    {
        var root = Path.Combine(Path.GetTempPath(), "BAnalyzerHistoryStoreTest-" + Guid.NewGuid().ToString("N"));

        try
        {
            await test(root);
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>
    /// Updates the hourly history of the given symbol.
    /// </summary>
    private static Task<bool> UpdateAsync(HistoryStore store, StubToolClient client, string exchange, string symbol,
        CancellationToken cancellationToken = default) =>
        store.UpdateAsync(client, exchange, symbol, Hourly, DateTime.MinValue, null, cancellationToken);

    [TestMethod]
    [Timeout(20000)]
    public Task UpdateOfOneSymbolDoesNotHoldUpTheOthers() => WithStoreFolderAsync(async root =>
    {
        // Arrange
        var answer = new TaskCompletionSource<bool>();
        var client = new StubToolClient([])
        {
            CacheHistoryHandler = (symbol, _, _, cache, _, _) =>
                symbol == Symbol && cache.Exchange == "Binance" ? answer.Task : Task.FromResult(true)
        };
        var store = new HistoryStore(root);
        var hanging = UpdateAsync(store, client, "Binance", Symbol);

        // Act
        var otherSymbol = await UpdateAsync(store, client, "Binance", "ETHUSDT");
        var otherExchange = await UpdateAsync(store, client, "ByBit", Symbol);
        var isStillHanging = !hanging.IsCompleted;
        answer.SetResult(true);

        // Assert
        Assert.IsTrue(otherSymbol);
        Assert.IsTrue(otherExchange);
        Assert.IsTrue(isStillHanging);
        Assert.IsTrue(await hanging);
    });

    [TestMethod]
    [Timeout(20000)]
    public Task UpdatesOfTheSameSymbolTakeTurns() => WithStoreFolderAsync(async root =>
    {
        // Arrange
        var active = 0;
        var maxActive = 0;
        var client = new StubToolClient([])
        {
            CacheHistoryHandler = async (_, _, _, _, _, _) =>
            {
                maxActive = Math.Max(maxActive, Interlocked.Increment(ref active));
                await Task.Delay(20);
                Interlocked.Decrement(ref active);
                return true;
            }
        };
        var store = new HistoryStore(root);

        // Act (the case of the symbol does not matter)
        await Task.WhenAll(Enumerable.Range(0, 6).Select(i =>
            Task.Run(() => UpdateAsync(store, client, "Binance", i % 2 == 0 ? "BTCUSDT" : "btcusdt"))));

        // Assert
        Assert.AreEqual(1, maxActive);
    });

    [TestMethod]
    [Timeout(60000)]
    public async Task SymbolsCanBeSavedForTheFirstTimeTogether()
    {
        var exchange = CreateExchange(10);
        var client = new StubToolClient([])
        {
            CacheHistoryHandler = (symbol, granularity, from, cache, progress, ct) =>
                ExchangeClient<ClientBinance>.CacheHistoryAsync(exchange, symbol, granularity, from, exchange.Now,
                    cache, progress, ct)
        };
        var symbols = Enumerable.Range(0, 10).Select(x => $"COIN{x}USDT").ToArray();

        // What the symbols share is only written by the first of them, so a new folder is needed every time.
        for (var round = 0; round < 10; round++)
            await WithStoreFolderAsync(async root =>
            {
                var store = new HistoryStore(root);
                await Task.WhenAll(symbols.Select(x => Task.Run(() => UpdateAsync(store, client, "Binance", x))));

                var reloaded = new HistoryStore(root);
                Assert.IsTrue(symbols.All(x => reloaded.Describe("Binance", x, Hourly).CandleCount == 11));
                Assert.AreEqual("Binance", Cache.LoadExchange(Path.Combine(root, "Binance")));
            });
    }

    [TestMethod]
    [Timeout(20000)]
    [DataRow(1, 0, 0, false, DisplayName = "The first request")]
    [DataRow(1, 0, 0, true, DisplayName = "The first request, the client does not react")]
    [DataRow(3, 0, 2 * 1000 - 2, true, DisplayName = "A later request, what was received before is kept")]
    [DataRow(2, 1500, 0, true, DisplayName = "The search for candles before a long halt")]
    public Task CancellationDoesNotWaitForTheExchange(int hangingRequest, int haltHours, int expectedCount,
        bool clientIgnoresCancellation) =>
        WithStoreFolderAsync(async root =>
        {
            // Arrange
            var exchange = CreateExchange(5000);
            exchange.FirstHangingRequest = hangingRequest;
            exchange.IgnoresCancellation = clientIgnoresCancellation;

            for (var hour = 0; hour < haltHours; hour++)
                exchange.Downtime.Add(exchange.ListingTime.AddHours(5000 - hour));

            var client = new StubToolClient([])
            {
                CacheHistoryHandler = (symbol, granularity, from, cache, progress, ct) =>
                    ExchangeClient<ClientBinance>.CacheHistoryAsync(exchange, symbol, granularity, from, exchange.Now,
                        cache, progress, ct)
            };
            using var cancellation = new CancellationTokenSource();
            exchange.OnRequest = () =>
            {
                if (exchange.RequestCount == hangingRequest)
                    cancellation.CancelAfter(50);
            };

            var store = new HistoryStore(root);

            // Act
            await Assert.ThrowsAsync<OperationCanceledException>(() =>
                UpdateAsync(store, client, "Binance", Symbol, cancellation.Token));

            // Assert
            Assert.AreEqual(hangingRequest, exchange.RequestCount);
            Assert.AreEqual(cancellation.Token, exchange.LatestCancellationToken, "The client must be told too");
            Assert.AreEqual(expectedCount, new HistoryStore(root).Describe("Binance", Symbol, Hourly).CandleCount);

            exchange.FirstHangingRequest = int.MaxValue;
            Assert.IsTrue(await UpdateAsync(store, client, "Binance", Symbol), "The symbol must not stay locked");
        });

    [TestMethod]
    public async Task RequestThatFailsBecauseOfTheCancellationIsNotReportedAsAFailure()
    {
        // Arrange
        using var cancellation = new CancellationTokenSource();
        var exchange = CreateExchange(100);
        exchange.Fail = true;
        exchange.OnRequest = cancellation.Cancel;

        // Act and assert
        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            CacheHistoryAsync(exchange, new Cache(), DateTime.MinValue, cancellation.Token));
    }
}
