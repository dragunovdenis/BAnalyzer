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
using BAnalyzerCore.Prediction;
using BAnalyzerCore.Prediction.Search;
using FluentAssertions;

namespace BAnalyzerCoreTest;

/// <summary>
/// Tests of bringing the history up to date before a training or a search.
/// </summary>
[TestClass]
public class TrainingHistoryTest
{
    private const string Coin = "SOLUSDT";
    private const string Auxiliary = "BTCUSDT";

    private static readonly TimeGranularity Hourly = FakeKLineExchange.Hourly;
    private static readonly DateTime Listing = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private string _folder;
    private HistoryStore _store;
    private Dictionary<string, FakeKLineExchange> _coins;
    private StubToolClient _client;

    [TestInitialize]
    public void Setup()
    {
        _folder = Path.Combine(Path.GetTempPath(), "TrainingHistoryTest-" + Guid.NewGuid().ToString("N"));
        _store = new HistoryStore(_folder);
        _coins = new Dictionary<string, FakeKLineExchange>
        {
            [Coin] = new(Listing, Listing.AddHours(100.5)),
            [Auxiliary] = new(Listing, Listing.AddHours(100.5)),
        };
        _client = new StubToolClient([])
        {
            CacheHistoryHandler = (symbol, granularity, from, cache, progress, token) =>
                ExchangeClient<ClientBinance>.CacheHistoryAsync(_coins[symbol], symbol, granularity, from,
                    _coins[symbol].Now, cache, progress, token),
        };
    }

    [TestCleanup]
    public void Cleanup()
    {
        if (Directory.Exists(_folder))
            Directory.Delete(_folder, recursive: true);
    }

    /// <summary>
    /// Lets the given number of hours pass on the exchange.
    /// </summary>
    private void Pass(int hours)
    {
        foreach (var coin in _coins.Values)
            coin.Now = coin.Now.AddHours(hours);
    }

    private Task<TrainingHistory> LoadAsync(string auxiliary = Auxiliary, bool isConnected = true,
        IProgress<string> progress = null, CancellationToken token = default) =>
        TrainingHistory.LoadAsync(_store, isConnected ? _client : null, "Binance", Coin, auxiliary, Hourly, Listing,
            _coins[Coin].Now, progress, token);

    /// <summary>
    /// Checks that the given candles are the given number of closed ones since the listing.
    /// </summary>
    private void CheckClosed(IReadOnlyList<KLine> candles, int count)
    {
        candles.Should().HaveCount(count);
        candles[0].OpenTime.Should().Be(Listing);
        candles.Should().OnlyContain(x => x.ClosePrice == x.OpenPrice + 1, "no candle may be still forming");
    }

    [TestMethod]
    public async Task MissingHistoryIsDownloaded()
    {
        var progress = new List<string>();
        var first = await LoadAsync(progress: new SynchronousProgress(progress.Add));
        CheckClosed(first.Candles, 100);
        CheckClosed(first.AuxiliaryCandles, 100);
        first.Warning.Should().BeNull();
        progress.Should().Contain(x => x.StartsWith($"downloading {Coin}: 101 candles"));
        progress.Should().Contain(x => x.StartsWith($"downloading {Auxiliary}: 101 candles"));

        // The candle that was still forming is replaced, and the new ones are added.
        Pass(30);
        var second = await LoadAsync(auxiliary: null);
        CheckClosed(second.Candles, 130);
        second.AuxiliaryCandles.Should().BeNull();
        second.Warning.Should().BeNull();
    }

    [TestMethod]
    [DataRow(false, "Binance is not available")]
    [DataRow(true, "some requests to Binance have failed")]
    public async Task StoredCandlesAreUsedIfTheExchangeDoesNotAnswer(bool isConnected, string reason)
    {
        await LoadAsync();
        Pass(30);
        _coins[Coin].Fail = true;

        // The last stored candle was still forming, so it must not be used although it should have closed by now.
        var history = await LoadAsync(isConnected: isConnected);
        CheckClosed(history.Candles, 100);
        CheckClosed(history.AuxiliaryCandles, isConnected ? 130 : 100);
        history.Warning.Should().Contain($"{Coin} could not be brought up to date: {reason}.").And
            .Contain("100 stored candles from 2026-01-01 00:00 to 2026-01-05 03:59");
        history.Warning.Contains(Auxiliary).Should().Be(!isConnected);
    }

    [TestMethod]
    public async Task ReasonOfAFailureIsPassedOn()
    {
        await LoadAsync();
        var broken = new StubToolClient([])
        {
            CacheHistoryHandler = (_, _, _, _, _, _) => throw new TaskCanceledException("No answer in time.")
        };

        // A request that has timed out is not a cancellation.
        var (candles, problem) = await _store.UpdateAndGetClosedKLinesAsync(broken, "Binance", Coin, Hourly,
            Listing.AddHours(10), Listing.AddHours(20), _coins[Coin].Now, null, CancellationToken.None);
        problem.Should().Be("No answer in time.");
        candles.Select(x => x.OpenTime).Should().Equal(Enumerable.Range(10, 10).Select(x => Listing.AddHours(x)));
    }

    [TestMethod]
    public async Task ProblemIsReportedIfThereIsNothingToTrainOn()
    {
        var load = () => LoadAsync(isConnected: false);
        (await load.Should().ThrowAsync<InvalidOperationException>())
            .WithMessage($"There are no stored candles of {Coin} in the selected*downloaded: Binance is not available.");

        _coins[Auxiliary] = new FakeKLineExchange(Listing.AddYears(1), Listing);
        load = () => LoadAsync();
        (await load.Should().ThrowAsync<InvalidOperationException>())
            .WithMessage($"Binance has no candles of {Auxiliary}*");
    }

    [TestMethod]
    [Timeout(20000)]
    public async Task CancellationKeepsWhatHasBeenDownloaded()
    {
        _coins[Auxiliary].FirstHangingRequest = 1;
        using var cancellation = new CancellationTokenSource();
        _coins[Auxiliary].OnRequest = cancellation.Cancel;

        var load = () => LoadAsync(token: cancellation.Token);
        await load.Should().ThrowAsync<OperationCanceledException>();
        new HistoryStore(_folder).Describe("Binance", Coin, Hourly).CandleCount.Should().Be(101);
    }

    /// <summary>
    /// Returns a search that is created now.
    /// </summary>
    private SearchState CreateSearch() => new(
        new SearchTarget("Binance", Coin, Auxiliary, Hourly.Encode(), Listing, _coins[Coin].Now),
        new Candidate(4, FeatureSet.Core | FeatureSet.Auxiliary, new TrainingOptions { HiddenLayers = [4] }),
        new SearchSpace(), SearchOptions.Quick);

    [TestMethod]
    public async Task NewSearchUsesTheUpdatedHistory()
    {
        await LoadAsync();
        Pass(400);
        var state = CreateSearch();

        (await SearchRunner.UpdateHistoryAsync(state, _store, _client, null, CancellationToken.None)).Should().BeNull();
        var (candles, auxiliary) = state.Target.GetCandles(_store);
        CheckClosed(candles, 500);
        CheckClosed(auxiliary, 500);
        state.Target.ToUtc.Kind.Should().Be(DateTimeKind.Utc);

        // A search that has been started keeps its period, and nothing is downloaded for it.
        var period = state.Target;
        state.DataSignature = "started";
        Pass(10);
        (await SearchRunner.UpdateHistoryAsync(state, _store, null, null, CancellationToken.None)).Should().BeNull();
        state.Target.Should().Be(period);
        _store.Describe("Binance", Coin, Hourly).CandleCount.Should().Be(501);
    }

    [TestMethod]
    [Timeout(20000)]
    public async Task SearchThatIsStoppedDuringTheDownloadCanBeContinued()
    {
        _coins[Auxiliary].FirstHangingRequest = 1;
        using var cancellation = new CancellationTokenSource();
        _coins[Auxiliary].OnRequest = cancellation.Cancel;
        var state = CreateSearch();
        var period = state.Target;
        var update = () => SearchRunner.UpdateHistoryAsync(state, _store, _client, null, cancellation.Token);
        await update.Should().ThrowAsync<OperationCanceledException>();
        var searches = new SearchStore(Path.Combine(_folder, "Searches"));
        searches.Save(state);

        // It is continued later, when there are more candles.
        _coins[Auxiliary] = new FakeKLineExchange(Listing, _coins[Coin].Now);
        Pass(50);
        var stored = searches.List().Single();
        stored.Target.Should().Be(period);
        (await SearchRunner.UpdateHistoryAsync(stored, _store, _client, null, CancellationToken.None)).Should().BeNull();
        var (candles, auxiliary) = stored.Target.GetCandles(_store);
        CheckClosed(candles, 100);
        CheckClosed(auxiliary, 100);
    }

    [TestMethod]
    public async Task SearchWithoutAnUpdateLeavesOutTheLastStoredCandle()
    {
        await LoadAsync();
        Pass(400);
        _coins[Auxiliary].Fail = true;
        var state = CreateSearch();

        var warning = await SearchRunner.UpdateHistoryAsync(state, _store, _client, null, CancellationToken.None);
        warning.Should().Contain(Auxiliary).And.NotContain(Coin);
        var (candles, auxiliary) = state.Target.GetCandles(_store);
        CheckClosed(candles, 100);
        CheckClosed(auxiliary, 100);
    }

    /// <summary>
    /// Passes on the reports at once.
    /// </summary>
    private sealed class SynchronousProgress(Action<string> report) : IProgress<string>
    {
        /// <inheritdoc/>
        public void Report(string value) => report(value);
    }
}
