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

using BAnalyzerCore.DataStructures;
using BAnalyzerCore.Ollama;
using FluentAssertions;

namespace BAnalyzerCoreTest;

/// <summary>
/// Tests of <see cref="IndicatorTool"/>.
/// </summary>
[TestClass]
public class IndicatorToolTest
{
    /// <summary>
    /// Open time of the last candle the tests work with (unless they say otherwise).
    /// </summary>
    private static readonly DateTime LastOpen = new(2025, 6, 1, 0, 0, 0, DateTimeKind.Utc);

    /// <summary>
    /// The moment the tool is told it is: a minute after the last candle has closed.
    /// </summary>
    private static readonly DateTime Now = LastOpen.AddHours(1).AddMinutes(1);

    /// <summary>
    /// Returns the given number of consecutive hourly "k-lines" with the given
    /// closing prices, the last of which opens at <see cref="LastOpen"/>.
    /// </summary>
    private static List<KLine> CreateCandles(int count, Func<int, double> close)
    {
        var start = LastOpen.AddHours(1 - count);

        return Enumerable.Range(0, count).Select(i => new KLine
        {
            OpenTime = start.AddHours(i),
            CloseTime = start.AddHours(i + 1),
            OpenPrice = close(i),
            HighPrice = close(i) + 1,
            LowPrice = close(i) - 1,
            ClosePrice = close(i),
            Volume = 1000
        }).ToList();
    }

    /// <summary>
    /// Builds a request for the indicators of the hourly candles.
    /// </summary>
    private static ToolCall Call(string arguments = """{"symbol":"BTCUSDT","granularity":"1h"}""") =>
        StubToolClient.Call(arguments, IndicatorTool.ToolName);

    /// <summary>
    /// Runs the tool over the given candles at the given moment.
    /// </summary>
    private static Task<ToolCallResult> ExecuteAsync(IList<KLine> candles, ToolCall call = null,
        DateTime? now = null, ToolBudget budget = default) =>
        new IndicatorTool(new StubToolClient(candles), () => now ?? Now)
            .ExecuteAsync(call ?? Call(), budget, CancellationToken.None);

    /// <summary>
    /// Returns the line of the given result that reports the indicator with the given name.
    /// </summary>
    private static string Line(ToolCallResult result, string name) =>
        result.Content.Split(Environment.NewLine).Single(x => x.StartsWith(name + ":", StringComparison.Ordinal));

    [TestMethod]
    public void GetDefinition_RestrictsGranularityToTheSupportedValues()
    {
        var definition = new IndicatorTool(new StubToolClient([])).GetDefinition();

        definition.Name.Should().Be(IndicatorTool.ToolName);
        definition.Parameters.Single(x => x.Name == "granularity").AllowedValues.Should().Equal("1h", "1d");
    }

    [TestMethod]
    public void GetDefinition_WithoutGranularities_ReturnsNull()
    {
        new IndicatorTool(new StubToolClient([], granularities: [])).GetDefinition().Should().BeNull();
    }

    [TestMethod]
    public async Task ExecuteAsync_SteadilyRisingPrice_ReportsEveryIndicatorWithItsReading()
    {
        // Arrange: the price grows by one with every candle.
        var candles = CreateCandles(100, i => 1000 + i);

        // Act
        var result = await ExecuteAsync(candles);

        // Assert
        result.Success.Should().BeTrue();
        result.Summary.Should().Be("BTCUSDT: indicators of 1h candles");

        var lines = result.Content.Split(Environment.NewLine);

        lines[0].Should().Contain("100 closed candles").And.Contain("2025-06-01 00:00 UTC");
        lines[1].Should().Be("Last close: 1099.");

        // The averages lag behind a rising price: 20 candles by 9.5, 50 candles by 24.5.
        Line(result, "SMA(20)").Should().StartWith("SMA(20): 1089.5; the close is 0.87% above it")
            .And.EndWith("-> bullish");
        Line(result, "SMA(20) vs SMA(50)").Should()
            .StartWith("SMA(20) vs SMA(50): 1089.5 vs 1074.5; the short average is above the long one")
            .And.EndWith("-> bullish");
        Line(result, "MACD(12,26,9)").Should().Contain("signal line");

        // The price is at the upper edge of its band but has not left it.
        Line(result, "Bollinger Bands(20,2)").Should().Contain("inside the band").And.EndWith("-> neutral");

        // Nothing but gains. That is an excess, not a reason to call the trend "bearish".
        Line(result, "RSI(14)").Should().Be("RSI(14): 100.0; above 70 -> overbought");
    }

    [TestMethod]
    public async Task ExecuteAsync_KeepsTheTrendAndTheExcessReadingsApart()
    {
        var result = await ExecuteAsync(CreateCandles(100, i => 1000 + i));

        // A strong trend is "bullish" and "overbought" at once. Added up into
        // a single score, that would look like a contradiction. (The third
        // trend rule is neutral here: the price rises at a constant pace, so
        // the MACD line is constant and thus equal to its own average.)
        Line(result, "MACD(12,26,9)").Should().EndWith("the line is equal to the signal line -> neutral");

        result.Content.Split(Environment.NewLine)[^1].Should()
            .StartWith("Trend rules: 2 bullish, 0 bearish, 1 neutral. " +
                       "Overbought/oversold rules: 1 overbought, 0 oversold, 1 neutral.")
            .And.Contain("must not be added up").And.Contain("not forecasts");
    }

    [TestMethod]
    public async Task ExecuteAsync_SteadilyFallingPrice_GivesTheOppositeReadings()
    {
        var result = await ExecuteAsync(CreateCandles(100, i => 2000 - i));

        Line(result, "SMA(20)").Should().Contain("below it").And.EndWith("-> bearish");
        Line(result, "SMA(20) vs SMA(50)").Should().EndWith("-> bearish");
        Line(result, "RSI(14)").Should().Be("RSI(14): 0.0; below 30 -> oversold");
    }

    [TestMethod]
    public async Task ExecuteAsync_PriceLeavingTheBand_IsReportedAsAnExcess()
    {
        // A flat price that jumps at the very end, up or down.
        var up = await ExecuteAsync(CreateCandles(100, i => i == 99 ? 1100 : 1000));
        var down = await ExecuteAsync(CreateCandles(100, i => i == 99 ? 900 : 1000));

        Line(up, "Bollinger Bands(20,2)").Should().EndWith("the close is above the upper band -> overbought");
        Line(down, "Bollinger Bands(20,2)").Should().EndWith("the close is below the lower band -> oversold");
    }

    [TestMethod]
    public async Task ExecuteAsync_TellsForHowLongEachRelationHasHeld()
    {
        // Arrange: a flat price that has stepped up three candles ago.
        var candles = CreateCandles(100, i => i < 97 ? 1000 : 1100);

        // Act
        var result = await ExecuteAsync(candles);

        // Assert: before the step everything was equal, so every relation began with it.
        Line(result, "SMA(20)").Should().Contain("above it, on that side for the last 3 candles");
        Line(result, "SMA(20) vs SMA(50)").Should()
            .Contain("the short average is above the long one for the last 3 candles").And.EndWith("-> bullish");
        Line(result, "MACD(12,26,9)").Should()
            .Contain("the line is above the signal line for the last 3 candles").And.EndWith("-> bullish");
    }

    [TestMethod]
    public async Task ExecuteAsync_LeavesTheCandleStillFormingOutOfTheCalculation()
    {
        // Arrange: the last candle is half-way through, at a price that would
        // distort every indicator.
        var candles = CreateCandles(61, i => i == 60 ? 5000 : 1000 + i);

        // Act
        var result = await ExecuteAsync(candles, now: LastOpen.AddMinutes(30));

        // Assert: its reading would change with every trade.
        var lines = result.Content.Split(Environment.NewLine);

        lines[0].Should().Contain("60 closed candles").And.Contain("2025-05-31 23:00 UTC");
        lines[1].Should().Be("Last close: 1059. Price of the candle still forming: 5000.");
        Line(result, "SMA(20)").Should().StartWith("SMA(20): 1049.5;");
    }

    [TestMethod]
    public async Task ExecuteAsync_CandleThatHasJustClosed_IsNotTrustedYet()
    {
        var candles = CreateCandles(61, i => 1000 + i);
        var closeTime = LastOpen.AddHours(1);

        // The clock of this computer is not the one of the exchange: a
        // candle that has "closed" a second ago may still be trading there.
        var early = await ExecuteAsync(candles, now: closeTime.AddSeconds(1));
        var late = await ExecuteAsync(candles, now: closeTime.AddSeconds(3));

        early.Content.Should().Contain("60 closed candles").And.Contain("still forming");
        late.Content.Should().Contain("61 closed candles").And.NotContain("still forming");
    }

    [TestMethod]
    public async Task ExecuteAsync_MonthCandles_CloseWithTheCalendarMonth()
    {
        // Arrange: monthly candles, the last of which opens on the 1st of May.
        var monthly = new TimeGranularity("1M", 30 * 24 * 3600);

        var candles = Enumerable.Range(0, 40).Select(i =>
        {
            var open = new DateTime(2025, 5, 1, 0, 0, 0, DateTimeKind.Utc).AddMonths(i - 39);

            return new KLine
            {
                OpenTime = open, CloseTime = open.AddMonths(1), OpenPrice = 100 + i, HighPrice = 102 + i,
                LowPrice = 99 + i, ClosePrice = 100 + i, Volume = 10
            };
        }).ToList();

        var tool = new IndicatorTool(new StubToolClient(candles, granularities: [monthly]),
            () => new DateTime(2025, 5, 31, 12, 0, 0, DateTimeKind.Utc));

        // Act: 30 days after the 1st of May, but May has 31 of them.
        var result = await tool.ExecuteAsync(Call("""{"symbol":"BTCUSDT","granularity":"1M"}"""),
            ToolBudget.Unlimited, CancellationToken.None);

        // Assert
        result.Content.Should().Contain("39 closed candles").And.Contain("2025-04-01 00:00 UTC")
            .And.Contain("still forming");
    }

    [TestMethod]
    public async Task ExecuteAsync_ShortHistory_ReportsWhatCanBeCalculatedAndNamesTheRest()
    {
        // Arrange: enough for the short average, the bands and the index only.
        var candles = CreateCandles(30, i => 1000 + i);

        // Act
        var result = await ExecuteAsync(candles);

        // Assert
        result.Success.Should().BeTrue();

        Line(result, "SMA(20)").Should().EndWith("-> bullish");
        Line(result, "SMA(20) vs SMA(50)").Should()
            .Be("SMA(20) vs SMA(50): not enough history (50 closed candles are needed)");
        Line(result, "MACD(12,26,9)").Should().Contain("not enough history (34 closed candles");

        // An indicator that is not there has no reading to count.
        result.Content.Split(Environment.NewLine)[^1].Should()
            .StartWith("Trend rules: 1 bullish, 0 bearish, 0 neutral. " +
                       "Overbought/oversold rules: 1 overbought, 0 oversold, 1 neutral.");
    }

    [TestMethod]
    public async Task ExecuteAsync_WithoutACross_DoesNotClaimOne()
    {
        var result = await ExecuteAsync(CreateCandles(30, i => 1000 + i));

        // The close has been above the average for as long as the average exists.
        Line(result, "SMA(20)").Should().Contain("on that side for all the 11 candles that can be compared");
    }

    [TestMethod]
    public async Task ExecuteAsync_PriceThatDoesNotMove_HasNoDirection()
    {
        // Arrange: a price whose averages differ from it by the rounding errors only.
        var candles = CreateCandles(250, _ => 0.9998);

        // Act
        var result = await ExecuteAsync(candles);

        // Assert: it is not for the rounding errors to call it "bullish" or "bearish".
        Line(result, "SMA(20)").Should().Be("SMA(20): 0.9998; the close is equal to it -> neutral");
        Line(result, "SMA(20) vs SMA(50)").Should()
            .Be("SMA(20) vs SMA(50): 0.9998 vs 0.9998; the averages are equal -> neutral");
        Line(result, "MACD(12,26,9)").Should()
            .Be("MACD(12,26,9): line 0, signal line 0, histogram 0; the line is equal to the signal line -> neutral");
        Line(result, "Bollinger Bands(20,2)").Should().Contain("the band has no width").And.EndWith("-> neutral");
        Line(result, "RSI(14)").Should().Be("RSI(14): 50.0; between 30 and 70 -> neutral");

        result.Content.Should().Contain("Trend rules: 0 bullish, 0 bearish, 3 neutral.");
    }

    [TestMethod]
    public async Task ExecuteAsync_RsiIsJudgedByTheValueThatIsShown()
    {
        // Arrange: gains of 70.03 and losses of 29.97 within the period make
        // the index 70.03, which is shown as "70.0".
        double[] closes = [1000, 1070.03, 1040.06];

        var candles = CreateCandles(IndicatorTool.MinHistoryLength, i => closes[Math.Min(i, 2)]);

        // Act
        var result = await ExecuteAsync(candles);

        // Assert: "70.0; above 70" would contradict itself.
        Line(result, "RSI(14)").Should().Be("RSI(14): 70.0; between 30 and 70 -> neutral");
    }

    [TestMethod]
    public async Task ExecuteAsync_VerySmallPrices_AreReportedInFull()
    {
        var result = await ExecuteAsync(CreateCandles(100, i => 0.00001234 * (1 + 0.01 * Math.Sin(i))));

        result.Success.Should().BeTrue();
        result.Content.Should().NotContain("E-").And.Contain("0.0000123");
    }

    [TestMethod]
    public async Task ExecuteAsync_GapsInTheHistory_AreLeftOut()
    {
        // Arrange: the exchange was down for five hours, which the cache
        // represents with "invalid" candles.
        var candles = CreateCandles(100, i => 1000 + i);

        for (var i = 40; i < 45; i++)
            candles[i] = KLine.Invalid(candles[i].OpenTime, candles[i].CloseTime);

        // Act
        var result = await ExecuteAsync(candles);

        // Assert: a price of zero would wreck every average.
        result.Content.Should().Contain("95 closed candles");
        Line(result, "SMA(20)").Should().StartWith("SMA(20): 1089.5;");
    }

    [TestMethod]
    public async Task ExecuteAsync_TooLittleHistory_ReportsFailure()
    {
        var result = await ExecuteAsync(CreateCandles(IndicatorTool.MinHistoryLength - 1, i => 1000 + i));

        result.Success.Should().BeFalse();
        result.Content.Should().Contain("not enough history").And.Contain("14 closed candles");
    }

    [TestMethod]
    public async Task ExecuteAsync_UsesTheMostRecentCandlesOnly()
    {
        var result = await ExecuteAsync(CreateCandles(IndicatorTool.HistoryLength + 100, i => 1000 + i));

        result.Content.Should().Contain($"{IndicatorTool.HistoryLength} closed candles");
    }

    [TestMethod]
    public async Task ExecuteAsync_FullReport_IsGivenWhenThereIsRoomForIt()
    {
        var candles = CreateCandles(250, i => 48000 + 300 * Math.Sin(0.2 * i));

        var unlimited = await ExecuteAsync(candles);
        var roomy = await ExecuteAsync(candles, budget: new ToolBudget(2000));

        roomy.Content.Should().Be(unlimited.Content);
        roomy.Summary.Should().NotContain("shortened");

        // The candles the indicators are calculated from would take ten times as much.
        ToolBudget.EstimateTokens(unlimited.Content).Should().BeLessThan(1100);
    }

    [TestMethod]
    public async Task ExecuteAsync_TightBudget_GivesTheShortReportInsteadOfNothing()
    {
        // Arrange: the least room a request is served with at all.
        var budget = new ToolBudget(ChatTurnRunner.MinToolTokens);
        var candles = CreateCandles(250, i => 104000 + 3000 * Math.Sin(0.2 * i));

        // Act
        var result = await ExecuteAsync(candles, budget: budget);

        // Assert: the indicators can't be "asked for less of", so it is up to
        // the tool to fit them in.
        result.Success.Should().BeTrue();
        result.Summary.Should().Contain("shortened");
        result.IsLimitedByContext.Should().BeTrue();
        budget.Fits(result.Content).Should().BeTrue();

        foreach (var name in new[] { "SMA(20)", "SMA(20) vs SMA(50)", "MACD(12,26,9)", "Bollinger Bands(20,2)", "RSI(14)" })
            Line(result, name).Should().Contain(" -> ");

        result.Content.Should().Contain("250 closed 1h candles").And.Contain("Last close:")
            .And.Contain("not forecasts").And.NotContain("on that side");
    }

    [TestMethod]
    public async Task ExecuteAsync_NoRoomEvenForTheShortReport_SaysSoWithoutAdvisingToAskForLess()
    {
        var result = await ExecuteAsync(CreateCandles(250, i => 1000 + i), budget: new ToolBudget(100));

        result.Success.Should().BeFalse();
        result.Content.Should().Contain("almost full").And.NotContain("Ask for less");
        result.IsLimitedByContext.Should().BeTrue();
    }

    [TestMethod]
    public async Task ExecuteAsync_NormalizesTheSymbolAndTheGranularity()
    {
        var client = new StubToolClient(CreateCandles(60, i => 1000 + i));
        var tool = new IndicatorTool(client, () => Now);

        var result = await tool.ExecuteAsync(Call("""{"symbol":" btcusdt ","granularity":"1D"}"""),
            ToolBudget.Unlimited, CancellationToken.None);

        result.Success.Should().BeTrue();
        client.LastSymbol.Should().Be("BTCUSDT");
        client.LastGranularity.Name.Should().Be("1d");
    }

    [TestMethod]
    public async Task ExecuteAsync_WithoutSymbol_ReportsFailure()
    {
        var result = await ExecuteAsync(CreateCandles(60, i => 1000 + i), Call("""{"granularity":"1h"}"""));

        result.Success.Should().BeFalse();
        result.Content.Should().Contain("symbol");
    }

    [TestMethod]
    public async Task ExecuteAsync_UnsupportedGranularity_ReportsFailureWithTheAlternatives()
    {
        var result = await ExecuteAsync(CreateCandles(60, i => 1000 + i),
            Call("""{"symbol":"BTCUSDT","granularity":"3s"}"""));

        result.Success.Should().BeFalse();
        result.Content.Should().Contain("1h").And.Contain("1d");
    }

    [TestMethod]
    public async Task ExecuteAsync_UnknownSymbol_ReportsFailureInsteadOfThrowing()
    {
        var registry = new ToolRegistry(new IndicatorTool(new StubToolClient([], success: false)));

        var result = await registry.ExecuteAsync(Call("""{"symbol":"NOSUCHPAIR","granularity":"1h"}"""),
            ToolBudget.Unlimited, CancellationToken.None);

        result.Success.Should().BeFalse();
        result.Content.Should().Contain("NOSUCHPAIR");
    }

    [TestMethod]
    public async Task ExecuteAsync_ClientReturningNothing_ReportsFailureInsteadOfThrowing()
    {
        var result = await ExecuteAsync(null);

        result.Success.Should().BeFalse();
        result.Content.Should().Contain("No data could be retrieved");
    }
}
