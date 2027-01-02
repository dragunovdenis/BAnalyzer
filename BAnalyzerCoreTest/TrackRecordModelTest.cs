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
using BAnalyzerCore.Ollama;
using FluentAssertions;

namespace BAnalyzerCoreTest;

/// <summary>
/// Tests of <see cref="TrackRecordModel"/>: what the Track record view of the AI Helper shows.
/// </summary>
[TestClass]
public class TrackRecordModelTest
{
    private static readonly DateTime Start = new(2026, 6, 1, 10, 30, 0, DateTimeKind.Utc);

    /// <summary>
    /// Returns a record of an outlook for one day, with the given prices.
    /// </summary>
    private static VerdictRecord Record(VerdictDirection direction, double confidence, double? price,
        double? priceAtEnd, string model = "model-a", double? usualMove = 0.1, string problem = null,
        int hoursLater = 0, string question = "Where is it going?") => new()
    {
        Id = Guid.NewGuid(), Model = model, MadeUtc = Start.AddHours(hoursLater), Question = question,
        Symbol = "BTCUSDT", Direction = direction, Confidence = confidence, Horizon = TimeSpan.FromDays(1),
        HorizonText = "1 day", Price = price, PriceAtEnd = priceAtEnd, UsualMove = usualMove, Problem = problem,
    };

    /// <summary>
    /// Formats a moment as the view does.
    /// </summary>
    private static string Local(DateTime utc) => utc.ToLocalTime().ToString("yyyy-MM-dd HH:mm");

    [TestMethod]
    public void EmptyJournalSaysHowItGetsFilled()
    {
        var model = new TrackRecordModel([], [], Start);

        model.Lines.Should().BeEmpty();
        model.GetOutlooks(null).Should().BeEmpty();
        model.Summary.Should().StartWith("No outlook is recorded yet. Ask the helper").And.EndWith("has passed.");

        // Lines that could not be used are no outlooks, and are mentioned.
        var refused = new TrackRecordModel([], [new RefusedVerdict("model-a", Start, "VERDICT: x", "No.")], Start);
        refused.Summary.Should().EndWith("has passed. Lines that could not be used so far: 1.");
        refused.Lines.Should().ContainSingle().Which.Unusable.Should().Be("1");
    }

    [TestMethod]
    [DataRow(0, 0, "–")]
    [DataRow(0, 1, "0 of 1 (few)")]
    [DataRow(19, 19, "19 of 19 (few)")]
    [DataRow(12, 20, "12 of 20 (60 %)")]
    [DataRow(13, 21, "13 of 21 (62 %)")]
    [DataRow(0, 40, "0 of 40 (0 %)")]
    [DataRow(40, 40, "40 of 40 (100 %)")]
    public void ShareOfFewIsMarkedAndNotGivenInPercent(int part, int whole, string expected) =>
        TrackRecordModel.Share(part, whole).Should().Be(expected);

    [TestMethod]
    public void LineOfAModelSaysWhatItsOutlooksWereWorth()
    {
        // Arrange: 24 scored outlooks, 20 of which took a side; a pending one, one that can't be scored and
        // a refused line.
        var records = new List<VerdictRecord>();

        for (var i = 0; i < 12; i++)
            records.Add(Record(VerdictDirection.Up, 0.5, 100, i < 9 ? 104 : 98));          // strong: 9 of 12

        for (var i = 0; i < 8; i++)
            records.Add(Record(VerdictDirection.Down, -0.2, 100, i < 3 ? 98 : 104));       // weak: 3 of 8

        for (var i = 0; i < 4; i++)
            records.Add(Record(VerdictDirection.Sideways, 0, 100, i < 3 ? 101 : 120,
                usualMove: i == 0 ? null : 0.1));                                          // 2 of 3 judged

        records.Add(Record(VerdictDirection.Up, 0.5, 100, null));
        records.Add(Record(VerdictDirection.Up, 0.5, null, null, problem: "No."));
        RefusedVerdict[] refused = [new("model-a", Start, "VERDICT: x", "No.")];

        // Act
        var model = new TrackRecordModel(records, refused, Start);

        // Assert: one model has no line of all the models.
        var line = model.Lines.Should().ContainSingle().Subject;
        line.Should().Be(new TrackRecordLine("model-a", "model-a", Outlooks: "26", Pending: "1",
            TookSide: "20 of 24 (83 %)", Right: "12 of 20 (60 %)", AlwaysUp: "14 of 20 (70 %)",
            Sideways: "2 of 3 (few)", Weak: "3 of 8 (few)", Strong: "9 of 12 (few)", MeanGain: "+0.80 %",
            Unusable: "2", line.ToolTip));
        line.ToolTip.Should().Be(
            "Of 24 scored outlooks, 20 said \"up\" or \"down\" and 12 of them were right. The price was higher " +
            "after 14 of them: that many \"up\" every time would have got right. On average the price went " +
            "+0.80 % in the direction that was named, and changed by +2.20 %. 1 of the \"sideways\" could not be " +
            "judged: the coin had too little history to say what it usually moves.\n" +
            "Not usable: 1 refused verdict line and 1 outlook that can't be scored.");
        model.Summary.Should().Be("26 outlooks of 1 model: 24 scored, 1 pending, 1 that can't be scored.");
    }

    [TestMethod]
    public void SeveralModelsHaveALineOfAllOfThemFirst()
    {
        VerdictRecord[] records =
        [
            Record(VerdictDirection.Up, 0.5, 100, 110, model: "model-b"),
            Record(VerdictDirection.Up, 0.5, 100, null, model: "model-a"),
        ];

        var model = new TrackRecordModel(records, [], Start);

        model.Lines.Select(x => (x.Model, x.Name)).Should().Equal((null, TrackRecordModel.AllModels),
            ("model-a", "model-a"), ("model-b", "model-b"));
        model.Lines[0].Right.Should().Be("1 of 1 (few)");
        model.Lines[0].Unusable.Should().Be("–");
        model.Lines[1].Right.Should().Be("–");
        model.Lines[1].MeanGain.Should().Be("–");
        model.Lines[1].ToolTip.Should().Be("None of the outlooks is scored yet.");
        model.Summary.Should().Be("2 outlooks of 2 models: 1 scored, 1 pending.");
    }

    [TestMethod]
    public void OutlooksAreListedTheNewestFirstAndByModel()
    {
        // Arrange
        VerdictRecord[] records =
        [
            Record(VerdictDirection.Down, -0.35, 97123.456, 95000, hoursLater: 1),
            Record(VerdictDirection.Up, 0.5, 0.000012345678, 0.000012, model: "model-b", hoursLater: 3),
            Record(VerdictDirection.Sideways, 0, 100, 101, hoursLater: 2),
        ];
        var model = new TrackRecordModel(records, [], Start.AddDays(3));

        // Act
        var all = model.GetOutlooks(null);
        var own = model.GetOutlooks("model-a");

        // Assert
        all.Select(x => x.Outlook).Should().Equal("up (+0.5)", "sideways (0)", "down (-0.35)");
        own.Should().Equal(all[1], all[2]);
        model.GetOutlooks("model-c").Should().BeEmpty();

        all[2].Should().Be(new OutlookLine(records[0].Id, Local(Start.AddHours(1)), "model-a", "BTCUSDT",
            "down (-0.35)", "1 day", Local(Start.AddHours(25)), "97123.5", "95000", "-2.19 %", "✔ right",
            VerdictResult.Right, "Question: Where is it going?"));
        all[2].IsRight.Should().BeTrue();
        all[2].IsWrong.Should().BeFalse();

        all[0].Price.Should().Be("0.0000123457");
        all[0].Result.Should().Be("✘ wrong");
        all[0].IsWrong.Should().BeTrue();

        // A "sideways" shows the move it was judged against.
        all[1].Result.Should().Be("✔ right");
        all[1].ToolTip.Should().Be("Question: Where is it going?\nBTCUSDT usually moved by 10.00 % in 1 day. " +
                                   "\"Sideways\" is right below half of that: 5.00 %.");
    }

    [TestMethod]
    public void OutlookThatIsNotScoredSaysWhy()
    {
        // Arrange: one whose time has not passed, one whose prices are missing, one without a measure for
        // "sideways" and one that can't be scored; the last one was asked nothing.
        VerdictRecord[] records =
        [
            Record(VerdictDirection.Up, 0.5, 100, null, hoursLater: 4),
            Record(VerdictDirection.Up, 0.5, null, null, hoursLater: 3),
            Record(VerdictDirection.Sideways, 0.1, 100, 101, usualMove: null, hoursLater: 2),
            Record(VerdictDirection.Up, 0.5, null, null, problem: "BTC is not traded on the exchange.",
                question: ""),
        ];

        // Act: the time of the second one has just passed.
        var lines = new TrackRecordModel(records, [], Start.AddHours(27)).GetOutlooks(null);

        // Assert
        lines.Select(x => x.Result).Should().Equal("pending", "waiting for prices", "not judged", "can't be scored");
        lines.Should().OnlyContain(x => !x.IsRight && !x.IsWrong);
        lines.Select(x => x.Change).Should().Equal("–", "–", "+1.00 %", "–");
        lines.Select(x => x.Price).Should().Equal("100", "–", "100", "–");
        lines[0].ToolTip.Should().Be("Question: Where is it going?\nIts time has not passed yet.");
        lines[1].ToolTip.Should().Be("Question: Where is it going?\nIts time has passed, but the prices could " +
                                     "not be fetched yet. It is tried again every quarter of an hour, and " +
                                     "when the view is opened.");
        lines[2].ToolTip.Should().Be("Question: Where is it going?\nBTCUSDT had too little history to say what it " +
                                     "usually moves in 1 day, so \"sideways\" can't be judged.");
        lines[3].ToolTip.Should().Be("BTC is not traded on the exchange.");

        // While the outlooks are being scored, the one whose time has passed is not waiting for anything.
        var scoring = new TrackRecordModel(records, [], Start.AddHours(27), isScoring: true).GetOutlooks(null);
        scoring.Select(x => x.Result).Should().Equal("pending", "being scored", "not judged", "can't be scored");
        scoring[1].ToolTip.Should().Be("Question: Where is it going?\nIts time has passed; the prices are being " +
                                       "fetched.");
        scoring[0].Should().Be(lines[0]);
    }
}
