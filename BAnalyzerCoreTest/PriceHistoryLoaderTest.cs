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

using BAnalyzerCore.Cache;
using BAnalyzerCore.Clients;
using BAnalyzerCore.DataStructures;
using BAnalyzerCore.TradeSim;
using FluentAssertions;
using static BAnalyzerCore.Cache.ProgressReportDelegates;

namespace BAnalyzerCoreTest;

/// <summary>
/// Tests of <see cref="PriceHistoryLoader"/>.
/// </summary>
[TestClass]
public class PriceHistoryLoaderTest
{
    /// <summary>
    /// Duration of a daily candle in seconds.
    /// </summary>
    private const int Day = 86400;

    /// <summary>
    /// Duration of a one-minute candle in seconds.
    /// </summary>
    private const int Minute = 60;

    /// <summary>
    /// The first day of the measurement.
    /// </summary>
    private static readonly DateTime Day0 = new(2026, 3, 10, 0, 0, 0, DateTimeKind.Utc);

    /// <summary>
    /// The moment the measurement starts at.
    /// </summary>
    private static readonly DateTime Start = Day0.AddHours(10).AddMinutes(30).AddSeconds(45);

    /// <summary>
    /// The minute the measurement starts in.
    /// </summary>
    private static readonly DateTime StartMinute = Day0.AddHours(10).AddMinutes(30);

    /// <summary>
    /// The current time.
    /// </summary>
    private static readonly DateTime Now = Day0.AddDays(2).AddHours(12);

    /// <summary>
    /// A request for candles.
    /// </summary>
    private sealed record Request(string Symbol, int Seconds, DateTime Begin, DateTime End);

    /// <summary>
    /// An exchange that answers the requests for candles with the given function and fails everything else.
    /// </summary>
    private sealed class FakeExchange(Func<Request, (IList<KLine> Data, bool Success)> answer) : IClientCached
    {
        /// <summary>
        /// The requests for candles received so far.
        /// </summary>
        public List<Request> Requests { get; } = new();

        /// <summary>
        /// "True" while the exchange can't be reached.
        /// </summary>
        public bool IsDown { get; set; }

        /// <inheritdoc/>
        public IReadOnlyList<TimeGranularity> Granularities { get; init; } =
            [new("1m", Minute), new("1h", 3600), new("1d", Day)];

        /// <inheritdoc/>
        public Task<(IList<KLine> Data, bool Success)> GetKLinesAsync(string symbol, TimeGranularity granularity,
            DateTime timeBegin, DateTime timeEnd, bool ensureLatestData)
        {
            var request = new Request(symbol, granularity.Seconds, timeBegin, timeEnd);

            lock (Requests)
                Requests.Add(request);

            return Task.FromResult(IsDown ? (new List<KLine>(), false) : answer(request));
        }

        public Task<IList<string>> GetSymbolsAsync() => throw new NotSupportedException();
        public IList<string> GetSymbols() => throw new NotSupportedException();
        public Task<IOrderBook> GetOrderBookAsync(string symbol, int max) => throw new NotSupportedException();
        public IPriceData GetCachedPrice(string symbol, int staleness) => throw new NotSupportedException();
        public Task<IPriceData> GetPriceAsync(string symbol, int staleness) => throw new NotSupportedException();
        public Task<IMarketStats> GetMarketStatsAsync(string symbol) => throw new NotSupportedException();
        public Task SaveCacheAsync(string path, GeneralProgressReportingDelegate p) => throw new NotSupportedException();
        public Task LoadCacheAsync(string path, GeneralProgressReportingDelegate p) => throw new NotSupportedException();
        public Task ReadOutData(string symbol, Cache storage, CachingProgressReport c) =>
            throw new NotSupportedException();
        public Task<bool> CacheHistoryAsync(string symbol, TimeGranularity granularity, DateTime from, Cache storage,
            CachingProgressReport c, CancellationToken ct) => throw new NotSupportedException();
        public void Dispose() { }
    }

    /// <summary>
    /// Returns a candle of the given duration that opens at the given time and closes at the given price.
    /// </summary>
    private static KLine Stick(DateTime open, int seconds, double close) => new()
    {
        OpenTime = open, CloseTime = open.AddSeconds(seconds), OpenPrice = close, HighPrice = close,
        LowPrice = close, ClosePrice = close, Volume = 1, QuoteVolume = close, TradeCount = 1,
    };

    /// <summary>
    /// Returns an exchange that has the given symbol only: its daily candles close at the given prices,
    /// starting from the given day, and each of its one-minute candles (from that day on) at the given price.
    /// </summary>
    private static FakeExchange Exchange(string symbol, double[] closes, double? minutePrice, int firstDay = 0) =>
        new(request =>
        {
            if (request.Symbol != symbol)
                return (null, false);

            if (request.Seconds == Day)
                return (closes.Select((x, i) => Stick(Day0.AddDays(firstDay + i), Day, x)).ToList(), true);

            return (minutePrice != null && request.Begin >= Day0.AddDays(firstDay)
                ? [Stick(request.Begin, Minute, minutePrice.Value)] : [], true);
        });

    /// <summary>
    /// Returns the needs of an account that starts at <see cref="Start"/>: the daily prices of the given coins
    /// and their prices at the start.
    /// </summary>
    private static PriceNeeds Needs(params string[] coins) =>
        new(Start, coins, coins.Select(x => PricePoint.At(x, Start)).ToArray());

    [TestMethod]
    public async Task LoadsTheDailyPricesAndThePricesOfTheMinutes()
    {
        var exchange = Exchange("BTCUSDT", [110, 121, 119], 100.5);
        var later = Day0.AddDays(1).AddHours(7).AddSeconds(5);
        var needs = new PriceNeeds(Start, ["BTC"], [PricePoint.At("BTC", later), PricePoint.At("BTC", Start)]);

        var history = await PriceHistoryLoader.LoadAsync([exchange], needs, Now);

        history.StartUtc.Should().Be(Start);
        history.Coins.Should().Equal("BTC");
        history.GetClose("BTC", Day0).Should().Be(110m);
        history.GetClose("BTC", Day0.AddDays(1)).Should().Be(121m);
        history.GetClose("BTC", Day0.AddDays(2)).Should().Be(119m);
        history.GetPriceAt("BTC", Start).Should().Be(100.5m);
        history.GetPriceAt("BTC", later).Should().Be(100.5m);
        history.Prices.Should().HaveCount(2);

        // The days are asked from the beginning of the first one, the minutes are those of the moments.
        exchange.Requests.Should().Equal(
            new Request("BTCUSDT", Day, Day0, Now),
            new Request("BTCUSDT", Minute, StartMinute, StartMinute.AddMinutes(1)),
            new Request("BTCUSDT", Minute, Day0.AddDays(1).AddHours(7), Day0.AddDays(1).AddHours(7).AddMinutes(1)));
    }

    [TestMethod]
    public async Task EachCoinComesFromTheFirstExchangeThatHasIt()
    {
        var first = Exchange("BTCUSDT", [110, 121], 100);
        var second = Exchange("ETHUSDT", [9, 18], 10);

        var history = await PriceHistoryLoader.LoadAsync([first, null, second], Needs("ETH", "BTC", "XRP", "BTC", ""),
            Now);

        history.Coins.Should().BeEquivalentTo("BTC", "ETH");
        history.GetClose("ETH", Day0.AddDays(1)).Should().Be(18m);
        history.GetPriceAt("BTC", Start).Should().Be(100m);
        history.GetPriceAt("ETH", Start).Should().Be(10m);

        // The second exchange is not asked for what the first one has, and the prices
        // of the minutes are asked from the exchange the daily prices came from.
        second.Requests.Select(x => x.Symbol).Distinct().Should().BeEquivalentTo("ETHUSDT", "XRPUSDT");
        first.Requests.Where(x => x.Seconds == Minute).Select(x => x.Symbol).Should().Equal("BTCUSDT");
    }

    [TestMethod]
    public async Task ExchangeThatListedTheCoinAfterTheStartGivesWayToOneThatCoversIt()
    {
        var late = Exchange("BTCUSDT", [500], 500, firstDay: 2);
        var complete = Exchange("BTCUSDT", [110, 121, 119], 100);

        var history = await PriceHistoryLoader.LoadAsync([late, complete], Needs("BTC"), Now);

        history.GetCloses("BTC").Select(x => x.Close).Should().Equal(110m, 121m, 119m);
        history.GetPriceAt("BTC", Start).Should().Be(100m);
        // The exchange that does not have the day of the start is not asked for its minute.
        late.Requests.Should().OnlyContain(x => x.Seconds == Day);
    }

    [TestMethod]
    public async Task WithoutAnExchangeThatCoversTheStartTheLongestHistoryIsTaken()
    {
        var shortest = Exchange("BTCUSDT", [500], 500, firstDay: 2);
        var longest = Exchange("BTCUSDT", [300, 400], 300, firstDay: 1);
        var other = Exchange("BTCUSDT", [777], 777, firstDay: 2);

        var history = await PriceHistoryLoader.LoadAsync([shortest, longest, other], Needs("BTC"), Now);

        history.GetCloses("BTC").Should().Equal(
            new DailyPrice(Day0.AddDays(1), 300m), new DailyPrice(Day0.AddDays(2), 400m));
        // The coin had no price at the start, so nobody is asked for it.
        history.Prices.Should().BeEmpty();
        new[] { shortest, longest, other }.SelectMany(x => x.Requests).Should().OnlyContain(x => x.Seconds == Day);
    }

    [TestMethod]
    public async Task ExchangeThatFailsIsPassedOver()
    {
        var throwing = new FakeExchange(_ => throw new InvalidOperationException("Too large time interval requested"));
        var failing = new FakeExchange(_ => ([Stick(Day0, Day, 1)], false));
        var withoutDays = new FakeExchange(_ => ([], true)) { Granularities = [new("1h", 3600)] };
        var working = Exchange("BTCUSDT", [110], 100);

        var history = await PriceHistoryLoader.LoadAsync([throwing, failing, withoutDays, working], Needs("BTC"), Now);

        history.GetClose("BTC", Day0).Should().Be(110m);
        history.GetPriceAt("BTC", Start).Should().Be(100m);
        withoutDays.Requests.Should().BeEmpty();
    }

    [TestMethod]
    public async Task PricesLoadedBeforeAreKeptWhenTheExchangeDoesNotAnswer()
    {
        var exchange = Exchange("BTCUSDT", [110, 121, 119], 100);
        var needs = Needs("BTC");
        var loaded = await PriceHistoryLoader.LoadAsync([exchange], needs, Now);
        exchange.Requests.Clear();
        exchange.IsDown = true;

        var kept = await PriceHistoryLoader.LoadAsync([exchange], needs, Now.AddMinutes(1), loaded);
        var lost = await PriceHistoryLoader.LoadAsync([exchange], needs, Now.AddMinutes(1));
        // The prices of another measurement are of no use.
        var foreign = await PriceHistoryLoader.LoadAsync([exchange], needs with { StartUtc = Start.AddDays(-1) },
            Now.AddMinutes(1), loaded);

        kept.GetCloses("BTC").Select(x => x.Close).Should().Equal(110m, 121m, 119m);
        kept.GetPriceAt("BTC", Start).Should().Be(100m);
        lost.Coins.Should().BeEmpty();
        lost.Prices.Should().BeEmpty();
        foreign.Coins.Should().BeEmpty();
        foreign.Prices.Should().BeEmpty();
        // A price of a minute that is known is not asked for again.
        exchange.Requests.Should().OnlyContain(x => x.Seconds == Day);
    }

    [TestMethod]
    public async Task NewPricesReplaceTheOnesLoadedBeforeAndKnownMinutesAreNotRequestedAgain()
    {
        var before = Exchange("BTCUSDT", [110, 121, 119], 100);
        var after = Exchange("BTCUSDT", [110, 121, 125, 130], 999);
        var later = Day0.AddDays(2).AddHours(13);
        var loaded = await PriceHistoryLoader.LoadAsync([before], Needs("BTC"), Now);
        var needs = new PriceNeeds(Start, ["BTC"], [PricePoint.At("BTC", Start), PricePoint.At("BTC", later)]);

        var history = await PriceHistoryLoader.LoadAsync([after], needs, Now.AddDays(1), loaded);

        history.GetCloses("BTC").Select(x => x.Close).Should().Equal(110m, 121m, 125m, 130m);
        history.GetPriceAt("BTC", Start).Should().Be(100m);
        history.GetPriceAt("BTC", later).Should().Be(999m);
        after.Requests.Where(x => x.Seconds == Minute).Should().Equal(
            new Request("BTCUSDT", Minute, later, later.AddMinutes(1)));
    }

    [TestMethod]
    public async Task UnusableCandlesAreDropped()
    {
        var exchange = new FakeExchange(request => request.Seconds != Day ? (null, true) : (new List<KLine>
        {
            Stick(Day0.AddDays(2), Day, 121),
            null,
            KLine.Invalid(Day0.AddDays(1), Day0.AddDays(2)),
            Stick(Day0, Day, 110),
            // A candle that opened before the measurement does not belong to it.
            Stick(Day0.AddDays(-1), Day, 90),
            Stick(Day0.AddDays(3), Day, double.NaN),
        }, true));

        var history = await PriceHistoryLoader.LoadAsync([exchange], Needs("BTC"), Now);

        history.GetClose("BTC", Day0.AddDays(-1)).Should().BeNull();
        history.GetClose("BTC", Day0).Should().Be(110m);
        history.GetClose("BTC", Day0.AddDays(1)).Should().Be(110m);
        history.GetClose("BTC", Day0.AddDays(3)).Should().Be(121m);
        history.Prices.Should().BeEmpty();
    }

    [TestMethod]
    public async Task PriceOfAMinuteIsTakenFromTheCandleOfThatMinuteOnly()
    {
        var exchange = new FakeExchange(request => request.Seconds == Day
            ? ([Stick(Day0, Day, 110)], true)
            : ([Stick(StartMinute.AddMinutes(-1), Minute, 98), Stick(StartMinute.AddMinutes(1), Minute, 102)], true));

        var history = await PriceHistoryLoader.LoadAsync([exchange], Needs("BTC"), Now);

        history.GetClose("BTC", Day0).Should().Be(110m);
        history.Prices.Should().BeEmpty();
    }

    [TestMethod]
    public async Task PriceOfAMinuteCanComeFromAnotherExchange()
    {
        var withoutMinutes = Exchange("BTCUSDT", [110], null);
        var other = Exchange("BTCUSDT", [111], 100);

        var history = await PriceHistoryLoader.LoadAsync([withoutMinutes, other], Needs("BTC"), Now);

        history.GetClose("BTC", Day0).Should().Be(110m);
        history.GetPriceAt("BTC", Start).Should().Be(100m);
        other.Requests.Should().OnlyContain(x => x.Seconds == Minute);
    }

    [TestMethod]
    public async Task CoinThatNoExchangeHasIsAbsent()
    {
        var exchange = Exchange("BTCUSDT", [], 100);

        var history = await PriceHistoryLoader.LoadAsync([exchange], Needs("BTC", "ETH"), Now);

        history.Coins.Should().BeEmpty();
        history.Prices.Should().BeEmpty();
        // Without the daily prices the prices of the minutes are of no use.
        exchange.Requests.Should().OnlyContain(x => x.Seconds == Day);
    }

    [TestMethod]
    public async Task ClockSetBackBeforeTheStartDoesNotInvertTheInterval()
    {
        var exchange = Exchange("BTCUSDT", [110], 100);

        await PriceHistoryLoader.LoadAsync([exchange], Needs("BTC"), Start.AddDays(-5));

        exchange.Requests.Single(x => x.Seconds == Day).Should().Be(new Request("BTCUSDT", Day, Day0, Start));
    }

    [TestMethod]
    public async Task NothingIsRequestedWhenNothingIsNeeded()
    {
        var exchange = Exchange("BTCUSDT", [110], 100);

        var withoutCoins = await PriceHistoryLoader.LoadAsync([exchange], Needs(), Now);
        var withoutStart = await PriceHistoryLoader.LoadAsync([exchange], new PriceNeeds(null, ["BTC"], []), Now);

        withoutCoins.Coins.Should().BeEmpty();
        withoutCoins.StartUtc.Should().Be(Start);
        withoutStart.Should().BeSameAs(PriceHistory.Empty);
        exchange.Requests.Should().BeEmpty();
    }
}
