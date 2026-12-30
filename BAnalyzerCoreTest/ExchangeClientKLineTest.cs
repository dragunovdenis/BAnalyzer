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
using FluentAssertions;

namespace BAnalyzerCoreTest;

/// <summary>
/// Tests of <see cref="ExchangeClient{C}.GetKLinesAsync"/>: what a caller gets
/// from the cache standing between it and the exchange.
/// </summary>
[TestClass]
public class ExchangeClientKLineTest
{
    /// <summary>
    /// What a test sets up for the clients it constructs.
    /// </summary>
    private sealed class Scene(FakeKLineExchange exchange)
    {
        /// <summary>
        /// The simulated exchange.
        /// </summary>
        public FakeKLineExchange Exchange { get; } = exchange;

        /// <summary>
        /// The intervals the exchange was asked for, in order.
        /// </summary>
        public List<(DateTime? Start, DateTime? End)> Requests { get; } = [];

        /// <summary>
        /// By how much the clock of the client is ahead of the one of the exchange.
        /// </summary>
        public TimeSpan ClockAhead { get; set; }

        /// <summary>
        /// Whether the exchange takes its time to answer, so that the
        /// callers that are served at the same time actually interleave.
        /// </summary>
        public bool SlowExchange { get; set; }

        /// <summary>
        /// Tells which requests (by their start times) the exchange answers
        /// with "no k-lines" instead of the data it has.
        /// </summary>
        public Func<DateTime?, bool> AnswersEmpty { get; set; }

        /// <summary>
        /// Tells which requests (by their start times) the exchange fails to answer.
        /// </summary>
        public Func<DateTime?, bool> FailsToAnswer { get; set; }

        /// <summary>
        /// Whether the exchange delivers the newest k-lines of an interval
        /// that holds more than it delivers at once (the oldest ones otherwise).
        /// </summary>
        public bool NewestFirst { get; set; }

        /// <summary>
        /// What the exchange does to its answers before sending them (nothing if "null").
        /// </summary>
        public Func<IList<KLine>, IList<KLine>> Distort { get; set; }

        /// <summary>
        /// The moment the client believes it is.
        /// </summary>
        public DateTime ClientNow => Exchange.Now + ClockAhead;
    }

    /// <summary>
    /// A client that can be constructed without arguments, as
    /// <see cref="ExchangeClient{C}"/> requires, and serves the requests with
    /// the simulated exchange of the test that is currently running.
    /// </summary>
    private sealed class AmbientClient : IClient
    {
        private static readonly AsyncLocal<Scene> Ambient = new();

        /// <summary>
        /// The scene of the test that is currently running.
        /// </summary>
        public static Scene Scene
        {
            get => Ambient.Value;
            set => Ambient.Value = value;
        }

        private readonly Scene _scene =
            Scene ?? throw new InvalidOperationException("The test has not set the scene up.");

        private FakeKLineExchange Exchange => _scene.Exchange;

        public IReadOnlyList<TimeGranularity> Granularities => Exchange.Granularities;
        public DateTime MinTime => Exchange.MinTime;
        public int MaxKLinesPerTime => Exchange.MaxKLinesPerTime;

        public async Task<(IList<KLine> KLines, bool Success)> GetKLinesAsync(string symbol,
            TimeGranularity granularity, DateTime? startTime, DateTime? endTime, int? limit,
            CancellationToken cancellationToken = default)
        {
            lock (_scene.Requests) _scene.Requests.Add((startTime, endTime));

            if (_scene.SlowExchange)
                await Task.Delay(20);

            if (_scene.FailsToAnswer?.Invoke(startTime) == true)
                return ([], false);

            if (_scene.AnswersEmpty?.Invoke(startTime) == true)
                return ([], true);

            var answer = _scene.NewestFirst
                ? await GetNewestAsync(symbol, granularity, startTime, endTime)
                : await Exchange.GetKLinesAsync(symbol, granularity, startTime, endTime, limit);

            return answer.Success && _scene.Distort != null ? (_scene.Distort(answer.KLines), true) : answer;
        }

        /// <summary>
        /// Returns the newest k-lines of the given interval, as many as the
        /// exchange delivers at once (in chronological order).
        /// </summary>
        private async Task<(IList<KLine> KLines, bool Success)> GetNewestAsync(string symbol,
            TimeGranularity granularity, DateTime? startTime, DateTime? endTime)
        {
            var all = new List<KLine>();
            var start = startTime;

            while (true)
            {
                var (page, success) = await Exchange.GetKLinesAsync(symbol, granularity, start, endTime, null);

                if (!success) return ([], false);

                all.AddRange(page);

                if (page.Count < Exchange.MaxKLinesPerTime) break;

                start = page[^1].OpenTime.AddSeconds(1);
            }

            return (all.TakeLast(Exchange.MaxKLinesPerTime).ToList(), true);
        }

        public Task<IList<string>> GetSymbolsAsync() => Exchange.GetSymbolsAsync();
        public Task<IPriceData> GetPriceAsync(string symbol) => Exchange.GetPriceAsync(symbol);
        public Task<IMarketStats> GetMarketStatsAsync(string symbol) => Exchange.GetMarketStatsAsync(symbol);

        public Task<IOrderBook> GetOrderBookAsync(string symbol, int maxOrderItems = 50) =>
            Exchange.GetOrderBookAsync(symbol, maxOrderItems);

        public void Dispose() { }
    }

    private const string Symbol = "BTCUSDT";
    private static readonly TimeGranularity Hourly = FakeKLineExchange.Hourly;

    /// <summary>
    /// The beginning of an hour.
    /// </summary>
    private static readonly DateTime Hour = new(2025, 3, 10, 12, 0, 0, DateTimeKind.Utc);

    /// <summary>
    /// Creates a simulated exchange that has been listing the asset for the
    /// given number of hours as of <paramref name="now"/>, together with a
    /// client of it.
    /// </summary>
    private static (Scene Scene, ExchangeClient<AmbientClient> Client) Create(DateTime now,
        int hoursListed, int maxKLinesPerTime = 1000)
    {
        var listing = new DateTime(now.Year, now.Month, now.Day, now.Hour, 0, 0, DateTimeKind.Utc)
            .AddHours(-hoursListed);

        var scene = new Scene(new FakeKLineExchange(listing, now) { MaxKLinesPerTime = maxKLinesPerTime });
        AmbientClient.Scene = scene;

        return (scene, new ExchangeClient<AmbientClient> { UtcNow = () => scene.ClientNow });
    }

    /// <summary>
    /// Asks the given client for the k-lines of the last <paramref name="hours"/> hours.
    /// </summary>
    private static Task<(IList<KLine> Data, bool Success)> GetLastHoursAsync(Scene scene,
        ExchangeClient<AmbientClient> client, double hours, bool ensureLatestData = true) =>
        client.GetKLinesAsync(Symbol, Hourly, scene.ClientNow.AddHours(-hours), scene.ClientNow, ensureLatestData);

    [TestMethod]
    public async Task GetKLinesAsync_HistoryShorterThanRequested_ReturnsWhatThereIsOnTheFirstCall()
    {
        // Arrange: the asset was listed 100 hours ago.
        var (scene, client) = Create(Hour.AddMinutes(30), hoursListed: 100);
        var exchange = scene.Exchange;

        // Act: 252 hours are asked for.
        var (data, success) = await GetLastHoursAsync(scene, client, 252);

        // Assert: the caller must not have to ask twice to learn that the
        // history simply begins later.
        success.Should().BeTrue();
        data.Should().NotBeNull();
        data.Should().BeEquivalentTo(exchange.Expected(exchange.ListingTime), x => x.WithStrictOrdering());
        data.Should().HaveCount(101, "100 closed k-lines and the one that is forming");
        scene.Requests.Should().HaveCount(3,
            "one for the data, one that finds nothing older nearby, and one to make sure that there is nothing older at all");
    }

    [TestMethod]
    public async Task GetKLinesAsync_HistoryShorterThanRequested_IsServedFromTheCacheAfterwards()
    {
        var (scene, client) = Create(Hour.AddMinutes(30), hoursListed: 100);

        await GetLastHoursAsync(scene, client, 252, ensureLatestData: false);

        var requests = scene.Requests.Count;

        var (data, _) = await GetLastHoursAsync(scene, client, 252, ensureLatestData: false);

        data.Should().HaveCount(101);
        scene.Requests.Should().HaveCount(requests, "the beginning of the history is known by now");
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task GetKLinesAsync_KLineCachedWhileForming_GetsItsFinalPriceOnceItHasClosed(bool ensureLatestData)
    {
        // Arrange: the k-line of the current hour is cached half-way through.
        var (scene, client) = Create(Hour.AddMinutes(30), hoursListed: 2000);
        var exchange = scene.Exchange;

        var (before, _) = await GetLastHoursAsync(scene, client, 5, ensureLatestData);

        before[^1].OpenTime.Should().Be(Hour);
        before[^1].ClosePrice.Should().Be(before[^1].OpenPrice, "that is how the simulated k-line looks while forming");

        // Act: the same question is asked in the next hour.
        exchange.Now = Hour.AddHours(1).AddMinutes(10);

        var (after, success) = await GetLastHoursAsync(scene, client, 5, ensureLatestData);

        // Assert: what was cached is a price from the middle of the hour, and
        // it must not be passed off as the closing one.
        success.Should().BeTrue();
        after.Should().BeEquivalentTo(exchange.Expected(after[0].OpenTime), x => x.WithStrictOrdering());

        var closed = after.Single(x => x.OpenTime == Hour);

        closed.ClosePrice.Should().Be(closed.OpenPrice + 1);
        after[^1].OpenTime.Should().Be(Hour.AddHours(1));
    }

    [TestMethod]
    public async Task GetKLinesAsync_KLineCachedWhileForming_IsCorrectedAfterALongerPauseToo()
    {
        // Arrange
        var (scene, client) = Create(Hour.AddMinutes(30), hoursListed: 2000);
        var exchange = scene.Exchange;

        await GetLastHoursAsync(scene, client, 5);

        // Act: a day later.
        exchange.Now = Hour.AddHours(24).AddMinutes(10);

        var (after, _) = await GetLastHoursAsync(scene, client, 30);

        // Assert
        after.Should().BeEquivalentTo(exchange.Expected(after[0].OpenTime), x => x.WithStrictOrdering());
        after.Single(x => x.OpenTime == Hour).ClosePrice.Should().Be(after.Single(x => x.OpenTime == Hour).OpenPrice + 1);
    }

    [TestMethod]
    public async Task GetKLinesAsync_KLineCachedWhileForming_IsCorrectedEvenIfTheCacheCoversTheRequest()
    {
        // Arrange: the k-line of the current hour is cached half-way through.
        var (scene, client) = Create(Hour.AddMinutes(30), hoursListed: 2000);
        var exchange = scene.Exchange;

        await GetLastHoursAsync(scene, client, 5);

        // Act: much later, an interval that ends within that very k-line is
        // asked for. The cache covers it, so nothing has to be filled in.
        exchange.Now = Hour.AddHours(30);

        var (data, _) = await client.GetKLinesAsync(Symbol, Hourly, Hour.AddHours(-5), Hour.AddMinutes(45), true);

        // Assert: this is what a chart moved slightly away from "now" shows as its last candle.
        data[^1].OpenTime.Should().Be(Hour);
        data[^1].ClosePrice.Should().Be(data[^1].OpenPrice + 1);
    }

    [TestMethod]
    public async Task GetKLinesAsync_RepeatedWithinTheSameKLine_OnlyRefreshesTheFormingOne()
    {
        // Arrange
        var (scene, client) = Create(Hour.AddMinutes(30), hoursListed: 2000);

        await GetLastHoursAsync(scene, client, 5);

        var requests = scene.Requests.Count;

        // Act: a minute later.
        scene.Exchange.Now = Hour.AddMinutes(31);

        var (data, _) = await GetLastHoursAsync(scene, client, 5);

        // Assert: the correction of the closed k-lines must not turn every
        // call into a download.
        scene.Requests.Should().HaveCount(requests + 1);
        data[^1].OpenTime.Should().Be(Hour);
    }

    [TestMethod]
    public async Task GetKLinesAsync_NewKLineOpens_TakesTwoRequestsOnceAndOneAfterwards()
    {
        // Arrange: a chart that asks every now and then.
        var (scene, client) = Create(Hour.AddMinutes(59), hoursListed: 2000);
        var exchange = scene.Exchange;

        await GetLastHoursAsync(scene, client, 5);

        var requests = scene.Requests.Count;

        // Act: the next k-line has opened.
        exchange.Now = Hour.AddHours(1).AddSeconds(5);

        var (atTheBoundary, _) = await GetLastHoursAsync(scene, client, 5);
        var boundaryRequests = scene.Requests.Count - requests;

        exchange.Now = Hour.AddHours(1).AddSeconds(6);

        var (after, _) = await GetLastHoursAsync(scene, client, 5);

        // Assert: one request brings the new k-line, and the k-line that has
        // just closed is retrieved anew twice: once because our clock says
        // that it has closed, and once more because the exchange has proven
        // it by reporting the next one. After that it is one per call again.
        boundaryRequests.Should().Be(3);
        (scene.Requests.Count - requests - boundaryRequests).Should().Be(1);

        atTheBoundary.Single(x => x.OpenTime == Hour).ClosePrice.Should().Be(
            atTheBoundary.Single(x => x.OpenTime == Hour).OpenPrice + 1);
        after.Should().BeEquivalentTo(exchange.Expected(after[0].OpenTime), x => x.WithStrictOrdering());
        after[^1].OpenTime.Should().Be(Hour.AddHours(1));
    }

    [TestMethod]
    public async Task GetKLinesAsync_ClockAheadOfTheExchange_KeepsReturningWhatIsCached()
    {
        // Arrange: the cache is filled in, and then the clock of this
        // computer reaches the next hour five seconds before the exchange does.
        var (scene, client) = Create(Hour.AddMinutes(30), hoursListed: 2000);

        var (before, _) = await GetLastHoursAsync(scene, client, 5);

        scene.Exchange.Now = Hour.AddMinutes(59).AddSeconds(58);
        scene.ClockAhead = TimeSpan.FromSeconds(5);

        var requests = scene.Requests.Count;

        // Act
        var (data, success) = await GetLastHoursAsync(scene, client, 5);

        // Assert: the exchange has nothing newer yet. That is no reason to
        // leave a chart without its data, nor to ask the exchange repeatedly.
        success.Should().BeTrue();
        data.Should().NotBeNull();
        data[^1].OpenTime.Should().Be(Hour);
        data.Count.Should().BeGreaterThanOrEqualTo(before.Count - 1);
        (scene.Requests.Count - requests).Should().BeLessThanOrEqualTo(2);
    }

    [TestMethod]
    public async Task GetKLinesAsync_TradingHalted_KeepsReturningWhatIsCachedWithoutRepeatingItself()
    {
        // Arrange: the exchange stops producing k-lines after the current one.
        var (scene, client) = Create(Hour.AddMinutes(30), hoursListed: 2000);
        var exchange = scene.Exchange;

        await GetLastHoursAsync(scene, client, 5);

        for (var i = 1; i <= 10; i++)
            exchange.Downtime.Add(Hour.AddHours(i));

        exchange.Now = Hour.AddHours(3).AddMinutes(10);

        // Act: two calls in a row, as a chart would make them.
        var (first, firstSuccess) = await GetLastHoursAsync(scene, client, 8);
        var requestsOfTheFirst = scene.Requests.Count;

        var (second, _) = await GetLastHoursAsync(scene, client, 8);
        var requestsOfTheSecond = scene.Requests.Count - requestsOfTheFirst;

        // Assert
        firstSuccess.Should().BeTrue();
        first.Should().NotBeNull();
        first[^1].OpenTime.Should().Be(Hour);
        first[^1].ClosePrice.Should().Be(first[^1].OpenPrice + 1, "the last k-line has closed in the meantime");
        second.Should().NotBeNull();

        requestsOfTheSecond.Should().Be(1, "nothing is gained by asking the same thing several times");
    }

    [TestMethod]
    public async Task GetKLinesAsync_ExchangeHavingNothingForTheInterval_IsAskedOnce()
    {
        // Arrange: the asset was listed ten hours ago.
        var (scene, client) = Create(Hour.AddMinutes(30), hoursListed: 10);

        // Act: an interval that had ended long before that.
        var (data, success) = await client.GetKLinesAsync(Symbol, Hourly,
            Hour.AddHours(-500), Hour.AddHours(-100), ensureLatestData: true);

        // Assert
        success.Should().BeTrue();
        data.Should().BeNullOrEmpty();
        scene.Requests.Should().HaveCount(1, "an answer that brought nothing is not going to bring more when repeated");
    }

    [TestMethod]
    public async Task GetKLinesAsync_FailingExchange_ReportsTheFailureOnce()
    {
        var (scene, client) = Create(Hour.AddMinutes(30), hoursListed: 2000);
        scene.Exchange.Fail = true;

        var (_, success) = await GetLastHoursAsync(scene, client, 5);

        success.Should().BeFalse();
        scene.Requests.Should().HaveCount(1, "a request that has failed is not worth repeating at once");
    }

    [TestMethod]
    [DataRow(500, 1)]
    [DataRow(999, 2)]
    [DataRow(1000, 2)]
    [DataRow(1001, 2)]
    [DataRow(1500, 2)]
    [DataRow(2000, 3)]
    public async Task GetKLinesAsync_MoreThanASingleRequestDelivers_IsRetrievedPieceByPiece(int hours, int requests)
    {
        // Arrange: nothing is cached and the exchange delivers 1000 k-lines at once.
        var (scene, client) = Create(Hour.AddMinutes(30), hoursListed: 5000);

        // Act
        var (data, success) = await GetLastHoursAsync(scene, client, hours);

        // Assert: the limit of the exchange is not a concern of the caller.
        // The data begins with the k-line the interval begins within.
        success.Should().BeTrue();
        data.Should().NotBeNull();
        data.Should().BeEquivalentTo(scene.Exchange.Expected(Hour.AddHours(-hours)), x => x.WithStrictOrdering());
        data.Should().HaveCount(hours + 1, "that many closed k-lines and the one that is forming");

        scene.Requests.Should().HaveCount(requests, "no more than the amount of the data calls for");
    }

    [TestMethod]
    public async Task GetKLinesAsync_LongIntervalEndingInThePast_IsRetrievedPieceByPiece()
    {
        // Arrange
        var (scene, client) = Create(Hour.AddMinutes(30), hoursListed: 5000);

        // Act: 2500 hours that ended 500 hours ago.
        var (data, success) = await client.GetKLinesAsync(Symbol, Hourly,
            Hour.AddHours(-3000), Hour.AddHours(-500).AddMinutes(20), ensureLatestData: true);

        // Assert
        success.Should().BeTrue();
        data.Should().NotBeNull();
        data[0].OpenTime.Should().Be(Hour.AddHours(-3000));
        data[^1].OpenTime.Should().Be(Hour.AddHours(-500));
        data.Should().HaveCount(2501);
        data.Should().OnlyContain(x => x.ClosePrice == x.OpenPrice + 1, "all of them have closed long ago");
        scene.Requests.Count.Should().BeLessThanOrEqualTo(4);
    }

    [TestMethod]
    public async Task GetKLinesAsync_LongIntervalReachingBeyondTheListing_ReturnsTheWholeHistory()
    {
        // Arrange: 1500 hours of history, of which 2000 are asked for.
        var (scene, client) = Create(Hour.AddMinutes(30), hoursListed: 1500);

        // Act
        var (data, success) = await GetLastHoursAsync(scene, client, 2000);

        // Assert
        success.Should().BeTrue();
        data.Should().BeEquivalentTo(scene.Exchange.Expected(scene.Exchange.ListingTime), x => x.WithStrictOrdering());
        data.Should().HaveCount(1501);
    }

    [TestMethod]
    public async Task GetKLinesAsync_LongIntervalPartlyCached_RetrievesOnlyWhatIsMissing()
    {
        // Arrange: the most recent part is in the cache already (a single
        // request, which brings as many k-lines as the exchange delivers at once).
        var (scene, client) = Create(Hour.AddMinutes(30), hoursListed: 5000);

        var (cached, _) = await GetLastHoursAsync(scene, client, 500);

        scene.Requests.Should().HaveCount(1);
        var cachedFrom = scene.Requests[0].Start!.Value;

        scene.Requests.Clear();

        // Act
        var (data, _) = await GetLastHoursAsync(scene, client, 1500);

        // Assert: what is cached is not downloaded again (the forming k-line
        // aside, which is refreshed with a request of its own).
        cached.Should().NotBeNull();
        data.Should().BeEquivalentTo(scene.Exchange.Expected(Hour.AddHours(-1500)), x => x.WithStrictOrdering());

        var downloads = scene.Requests.Where(x => x.Start != Hour).ToArray();

        downloads.Should().ContainSingle().Which.End.Should().BeOnOrBefore(cachedFrom.AddHours(1));
    }

    [TestMethod]
    [DataRow(2)]
    [DataRow(3)]
    [DataRow(4)]
    [DataRow(100)]
    public async Task GetKLinesAsync_ExchangeDeliveringLittleAtOnce_StillGetsEverything(int maxKLinesPerTime)
    {
        // Arrange
        var (scene, client) = Create(Hour.AddMinutes(30), hoursListed: 5000, maxKLinesPerTime);
        var hours = Math.Min(950, maxKLinesPerTime * 9);

        // Act: a long interval on an empty cache...
        var (data, success) = await GetLastHoursAsync(scene, client, hours);

        // Assert
        success.Should().BeTrue();
        data.Should().BeEquivalentTo(scene.Exchange.Expected(Hour.AddHours(-hours)), x => x.WithStrictOrdering());

        // Act: ...and the same interval a few hours later, when the cache has to be extended forward.
        scene.Exchange.Now = Hour.AddHours(3).AddMinutes(30);

        var (later, _) = await GetLastHoursAsync(scene, client, hours);

        // Assert
        later.Should().NotBeNull();
        later.Should().BeEquivalentTo(scene.Exchange.Expected(Hour.AddHours(3 - hours)), x => x.WithStrictOrdering());
    }

    [TestMethod]
    public async Task GetKLinesAsync_GapBetweenTwoCachedParts_IsFilledIn()
    {
        // Arrange: an exchange that delivers 100 k-lines at once, and two
        // parts of the history in the cache that do not touch each other.
        var (scene, client) = Create(Hour.AddMinutes(30), hoursListed: 5000, maxKLinesPerTime: 100);

        await client.GetKLinesAsync(Symbol, Hourly, Hour.AddHours(-420), Hour.AddHours(-400), false);
        await GetLastHoursAsync(scene, client, 20);

        // Act: an interval that spans both of them and what lies between.
        var (data, success) = await GetLastHoursAsync(scene, client, 430);

        // Assert
        success.Should().BeTrue();
        data.Should().NotBeNull();
        data.Should().BeEquivalentTo(scene.Exchange.Expected(Hour.AddHours(-430)), x => x.WithStrictOrdering());
    }

    [TestMethod]
    public async Task GetKLinesAsync_SeveralCallersAtOnce_DoNotMultiplyTheRequests()
    {
        // Arrange: an exchange that takes its time, so that the callers interleave.
        var (scene, client) = Create(Hour.AddMinutes(30), hoursListed: 5000);
        scene.SlowExchange = true;

        // Act: the same long interval is asked for by three callers at once.
        var results = await Task.WhenAll(Enumerable.Range(0, 3)
            .Select(_ => GetLastHoursAsync(scene, client, 2000, ensureLatestData: false)));

        // Assert: everyone gets the data...
        var expected = scene.Exchange.Expected(Hour.AddHours(-2000));

        foreach (var (data, success) in results)
        {
            success.Should().BeTrue();
            data.Should().BeEquivalentTo(expected, x => x.WithStrictOrdering());
        }

        // ...while the pieces that follow the first one are downloaded once,
        // not once per caller (which would be nine requests).
        scene.Requests.Count.Should().BeLessThanOrEqualTo(5);
    }

    [TestMethod]
    public async Task GetKLinesAsync_UnreasonablyLongInterval_IsRefusedBeforeAnythingIsRequested()
    {
        // Arrange: years of hours from an exchange that delivers 100 of them at once.
        var (scene, client) = Create(Hour.AddMinutes(30), hoursListed: 50000, maxKLinesPerTime: 100);

        // Act
        var act = () => GetLastHoursAsync(scene, client, 40000);

        // Assert: a caller that is not going to get the data must not cost
        // the exchange a series of requests.
        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("*Too large*");
        scene.Requests.Should().BeEmpty();
    }

    /// <summary>
    /// Returns the closing price a k-line of the simulated exchange has once it has closed.
    /// </summary>
    private static double FinalClose(KLine kLine) => kLine.OpenPrice + 1;

    [TestMethod]
    public async Task GetKLinesAsync_ExchangeUnreachable_StillServesWhatIsCached()
    {
        // Arrange: the cache is filled in while the current k-line is forming, then the exchange goes away.
        var (scene, client) = Create(Hour.AddMinutes(30), hoursListed: 2000);

        await GetLastHoursAsync(scene, client, 5);

        scene.Exchange.Now = Hour.AddHours(1).AddMinutes(10);
        scene.Exchange.Fail = true;
        scene.Requests.Clear();

        // Act: an interval of the past that the cache covers, and one that
        // includes the k-line that is to be corrected.
        var (past, pastSuccess) = await client.GetKLinesAsync(Symbol, Hourly, Hour.AddHours(-4), Hour.AddHours(-1), true);
        var requestsForThePast = scene.Requests.Count;

        var (recent, recentSuccess) = await client.GetKLinesAsync(Symbol, Hourly, Hour.AddHours(-4), Hour.AddMinutes(50), true);
        var requestsForTheRecent = scene.Requests.Count - requestsForThePast;

        var (again, _) = await client.GetKLinesAsync(Symbol, Hourly, Hour.AddHours(-4), Hour.AddMinutes(50), true);
        var requestsForTheRepetition = scene.Requests.Count - requestsForThePast - requestsForTheRecent;

        // Assert: a correction that can't be made is no reason to refuse the
        // data that is there, nor to try again with every call.
        pastSuccess.Should().BeTrue();
        past.Should().HaveCount(3, "the k-lines opened within the three hours of the interval");
        requestsForThePast.Should().Be(0, "the k-line to be corrected lies outside the interval");

        recentSuccess.Should().BeTrue();
        recent.Should().HaveCount(5);
        requestsForTheRecent.Should().Be(1, "one attempt to correct the k-line");

        again.Should().HaveCount(5);
        requestsForTheRepetition.Should().Be(0, "the next attempt is due later");
    }

    [TestMethod]
    public async Task GetKLinesAsync_ExchangeUnreachableThenBack_CorrectsTheKLineAfterAll()
    {
        // Arrange
        var (scene, client) = Create(Hour.AddMinutes(30), hoursListed: 2000);
        var exchange = scene.Exchange;

        await GetLastHoursAsync(scene, client, 5);

        exchange.Now = Hour.AddHours(1).AddMinutes(10);
        exchange.Fail = true;

        await client.GetKLinesAsync(Symbol, Hourly, Hour.AddHours(-4), Hour.AddMinutes(50), true);

        // Act: the exchange is back a minute later.
        exchange.Fail = false;
        exchange.Now = Hour.AddHours(1).AddMinutes(11);

        var (data, _) = await client.GetKLinesAsync(Symbol, Hourly, Hour.AddHours(-4), Hour.AddMinutes(50), true);

        // Assert
        data[^1].OpenTime.Should().Be(Hour);
        data[^1].ClosePrice.Should().Be(FinalClose(data[^1]));
    }

    [TestMethod]
    public async Task GetKLinesAsync_ClockAheadOfTheExchange_DoesNotTakeAFormingKLineForAFinalOne()
    {
        // Arrange: the clock of this computer is three seconds ahead.
        var (scene, client) = Create(Hour.AddMinutes(30), hoursListed: 2000);
        var exchange = scene.Exchange;

        scene.ClockAhead = TimeSpan.FromSeconds(3);

        await GetLastHoursAsync(scene, client, 5);

        // Act: a call at the moment the k-line has closed here but not yet there...
        exchange.Now = Hour.AddMinutes(59).AddSeconds(57);

        var (early, _) = await GetLastHoursAsync(scene, client, 5);

        // ...and one a little later.
        exchange.Now = Hour.AddHours(1).AddSeconds(10);

        var (later, _) = await GetLastHoursAsync(scene, client, 5);

        // Assert: what the exchange reported at the first of the two moments
        // was a price of a k-line still forming, and must not have been
        // taken for its closing price.
        early.Should().NotBeNull();

        var closed = later.Single(x => x.OpenTime == Hour);

        closed.ClosePrice.Should().Be(FinalClose(closed));
    }

    [TestMethod]
    public async Task GetKLinesAsync_KLineJustClosed_IsNotAskedAboutOnceTheExchangeHasMovedOn()
    {
        // Arrange
        var (scene, client) = Create(Hour.AddMinutes(59), hoursListed: 2000);
        var exchange = scene.Exchange;

        await GetLastHoursAsync(scene, client, 5);

        async Task<int> CallAt(DateTime now)
        {
            exchange.Now = now;
            var before = scene.Requests.Count(x => x.Start == Hour);
            await GetLastHoursAsync(scene, client, 5);

            return scene.Requests.Count(x => x.Start == Hour) - before;
        }

        // Act / Assert: the k-line is settled by the call that sees the next
        // one, and costs nothing afterwards.
        (await CallAt(Hour.AddHours(1).AddSeconds(1))).Should().Be(2);
        (await CallAt(Hour.AddHours(1).AddSeconds(2))).Should().Be(0);
        (await CallAt(Hour.AddHours(1).AddSeconds(30))).Should().Be(0);
    }

    [TestMethod]
    [DataRow(3)]
    [DataRow(8)]
    [DataRow(45)]
    public async Task GetKLinesAsync_ClockFarAheadOfTheExchange_StillEndsUpWithTheClosingPrice(int secondsAhead)
    {
        // Arrange: a chart that asks every second around the end of an hour,
        // on a computer whose clock is ahead of the one of the exchange.
        var (scene, client) = Create(Hour.AddMinutes(30), hoursListed: 2000);
        var exchange = scene.Exchange;

        scene.ClockAhead = TimeSpan.FromSeconds(secondsAhead);

        await GetLastHoursAsync(scene, client, 5);

        // Act
        IList<KLine> data = null;

        for (var second = -60; second <= 15; second++)
        {
            exchange.Now = Hour.AddHours(1).AddSeconds(second);
            (data, _) = await GetLastHoursAsync(scene, client, 5);
        }

        // Assert: our clock declares the k-line closed while it is still
        // trading on the exchange, but it is the exchange that has the last word.
        var closed = data.Single(x => x.OpenTime == Hour);

        closed.ClosePrice.Should().Be(FinalClose(closed));
    }

    [TestMethod]
    public async Task GetKLinesAsync_CorrectionAnsweredWithNothing_IsAttemptedAgainLater()
    {
        // Arrange: right after the k-line has closed the exchange does not report it.
        var (scene, client) = Create(Hour.AddMinutes(30), hoursListed: 2000);
        var exchange = scene.Exchange;

        await GetLastHoursAsync(scene, client, 5);

        exchange.Now = Hour.AddHours(1).AddSeconds(20);
        scene.AnswersEmpty = start => start == Hour;

        var (first, _) = await GetLastHoursAsync(scene, client, 5);

        // Act: a minute later it does.
        scene.AnswersEmpty = null;
        exchange.Now = Hour.AddHours(1).AddMinutes(1);

        var (second, _) = await GetLastHoursAsync(scene, client, 5);

        // Assert: a single empty answer must not leave the stale price in place for good.
        first.Should().NotBeNull();

        var closed = second.Single(x => x.OpenTime == Hour);

        closed.ClosePrice.Should().Be(FinalClose(closed));
    }

    [TestMethod]
    public async Task GetKLinesAsync_KLineTheExchangeNeverReports_IsGivenUpEventually()
    {
        // Arrange
        var (scene, client) = Create(Hour.AddMinutes(30), hoursListed: 2000);
        var exchange = scene.Exchange;

        await GetLastHoursAsync(scene, client, 5);

        scene.AnswersEmpty = start => start == Hour;

        // Act: a call every minute for an hour.
        for (var minute = 1; minute <= 60; minute++)
        {
            exchange.Now = Hour.AddHours(1).AddMinutes(minute);
            await client.GetKLinesAsync(Symbol, Hourly, Hour.AddHours(-4), Hour.AddMinutes(50), true);
        }

        // Assert: the cache must not cost a request per call forever.
        scene.Requests.Count(x => x.Start == Hour && x.End < Hour.AddHours(1)).Should().BeLessThanOrEqualTo(12);
    }

    [TestMethod]
    [DataRow(2000, 0)]
    [DataRow(1500, 300)]
    public async Task GetKLinesAsync_LongIntervalWhileTheTradingIsHalted_ReturnsWhatThereIs(int hours, int cachedHours)
    {
        // Arrange: the exchange has produced nothing for the last three hours.
        var (scene, client) = Create(Hour.AddMinutes(30), hoursListed: 5000);
        var exchange = scene.Exchange;

        for (var i = 0; i < 3; i++)
            exchange.Downtime.Add(Hour.AddHours(-i));

        if (cachedHours > 0)
            await GetLastHoursAsync(scene, client, cachedHours);

        scene.Requests.Clear();

        // Act
        var (data, success) = await GetLastHoursAsync(scene, client, hours);
        var requestsOfTheFirst = scene.Requests.Count;

        var (again, _) = await GetLastHoursAsync(scene, client, hours);
        var requestsOfTheSecond = scene.Requests.Count - requestsOfTheFirst;

        // Assert: everything up to the halt, and no repeated downloads afterwards.
        success.Should().BeTrue();
        data.Should().NotBeNull();
        data[0].OpenTime.Should().Be(Hour.AddHours(-hours));
        data[^1].OpenTime.Should().Be(Hour.AddHours(-3));
        data.Should().HaveCount(hours - 2);

        again.Should().NotBeNull();
        again.Should().HaveCount(data.Count);
        requestsOfTheSecond.Should().BeLessThanOrEqualTo(1, "the long history is in the cache by now");
    }

    [TestMethod]
    public async Task GetKLinesAsync_TradingResumedAfterAHalt_KeepsTheHistoryBeforeIt()
    {
        // Arrange: the cache is filled in, then the trading stops for four hours and resumes.
        var (scene, client) = Create(Hour.AddMinutes(30), hoursListed: 2000);
        var exchange = scene.Exchange;

        await GetLastHoursAsync(scene, client, 50);

        for (var i = 1; i <= 4; i++)
            exchange.Downtime.Add(Hour.AddHours(i));

        exchange.Now = Hour.AddHours(6).AddMinutes(10);

        // Act: what a chart asks for, twice in a row, and then an interval of the past.
        var (first, _) = await GetLastHoursAsync(scene, client, 50);
        var (second, _) = await GetLastHoursAsync(scene, client, 50);

        var (past, pastSuccess) = await client.GetKLinesAsync(Symbol, Hourly, Hour.AddHours(-40), Hour.AddHours(-10), true);

        // Assert: the hours of the halt are there as "invalid" k-lines, with
        // the history on both sides of them...
        foreach (var data in new[] { first, second })
        {
            data.Should().NotBeNull();
            data.Should().BeEquivalentTo(exchange.Expected(data[0].OpenTime), x => x.WithStrictOrdering());
            data.Count.Should().BeGreaterThan(50);
            data.Count(x => x.IsInvalid()).Should().Be(4);
            data[^1].OpenTime.Should().Be(Hour.AddHours(6));
        }

        // ...and the resumption must not be mistaken for the beginning of the history.
        pastSuccess.Should().BeTrue();
        past.Should().NotBeNull();
        past.Should().HaveCount(30);
    }

    [TestMethod]
    public async Task GetKLinesAsync_SeveralCallersWhenAKLineCloses_CorrectItOnce()
    {
        // Arrange
        var (scene, client) = Create(Hour.AddMinutes(30), hoursListed: 2000);

        await GetLastHoursAsync(scene, client, 5);

        scene.Exchange.Now = Hour.AddHours(1).AddMinutes(10);
        scene.SlowExchange = true;
        scene.Requests.Clear();

        // Act: four callers at once, as four charts of the same asset would be.
        var results = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => GetLastHoursAsync(scene, client, 5)));

        // Assert
        results.Should().OnlyContain(x => x.Success && x.Data != null);
        scene.Requests.Count(x => x.Start == Hour).Should().BeLessThanOrEqualTo(2,
            "one of the callers corrects the k-line for all (when our clock says so and when the exchange proves it)");

        // The correction must survive the callers that were filling the cache
        // in at the same time (they have seen the k-line as it was before).
        scene.SlowExchange = false;

        var (later, _) = await GetLastHoursAsync(scene, client, 5);
        var closed = later.Single(x => x.OpenTime == Hour);

        closed.ClosePrice.Should().Be(FinalClose(closed));
    }

    [TestMethod]
    public async Task GetKLinesAsync_AnswerLackingItsBeginning_IsNotRecordedAsAHalt()
    {
        // Arrange: a chart that has not asked for 50 hours, and an exchange
        // whose answer to its next request holds only the newest three k-lines.
        var (scene, client) = Create(Hour.AddMinutes(30), hoursListed: 2000);
        var exchange = scene.Exchange;

        await GetLastHoursAsync(scene, client, 60);

        exchange.Now = Hour.AddHours(50).AddMinutes(10);

        var distorted = false;

        scene.Distort = answer =>
        {
            if (distorted || answer.Count <= 3) return answer;

            distorted = true;

            return answer.TakeLast(3).ToList();
        };

        // Act
        await GetLastHoursAsync(scene, client, 60);
        var (data, success) = await GetLastHoursAsync(scene, client, 60);

        // Assert: the hours the answer has skipped exist on the exchange, so
        // they must not end up in the cache as a period without data.
        distorted.Should().BeTrue();
        success.Should().BeTrue();
        data.Should().NotBeNull();
        data.Should().NotContain(x => x.IsInvalid());
        data.Should().BeEquivalentTo(exchange.Expected(data[0].OpenTime), x => x.WithStrictOrdering());
    }

    [TestMethod]
    public async Task GetKLinesAsync_NewestFirstExchange_GapLongerThanARequestIsNotRecordedAsAHalt()
    {
        // Arrange: an exchange that delivers the newest 100 k-lines of an
        // interval, and two parts of the history in the cache that are
        // further apart than that.
        var (scene, client) = Create(Hour.AddMinutes(30), hoursListed: 5000, maxKLinesPerTime: 100);
        scene.NewestFirst = true;

        await client.GetKLinesAsync(Symbol, Hourly, Hour.AddHours(-520), Hour.AddHours(-500), false);
        await GetLastHoursAsync(scene, client, 20);

        // Act
        var (data, success) = await GetLastHoursAsync(scene, client, 530);

        // Assert: what a full answer does not contain has merely not been delivered yet.
        success.Should().BeTrue();
        data.Should().NotBeNull();
        data.Should().NotContain(x => x.IsInvalid());
        data.Should().BeEquivalentTo(scene.Exchange.Expected(Hour.AddHours(-530)), x => x.WithStrictOrdering());
    }

    [TestMethod]
    public async Task GetKLinesAsync_NewestFirstExchange_LongIntervalIsRetrievedPieceByPiece()
    {
        var (scene, client) = Create(Hour.AddMinutes(30), hoursListed: 5000);
        scene.NewestFirst = true;

        var (data, success) = await GetLastHoursAsync(scene, client, 2000);

        success.Should().BeTrue();
        data.Should().BeEquivalentTo(scene.Exchange.Expected(Hour.AddHours(-2000)), x => x.WithStrictOrdering());
    }

    [TestMethod]
    public async Task GetKLinesAsync_ExchangeUnreachableForLong_DoesNotGiveTheCorrectionUp()
    {
        // Arrange
        var (scene, client) = Create(Hour.AddMinutes(30), hoursListed: 2000);
        var exchange = scene.Exchange;

        await GetLastHoursAsync(scene, client, 5);

        // Act: the exchange can't be reached for half an hour, during which
        // an interval that the cache covers is asked for every minute.
        exchange.Fail = true;

        for (var minute = 1; minute <= 30; minute++)
        {
            exchange.Now = Hour.AddHours(1).AddMinutes(minute);
            await client.GetKLinesAsync(Symbol, Hourly, Hour.AddHours(-4), Hour.AddMinutes(50), true);
        }

        exchange.Fail = false;
        exchange.Now = Hour.AddHours(1).AddMinutes(31);

        var (data, _) = await client.GetKLinesAsync(Symbol, Hourly, Hour.AddHours(-4), Hour.AddMinutes(50), true);

        // Assert: being unreachable says nothing about the k-line, unlike an empty answer.
        data[^1].ClosePrice.Should().Be(FinalClose(data[^1]));
    }

    [TestMethod]
    public async Task GetKLinesAsync_RefreshOfTheFormingKLineAnsweredWithNothing_ReturnsWhatIsCached()
    {
        // Arrange
        var (scene, client) = Create(Hour.AddMinutes(30), hoursListed: 2000);

        var (before, _) = await GetLastHoursAsync(scene, client, 5);

        // Act: the exchange answers the refresh of the forming k-line with no k-lines at all.
        scene.Exchange.Now = Hour.AddMinutes(31);
        scene.AnswersEmpty = start => start == Hour;

        var act = () => GetLastHoursAsync(scene, client, 5);

        // Assert
        var (data, success) = (await act.Should().NotThrowAsync()).Subject;

        success.Should().BeTrue();
        data.Should().HaveCount(before.Count);
    }

    [TestMethod]
    public async Task GetKLinesAsync_CorrectionAnsweredWithNothing_IsNotRepeatedWithEveryCall()
    {
        // Arrange
        var (scene, client) = Create(Hour.AddMinutes(30), hoursListed: 2000);
        var exchange = scene.Exchange;

        await GetLastHoursAsync(scene, client, 5);

        scene.AnswersEmpty = start => start == Hour;

        // Act: a chart that asks every second for a minute after the k-line has closed.
        for (var second = 1; second <= 60; second++)
        {
            exchange.Now = Hour.AddHours(1).AddSeconds(second);
            await GetLastHoursAsync(scene, client, 5);
        }

        // Assert: the attempts are spaced out further and further.
        scene.Requests.Count(x => x.Start == Hour && x.End < Hour.AddHours(1)).Should().BeLessThanOrEqualTo(4);
    }

    [TestMethod]
    public async Task GetKLinesAsync_CorrectionThatTakesLongToFail_IsStillNotRepeatedAtOnce()
    {
        // Arrange: an exchange whose requests take twenty seconds to fail.
        var (scene, client) = Create(Hour.AddMinutes(30), hoursListed: 2000);
        var exchange = scene.Exchange;

        await GetLastHoursAsync(scene, client, 5);

        exchange.Now = Hour.AddHours(1).AddMinutes(10);
        exchange.Fail = true;
        exchange.OnRequest = () => exchange.Now = exchange.Now.AddSeconds(20);
        scene.Requests.Clear();

        // Act: two calls for an interval that the cache covers.
        await client.GetKLinesAsync(Symbol, Hourly, Hour.AddHours(-4), Hour.AddMinutes(50), true);
        var requestsOfTheFirst = scene.Requests.Count;

        exchange.Now = exchange.Now.AddSeconds(1);
        await client.GetKLinesAsync(Symbol, Hourly, Hour.AddHours(-4), Hour.AddMinutes(50), true);

        // Assert: the pause before the next attempt counts from the moment the failed one was over.
        requestsOfTheFirst.Should().Be(1);
        scene.Requests.Should().HaveCount(1);
    }

    [TestMethod]
    public async Task GetKLinesAsync_AnswerLackingItsBeginningWhileTheExchangeFails_IsNotRecordedAsAHalt()
    {
        // Arrange: as above, but the question about the skipped hours fails.
        var (scene, client) = Create(Hour.AddMinutes(30), hoursListed: 2000);
        var exchange = scene.Exchange;

        await GetLastHoursAsync(scene, client, 60);

        exchange.Now = Hour.AddHours(50).AddMinutes(10);

        var distorted = false;

        scene.Distort = answer =>
        {
            if (distorted || answer.Count <= 3) return answer;

            distorted = true;
            exchange.Fail = true;

            return answer.TakeLast(3).ToList();
        };

        // Act
        await GetLastHoursAsync(scene, client, 60);

        exchange.Fail = false;

        await GetLastHoursAsync(scene, client, 60);
        var (data, success) = await GetLastHoursAsync(scene, client, 60);

        // Assert: no answer is not a "no".
        distorted.Should().BeTrue();
        success.Should().BeTrue();
        data.Should().NotBeNull();
        data.Should().NotContain(x => x.IsInvalid());
        data.Should().BeEquivalentTo(exchange.Expected(data[0].OpenTime), x => x.WithStrictOrdering());
    }

    /// <summary>
    /// Makes the simulated exchange produce no k-lines for the given number
    /// of hours, the last of which is the given one.
    /// </summary>
    private static void Halt(FakeKLineExchange exchange, DateTime lastHour, int hours)
    {
        for (var i = 0; i < hours; i++)
            exchange.Downtime.Add(lastHour.AddHours(-i));
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task GetKLinesAsync_HaltLongerThanARequestDelivers_IsNotTakenForTheBeginningOfTheHistory(bool newestFirst)
    {
        // Arrange: the trading was halted for 1100 hours and resumed 30 hours ago.
        var (scene, client) = Create(Hour.AddMinutes(30), hoursListed: 5000);
        var exchange = scene.Exchange;

        scene.NewestFirst = newestFirst;
        Halt(exchange, Hour.AddHours(-30), 1100);

        // Act: what a chart asks for, then an interval that ended before the halt.
        var (chart, chartSuccess) = await GetLastHoursAsync(scene, client, 300);
        var (again, _) = await GetLastHoursAsync(scene, client, 300);

        var (past, pastSuccess) = await client.GetKLinesAsync(Symbol, Hourly,
            Hour.AddHours(-1300), Hour.AddHours(-1200), ensureLatestData: true);

        // Assert: the chart gets its whole interval, most of which is the halt...
        chartSuccess.Should().BeTrue();
        chart.Should().NotBeNull();
        chart.Should().BeEquivalentTo(exchange.Expected(Hour.AddHours(-300)), x => x.WithStrictOrdering());
        chart.Count(x => !x.IsInvalid()).Should().Be(30);
        again.Should().HaveCount(chart.Count);

        // ...and what precedes the halt is still there to be looked at.
        pastSuccess.Should().BeTrue();
        past.Should().NotBeNull();
        past.Should().HaveCount(100);
        past.Should().NotContain(x => x.IsInvalid());
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task GetKLinesAsync_HaltLongerThanARequestDelivers_IsPassedWhenTheCacheIsExtendedForward(bool newestFirst)
    {
        // Arrange: the cache ends where a halt of 1100 hours begins; the
        // trading has been going on again for 200 hours.
        var (scene, client) = Create(Hour.AddMinutes(30), hoursListed: 5000);
        var exchange = scene.Exchange;

        scene.NewestFirst = newestFirst;

        await GetLastHoursAsync(scene, client, 100);

        exchange.Now = Hour.AddHours(1300).AddMinutes(30);
        Halt(exchange, Hour.AddHours(1100), 1100);

        // Act
        var (data, success) = await GetLastHoursAsync(scene, client, 1500);

        // Assert: the k-lines on both sides of the halt, and the halt itself between them.
        success.Should().BeTrue();
        data.Should().NotBeNull();
        data.Should().BeEquivalentTo(exchange.Expected(Hour.AddHours(-200)), x => x.WithStrictOrdering());
        data.Count(x => x.IsInvalid()).Should().Be(1100);
        data[^1].OpenTime.Should().Be(Hour.AddHours(1300));
    }

    [TestMethod]
    public async Task GetKLinesAsync_GenuineBeginningOfTheHistory_IsVerifiedOnce()
    {
        // Arrange: an asset listed 100 hours ago.
        var (scene, client) = Create(Hour.AddMinutes(30), hoursListed: 100);

        await GetLastHoursAsync(scene, client, 252);

        scene.Requests.Clear();

        // Act: more calls that reach beyond the listing.
        await GetLastHoursAsync(scene, client, 252);
        await GetLastHoursAsync(scene, client, 500);

        // Assert: the question whether there is anything older is not asked again.
        scene.Requests.Should().OnlyContain(x => x.Start == Hour, "only the forming k-line is refreshed");
    }

    [TestMethod]
    public async Task GetKLinesAsync_BeginningOfTheHistoryThatCanNotBeVerified_ServesTheCallAndAsksAgainLater()
    {
        // Arrange: an asset listed 100 hours ago, and an exchange that fails
        // to answer the question whether there is anything older.
        var (scene, client) = Create(Hour.AddMinutes(30), hoursListed: 100);
        var exchange = scene.Exchange;

        var questions = 0;

        scene.FailsToAnswer = start => start == exchange.MinTime && ++questions == 1;

        // Act
        var (first, firstSuccess) = await GetLastHoursAsync(scene, client, 252);
        var (second, _) = await GetLastHoursAsync(scene, client, 252);
        var (third, _) = await GetLastHoursAsync(scene, client, 252);

        // Assert: the first call is served with what is known...
        firstSuccess.Should().BeTrue();
        first.Should().HaveCount(101);

        // ...the question is asked again by the second one, and never after that.
        second.Should().HaveCount(101);
        third.Should().HaveCount(101);
        questions.Should().Be(2);
    }

    [TestMethod]
    public async Task GetKLinesAsync_IntervalTooLongToRetrieveButCached_IsReturned()
    {
        // Arrange: an exchange that delivers 100 k-lines at once, so that a
        // single call retrieves 1980 of them at most; and a cache that has
        // been filled in with more than that by several calls.
        var (scene, client) = Create(Hour.AddMinutes(30), hoursListed: 5000, maxKLinesPerTime: 100);

        await GetLastHoursAsync(scene, client, 1900);
        await client.GetKLinesAsync(Symbol, Hourly, Hour.AddHours(-2600), Hour.AddHours(-1000), false);

        scene.Requests.Clear();

        // Act
        var (data, success) = await GetLastHoursAsync(scene, client, 2500, ensureLatestData: false);

        // Assert: what is in the cache costs the exchange nothing, however long it is.
        success.Should().BeTrue();
        data.Should().HaveCount(2501);
        scene.Requests.Should().BeEmpty();
    }
}
