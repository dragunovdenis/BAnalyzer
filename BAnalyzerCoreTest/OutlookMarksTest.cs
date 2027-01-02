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

using BAnalyzer.DataStructures;
using BAnalyzerCore.DataStructures;
using BAnalyzerCore.Ollama;
using FluentAssertions;

namespace BAnalyzerCoreTest;

/// <summary>
/// Tests of <see cref="OutlookMarks"/>: the outlooks of the AI Helper as marks on a price chart.
/// </summary>
[TestClass]
public class OutlookMarksTest
{
    private static readonly TimeGranularity Hour = new("1h", 3600);
    private static readonly TimeGranularity Day = new("1d", 86400);
    private static readonly TimeGranularity Month = new("1M", 2592000);
    private static readonly TimeSpan OneDay = TimeSpan.FromDays(1);

    /// <summary>
    /// A moment of the test market.
    /// </summary>
    private static readonly DateTime Start = new(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc);

    /// <summary>
    /// The prices of the candles go from 90 to 110, so a mark is this far from its candle.
    /// </summary>
    private const double Distance = 0.8;

    /// <summary>
    /// Returns candles of the given size; each of them goes from 95 to 105, the first one from 90 to 110.
    /// </summary>
    private static List<KLine> Candles(TimeGranularity granularity, int count)
    {
        var result = new List<KLine>();

        for (var open = Start; result.Count < count; open = granularity.GetNextOpenTime(open))
            result.Add(new KLine
            {
                OpenTime = open, CloseTime = granularity.GetNextOpenTime(open).AddMilliseconds(-1), OpenPrice = 100,
                ClosePrice = 101, LowPrice = open == Start ? 90 : 95, HighPrice = open == Start ? 110 : 105, Volume = 1,
            });

        return result;
    }

    /// <summary>
    /// Returns an outlook that was stated the given number of hours after the start at a price of 100.
    /// </summary>
    private static VerdictRecord Outlook(double hours, VerdictDirection direction, double? priceAtEnd = null,
        string model = "model-a", int? regularDay = null, string symbol = "BTCUSDT", TimeSpan? horizon = null,
        string problem = null) => new()
    {
        Id = Guid.NewGuid(), Model = model, MadeUtc = Start.AddHours(hours), Question = "?", Symbol = symbol,
        Direction = direction, Confidence = direction switch
        {
            VerdictDirection.Up => 0.4, VerdictDirection.Down => -0.4, _ => 0,
        },
        Horizon = horizon ?? OneDay, HorizonText = "1 day", Price = 100, PriceAtEnd = priceAtEnd, UsualMove = 0.1,
        RegularDay = regularDay is { } day ? new DateTime(2026, 6, day) : null, Problem = problem,
    };

    /// <summary>
    /// Returns the marks of the given outlooks for a day on a chart of hours.
    /// </summary>
    private static IReadOnlyList<ChartAnnotation> Create(params VerdictRecord[] outlooks) =>
        OutlookMarks.Create(outlooks, "BTCUSDT", OneDay, Candles(Hour, 72), Hour, Start.AddDays(3));

    [TestMethod]
    public void RunHasOneMarkWhereItBeganThatShowsWhatMostModelsSaid()
    {
        // Act: the run goes over into the next candle, and one question is asked again much later.
        var marks = Create(
            Outlook(5.9, VerdictDirection.Up, 103, "model-a", 1), Outlook(6.1, VerdictDirection.Up, 102, "model-b", 1),
            Outlook(6.2, VerdictDirection.Down, 102, "model-c", 1), Outlook(20, VerdictDirection.Up, 99, "model-d", 1),
            Outlook(30, VerdictDirection.Down, 103, "model-a", 2));

        // Assert
        marks.Should().HaveCount(2);
        marks[0].Time.Should().BeCloseTo(Start.AddHours(5.5), TimeSpan.FromSeconds(1));
        marks[0].Direction.Should().Be(AnnotationDirection.Up);
        marks[0].Outcome.Should().Be(AnnotationOutcome.Hit, "two of the three that said \"up\" were right");
        marks[0].Label.Should().Be("3/4");
        marks[0].Price.Should().BeApproximately(95 - Distance, 1e-9);
        marks[1].Time.Should().BeCloseTo(Start.AddHours(30.5), TimeSpan.FromSeconds(1));
        marks[1].Direction.Should().Be(AnnotationDirection.Down);
        marks[1].Outcome.Should().Be(AnnotationOutcome.Miss);
        marks[1].Label.Should().BeNull("there is one outlook only");
        marks[1].Price.Should().BeApproximately(105 + Distance, 1e-9);
    }

    [TestMethod]
    public void TextOfAMarkListsTheOutlooksInTheOrderTheyWereStatedIn()
    {
        var mark = Create(Outlook(6.5, VerdictDirection.Sideways, null, "model-b", 1),
            Outlook(6, VerdictDirection.Up, 103, "model-a", 1), Outlook(6.6, VerdictDirection.Up, null, "model-c", 1),
            Outlook(6.7, VerdictDirection.Up, null, "model-d", 1, problem: "No price.")).Should().ContainSingle()
            .Subject;

        static string Local(double hours) => Start.AddHours(hours).ToLocalTime().ToString("yyyy-MM-dd HH:mm");
        mark.ToolTip.Split('\n').Should().Equal("Outlooks for 24 hours: 3 up, 1 sideways",
            $"{Local(6)}  up (+0.4)  model-a: ✔ right, +3.00 %",
            $"{Local(6.5)}  sideways (0)  model-b: waiting for prices",
            $"{Local(6.6)}  up (+0.4)  model-c: waiting for prices",
            $"{Local(6.7)}  up (+0.4)  model-d: can't be scored");
    }

    [TestMethod]
    public void LongListIsCutShort()
    {
        var outlooks = Enumerable.Range(0, OutlookMarks.MaxListed + 3)
            .Select(x => Outlook(6, VerdictDirection.Up, null, $"model-{x}", 1)).ToArray();

        var full = Create(outlooks[..OutlookMarks.MaxListed]).Should().ContainSingle().Subject;
        full.ToolTip.Split('\n').Should().HaveCount(OutlookMarks.MaxListed + 1).And.NotContain(x => x.Contains('…'));

        var cut = Create(outlooks).Should().ContainSingle().Subject;
        cut.ToolTip.Split('\n').Should().HaveCount(OutlookMarks.MaxListed + 2).And.EndWith("… and 3 more");
        cut.Label.Should().Be("15/15");
    }

    [TestMethod]
    public void DividedModelsHaveANeutralMark()
    {
        var mark = Create(Outlook(6, VerdictDirection.Up, 103, "a", 1), Outlook(6, VerdictDirection.Down, 103, "b", 1),
            Outlook(6, VerdictDirection.Up, 103, "c", 1), Outlook(6, VerdictDirection.Down, 103, "d", 1),
            Outlook(6, VerdictDirection.Sideways, 103, "e", 1)).Should().ContainSingle().Subject;

        mark.Direction.Should().Be(AnnotationDirection.Mixed);
        mark.Outcome.Should().Be(AnnotationOutcome.Tie);
        mark.Label.Should().Be("2/5");
        mark.Price.Should().BeApproximately(105 + Distance, 1e-9);
    }

    [TestMethod]
    public void ColourSaysHowTheMajorityHasTurnedOut()
    {
        static AnnotationOutcome Of(params double?[] prices) => Create(prices.Select(x =>
            Outlook(6, VerdictDirection.Up, x, regularDay: 1)).ToArray()).Should().ContainSingle().Subject.Outcome;

        Of(101, 102, 99).Should().Be(AnnotationOutcome.Hit);
        Of(101, 98, 99).Should().Be(AnnotationOutcome.Miss);
        Of(101, 99).Should().Be(AnnotationOutcome.Tie);
        Of(null, null).Should().Be(AnnotationOutcome.Pending);
        Of(101, null, null).Should().Be(AnnotationOutcome.Hit, "those that are scored count");
        Of(101, 99, null).Should().Be(AnnotationOutcome.Tie, "one of the scored ones was right and one wrong");

        Create(Outlook(6, VerdictDirection.Sideways, 103)).Should().ContainSingle().Which.Should()
            .Match<ChartAnnotation>(x => x.Direction == AnnotationDirection.Sideways &&
                                         x.Outcome == AnnotationOutcome.Hit);
        Create(Outlook(6, VerdictDirection.Up, problem: "No price.")).Should().ContainSingle().Which.Outcome.Should()
            .Be(AnnotationOutcome.Tie, "it will never be scored");
        Create(Outlook(6, VerdictDirection.Up, problem: "No price.", regularDay: 1),
                Outlook(6, VerdictDirection.Up, regularDay: 1)).Should().ContainSingle().Which.Outcome.Should()
            .Be(AnnotationOutcome.Pending, "the other one will be scored");
    }

    [TestMethod]
    public void OutlooksOfTheUserHaveMarksOfTheirOwnUnlessTheyShareACandle()
    {
        VerdictRecord[] outlooks =
        [
            Outlook(6, VerdictDirection.Up, regularDay: 1), Outlook(7, VerdictDirection.Down),
            Outlook(8, VerdictDirection.Up), Outlook(25, VerdictDirection.Down),
        ];

        Create(outlooks).Should().HaveCount(4).And.OnlyContain(x => x.Label == null);

        var days = OutlookMarks.Create(outlooks, "BTCUSDT", OneDay, Candles(Day, 3), Day, Start.AddDays(1));
        days.Select(x => (x.Direction, x.Label)).Should()
            .Equal((AnnotationDirection.Up, "2/3"), (AnnotationDirection.Down, null));

        // Calendar months: the 30th of June is in June and the last hour of July in July, the 31st of May in neither.
        var months = OutlookMarks.Create([Outlook(-1, VerdictDirection.Up), Outlook(29.5 * 24, VerdictDirection.Up),
            Outlook(61 * 24 - 1, VerdictDirection.Down)], "BTCUSDT", OneDay, Candles(Month, 2), Month, Start);
        months.Select(x => x.Direction).Should().Equal(AnnotationDirection.Up, AnnotationDirection.Down);
    }

    [TestMethod]
    public void OnlyTheOutlooksOfTheCoinTheHorizonAndTheCandlesAreMarked()
    {
        Create(Outlook(6, VerdictDirection.Up, symbol: "ETHUSDT"),
            Outlook(6, VerdictDirection.Up, horizon: TimeSpan.FromDays(7)),
            Outlook(-0.1, VerdictDirection.Up),
            Outlook(72, VerdictDirection.Up)).Should().BeEmpty();
        Create(Outlook(0, VerdictDirection.Up, symbol: "btcusdt"), Outlook(71.99, VerdictDirection.Up)).Should()
            .HaveCount(2);

        // Candles the exchange does not have are no place for a mark, and their prices of zero count for nothing.
        var candles = Candles(Hour, 10);
        candles[6] = new KLine { OpenTime = candles[6].OpenTime, CloseTime = candles[6].CloseTime };
        OutlookMarks.Create([Outlook(6.5, VerdictDirection.Up), Outlook(7.5, VerdictDirection.Up)], "BTCUSDT", OneDay,
                candles, Hour, Start).Should().ContainSingle().Which.Price.Should()
            .BeApproximately(95 - Distance, 1e-9);
        OutlookMarks.Create([Outlook(6.5, VerdictDirection.Up)], "BTCUSDT", OneDay, [], Hour, Start).Should().BeEmpty();
    }

    [TestMethod]
    public void HorizonsThatCountAsOneAreMarkedTogether() =>
        OutlookMarks.Create([
                Outlook(6, VerdictDirection.Up, horizon: TimeSpan.FromDays(365)),
                Outlook(8, VerdictDirection.Up, horizon: TimeSpan.FromDays(360)),
                Outlook(10, VerdictDirection.Up, horizon: TimeSpan.FromDays(300)),
            ], "BTCUSDT", TimeSpan.FromDays(360), Candles(Hour, 72), Hour, Start).Should().HaveCount(2);

    [TestMethod]
    public void MarkKeepsClearOfTheCandlesNextToIt()
    {
        // The first candle goes from 90 to 110, two candles away from the third and three from the fourth.
        Create(Outlook(2.5, VerdictDirection.Up)).Single().Price.Should().BeApproximately(90 - Distance, 1e-9);
        Create(Outlook(2.5, VerdictDirection.Down)).Single().Price.Should().BeApproximately(110 + Distance, 1e-9);
        Create(Outlook(3.5, VerdictDirection.Up)).Single().Price.Should().BeApproximately(95 - Distance, 1e-9);
        Create(Outlook(71.5, VerdictDirection.Down)).Single().Price.Should().BeApproximately(105 + Distance, 1e-9);
    }

    [TestMethod]
    public void RunThatBeganBeforeTheCandlesIsNotMarkedWhereItWentOn() =>
        Create(Outlook(-0.5, VerdictDirection.Up, regularDay: 1), Outlook(0.5, VerdictDirection.Up, regularDay: 1))
            .Should().BeEmpty();

    [TestMethod]
    public void HorizonsOfTheCoinAreOfferedOnceTheShortestFirst()
    {
        VerdictRecord[] outlooks =
        [
            Outlook(1, VerdictDirection.Up, horizon: TimeSpan.FromDays(365)),
            Outlook(1, VerdictDirection.Up, horizon: TimeSpan.FromDays(7)), Outlook(2, VerdictDirection.Up),
            Outlook(3, VerdictDirection.Up), Outlook(1, VerdictDirection.Up, horizon: TimeSpan.FromMinutes(30)),
            Outlook(1, VerdictDirection.Up, horizon: TimeSpan.FromDays(360)),
            Outlook(1, VerdictDirection.Up, symbol: "ETHUSDT", horizon: TimeSpan.FromHours(4)),
        ];

        OutlookMarks.GetHorizons(outlooks, "BTCUSDT", TimeSpan.Zero).Select(x => x.Text).Should()
            .Equal("30 minutes", "24 hours", "7 days", "360 days");
        new OutlookHorizon(TimeSpan.FromDays(7), "7 days").ToString().Should().Be("7 days", "a list shows it so");

        // The chosen one stays, whether the coin has outlooks for it or not.
        OutlookMarks.GetHorizons(outlooks, "BTCUSDT", TimeSpan.FromDays(365)).Select(x => x.Text).Should()
            .Equal("30 minutes", "24 hours", "7 days", "365 days");
        OutlookMarks.GetHorizons(outlooks, "SOLUSDT", TimeSpan.FromHours(1)).Should()
            .Equal(new OutlookHorizon(TimeSpan.FromHours(1), "1 hour"));
        OutlookMarks.GetHorizons([], "SOLUSDT", TimeSpan.Zero).Should().BeEmpty();
    }

    [TestMethod]
    [DataRow(5, "5 minutes")]
    [DataRow(60, "1 hour")]
    [DataRow(90, "90 minutes")]
    [DataRow(1440, "24 hours")]
    [DataRow(2160, "36 hours")]
    [DataRow(2880, "2 days")]
    public void HorizonIsPutInWords(int minutes, string expected) =>
        OutlookMarks.CreateHorizon(TimeSpan.FromMinutes(minutes)).Text.Should().Be(expected);
}
