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

using System.Globalization;
using BAnalyzerCore.DataStructures;
using BAnalyzerCore.Ollama;
using FluentAssertions;

namespace BAnalyzerCoreTest;

/// <summary>
/// Tests of <see cref="CandleTool"/>.
/// </summary>
[TestClass]
public class CandleToolTest
{
    /// <summary>
    /// Returns the given number of consecutive hourly "k-lines".
    /// </summary>
    private static IList<KLine> CreateCandles(int count)
    {
        var start = new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        return Enumerable.Range(0, count).Select(i => new KLine
        {
            OpenTime = start.AddHours(i),
            CloseTime = start.AddHours(i + 1),
            OpenPrice = 100.0 + i,
            HighPrice = 110.0 + i,
            LowPrice = 90.0 + i,
            ClosePrice = 105.0 + i,
            Volume = 1000.0 + i
        }).ToList();
    }

    /// <summary>
    /// Returns the rows of the table of hourly candles the given result contains.
    /// </summary>
    private static string[] Rows(ToolCallResult result) => result.Content.Split(Environment.NewLine)
        .Where(x => x.StartsWith("01-0", StringComparison.Ordinal)).ToArray();

    /// <summary>
    /// Builds a request for the given number of hourly candles.
    /// </summary>
    private static ToolCall HourlyCall(int count) => StubToolClient.Call(
        $$"""{"symbol":"BTCUSDT","granularity":"1h","count":{{count}}}""", CandleTool.ToolName);

    [TestMethod]
    public void GetDefinition_RestrictsGranularityToTheSupportedValues()
    {
        // Arrange
        var client = new StubToolClient(CreateCandles(1));
        var tool = new CandleTool(client);

        // Act
        var definition = tool.GetDefinition();

        // Assert
        definition.Name.Should().Be(CandleTool.ToolName);
        var granularity = definition.Parameters.Single(x => x.Name == "granularity");

        granularity.AllowedValues.Should().Equal(["1h", "1d"],
            "the model must not be able to ask for an interval the exchange can't serve");
    }

    [TestMethod]
    public void GetDefinition_WithoutGranularities_ReturnsNull()
    {
        // Arrange
        var tool = new CandleTool(new StubToolClient(CreateCandles(1), granularities: []));

        // Act
        var definition = tool.GetDefinition();

        // Assert
        definition.Should().BeNull();
    }

    [TestMethod]
    public async Task ExecuteAsync_WithoutReportedGranularities_ReportsFailureInsteadOfThrowing()
    {
        // Arrange
        var tool = new CandleTool(new StubToolClient(CreateCandles(1)) { Granularities = null });

        // Act
        var result = await tool.ExecuteAsync(StubToolClient.Call("""{"symbol":"BTCUSDT","granularity":"1d"}""",
            CandleTool.ToolName), ToolBudget.Unlimited, CancellationToken.None);

        // Assert
        tool.GetDefinition().Should().BeNull();
        result.Success.Should().BeFalse();
        result.Content.Should().Contain("granularity");
    }

    [TestMethod]
    public async Task ExecuteAsync_ReturnsTheRequestedCandles()
    {
        // Arrange
        var client = new StubToolClient(CreateCandles(10));
        var tool = new CandleTool(client);

        // Act
        var result = await tool.ExecuteAsync(
            StubToolClient.Call("""{"symbol":"btcusdt","granularity":"1d","count":10}""",
                CandleTool.ToolName), ToolBudget.Unlimited, CancellationToken.None);

        // Assert
        result.Success.Should().BeTrue();

        client.LastSymbol.Should().Be("BTCUSDT", "the symbol must be normalized");
        client.LastGranularity.Name.Should().Be("1d");

        var rows = result.Content.Split(Environment.NewLine)
            .Where(x => x.StartsWith("2025-01-01", StringComparison.Ordinal)).ToArray();

        rows.Should().HaveCount(10);
    }

    [TestMethod]
    public async Task ExecuteAsync_ClampsTheCountAndSaysSo()
    {
        // Arrange
        var tool = new CandleTool(new StubToolClient(CreateCandles(3)));

        // Act
        var result = await tool.ExecuteAsync(
            StubToolClient.Call("""{"symbol":"BTCUSDT","granularity":"1h","count":100000}""",
                CandleTool.ToolName), ToolBudget.Unlimited, CancellationToken.None);

        // Assert
        result.Success.Should().BeTrue();

        // Silently returning less than was asked for would let the model draw
        // conclusions from a series it believes to be longer than it is.
        result.Content.Should().Contain(CandleTool.MaxCandlesPerCall.ToString());
        result.Content.Should().Contain("100000");
    }

    [TestMethod]
    public async Task ExecuteAsync_ReturnsOnlyTheMostRecentCandles()
    {
        // Arrange
        var tool = new CandleTool(new StubToolClient(CreateCandles(10)));

        // Act
        var result = await tool.ExecuteAsync(
            StubToolClient.Call("""{"symbol":"BTCUSDT","granularity":"1h","count":3}""",
                CandleTool.ToolName), ToolBudget.Unlimited, CancellationToken.None);

        // Assert
        var rows = Rows(result);

        rows.Should().HaveCount(3);
        rows[^1].Should().StartWith("01-01 09:00");
    }

    [TestMethod]
    public async Task ExecuteAsync_AcceptsTheCountReportedAsAString()
    {
        // Arrange
        var tool = new CandleTool(new StubToolClient(CreateCandles(5)));

        // Act
        var result = await tool.ExecuteAsync(
            StubToolClient.Call("""{"symbol":"BTCUSDT","granularity":"1h","count":"5"}""",
                CandleTool.ToolName), ToolBudget.Unlimited, CancellationToken.None);

        // Assert
        result.Success.Should().BeTrue();
    }

    [TestMethod]
    public async Task ExecuteAsync_UnsupportedGranularity_ReportsFailureWithTheAlternatives()
    {
        // Arrange
        var tool = new CandleTool(new StubToolClient(CreateCandles(5)));

        // Act
        var result = await tool.ExecuteAsync(
            StubToolClient.Call("""{"symbol":"BTCUSDT","granularity":"3s","count":5}""",
                CandleTool.ToolName), ToolBudget.Unlimited, CancellationToken.None);

        // Assert
        result.Success.Should().BeFalse();
        result.Content.Should().Contain("1h").And.Contain("1d");
    }

    [TestMethod]
    public async Task ExecuteAsync_WithoutSymbol_ReportsFailure()
    {
        // Arrange
        var tool = new CandleTool(new StubToolClient(CreateCandles(5)));

        // Act
        var result = await tool.ExecuteAsync(
            StubToolClient.Call("""{"granularity":"1h","count":5}""",
                CandleTool.ToolName), ToolBudget.Unlimited, CancellationToken.None);

        // Assert
        result.Success.Should().BeFalse();
        result.Content.Should().Contain("symbol");
    }

    [TestMethod]
    public async Task ExecuteAsync_UnknownSymbol_ReportsFailureInsteadOfThrowing()
    {
        // Arrange
        var registry = new ToolRegistry(new CandleTool(new StubToolClient([], success: false)));

        // Act
        var result = await registry.ExecuteAsync(
            StubToolClient.Call("""{"symbol":"NOSUCHPAIR","granularity":"1h","count":5}""",
                CandleTool.ToolName), ToolBudget.Unlimited, CancellationToken.None);

        // Assert
        result.Success.Should().BeFalse();
        result.Content.Should().Contain("NOSUCHPAIR");
    }

    [TestMethod]
    public async Task ExecuteAsync_DeclaresThatTheDataIsNotATradeTape()
    {
        // Arrange  
        var tool = new CandleTool(new StubToolClient(CreateCandles(2)));

        // Act
        var result = await tool.ExecuteAsync(
            StubToolClient.Call("""{"symbol":"BTCUSDT","granularity":"1h","count":2}""",
                CandleTool.ToolName), ToolBudget.Unlimited, CancellationToken.None);

        // Assert
        result.Content.Should().Contain("not a raw trade tape");
    }

    [TestMethod]
    public async Task ExecuteAsync_RendersTheCandlesCompactly()
    {
        // Arrange
        var tool = new CandleTool(new StubToolClient(CreateCandles(2)));

        // Act
        var result = await tool.ExecuteAsync(HourlyCall(2), ToolBudget.Unlimited, CancellationToken.None);

        // Assert: every character of a row costs the model about a token, so
        // there are no padded separators and no year (the header has it).
        Rows(result).Should().Equal("01-01 00:00,100,110,90,105,1000", "01-01 01:00,101,111,91,106,1001");
        result.Content.Should().Contain("2025-01-01 00:00").And.Contain("open,high,low,close,volume");
    }

    [TestMethod]
    public async Task ExecuteAsync_LongPeriod_KeepsTheYear()
    {
        // Arrange: hourly candles that are a year apart can't be told apart by the month and the day.
        var candles = CreateCandles(2);
        candles[1] = candles[1] with { OpenTime = candles[0].OpenTime.AddYears(1) };

        var tool = new CandleTool(new StubToolClient(candles));

        // Act
        var result = await tool.ExecuteAsync(HourlyCall(2), ToolBudget.Unlimited, CancellationToken.None);

        // Assert
        result.Content.Should().Contain("2025-01-01 00:00,").And.Contain("2026-01-01 00:00,");
    }

    [TestMethod]
    public async Task ExecuteAsync_LimitedBudget_ReturnsTheMostRecentCandlesThatFitAndSaysSo()
    {
        // Arrange
        var tool = new CandleTool(new StubToolClient(CreateCandles(200)));
        var budget = new ToolBudget(1500);

        // Act
        var result = await tool.ExecuteAsync(HourlyCall(200), budget, CancellationToken.None);

        // Assert
        result.Success.Should().BeTrue();
        budget.Fits(result.Content).Should().BeTrue();

        var rows = Rows(result);

        rows.Length.Should().BeInRange(10, 199);
        rows[^1].Should().StartWith("01-09 07:00", "the most recent candles are the ones to keep");

        // Silently returning less than was asked for would let the model draw
        // conclusions from a series it believes to be longer than it is.
        result.Content.Should().Contain($"only the {rows.Length} most recent candles");
        result.Content.Should().StartWith($"BTCUSDT: {rows.Length} 1h candles");
        result.Summary.Should().Contain("limited by the context");
        result.IsLimitedByContext.Should().BeTrue();
    }

    [TestMethod]
    public async Task ExecuteAsync_SufficientBudget_ReturnsEverythingWithoutANote()
    {
        // Arrange
        var tool = new CandleTool(new StubToolClient(CreateCandles(20)));

        // Act
        var result = await tool.ExecuteAsync(HourlyCall(20), new ToolBudget(5000), CancellationToken.None);

        // Assert
        Rows(result).Should().HaveCount(20);
        result.Content.Should().NotContain("Note:");
        result.Summary.Should().NotContain("limited");
        result.IsLimitedByContext.Should().BeFalse();
    }

    [TestMethod]
    public async Task ExecuteAsync_NoRoomForASingleCandle_ReportsFailure()
    {
        // Arrange
        var tool = new CandleTool(new StubToolClient(CreateCandles(20)));

        // Act
        var result = await tool.ExecuteAsync(HourlyCall(20), new ToolBudget(50), CancellationToken.None);

        // Assert
        result.Success.Should().BeFalse();
        result.Content.Should().Contain("context");
        result.IsLimitedByContext.Should().BeTrue();
    }

    [TestMethod]
    public async Task ExecuteAsync_LargePricesAndVolumes_AreReportedInFull()
    {
        // Arrange: the magnitudes of a major pair, where the limit of the
        // significant digits is shorter than the integer part.
        var candles = CreateCandles(1).Select(x => x with
        {
            OpenPrice = 104321.55, HighPrice = 104999.4, LowPrice = 103870.12,
            ClosePrice = 104500.0, Volume = 123456.7
        }).ToList();

        var tool = new CandleTool(new StubToolClient(candles));

        // Act
        var result = await tool.ExecuteAsync(HourlyCall(1), ToolBudget.Unlimited, CancellationToken.None);

        // Assert: the scientific notation is both longer and less precise.
        Rows(result).Should().Equal("01-01 00:00,104322,104999,103870,104500,123457");
        result.Content.Should().NotContain("E+");
    }

    [TestMethod]
    public async Task ExecuteAsync_ForeignCulture_KeepsTheHeaderConsistentWithTheRows()
    {
        // Arrange: a culture with a calendar and a time separator of its own.
        var original = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo("th-TH");

        try
        {
            var tool = new CandleTool(new StubToolClient(CreateCandles(2)));

            // Act
            var result = await tool.ExecuteAsync(HourlyCall(2), ToolBudget.Unlimited, CancellationToken.None);

            // Assert: the rows leave the year out and rely on the header for it.
            result.Content.Should().Contain("from 2025-01-01 00:00 to 2025-01-01 01:00 UTC");
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }

    [TestMethod]
    public async Task ExecuteAsync_AnyBudget_IsNeverExceededAndTheHeaderTellsTheTruth()
    {
        // Arrange: the largest table a single call can deliver, with the
        // numbers of the largest size.
        var candles = CreateCandles(CandleTool.MaxCandlesPerCall).Select(x => x with
        {
            OpenPrice = 104321.55, HighPrice = 104999.4, LowPrice = 103870.12,
            ClosePrice = 104500.0, Volume = 123456.7
        }).ToList();

        var tool = new CandleTool(new StubToolClient(candles));

        for (var tokens = 300; tokens <= 120000; tokens += tokens < 3000 ? 7 : 1999)
        {
            var budget = new ToolBudget(tokens);

            // Act
            var result = await tool.ExecuteAsync(HourlyCall(CandleTool.MaxCandlesPerCall), budget,
                CancellationToken.None);

            // Assert
            budget.Fits(result.Content).Should().BeTrue($"the budget is {tokens} tokens");

            if (!result.Success) continue;

            var rows = result.Content.Split(Environment.NewLine).Count(x => x.Contains(",104322,"));

            result.Content.Should().StartWith($"BTCUSDT: {rows} 1h candles");

            if (rows < CandleTool.MaxCandlesPerCall)
                result.Content.Should().Contain($"only the {rows} most recent candles");
        }
    }
}
