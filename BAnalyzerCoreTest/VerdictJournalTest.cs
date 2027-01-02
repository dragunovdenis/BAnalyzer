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
/// Tests of <see cref="VerdictJournal"/>, <see cref="VerdictScorer"/> and <see cref="VerdictTrackRecord"/>:
/// the recording of the outlooks of the models and their scoring against the prices.
/// </summary>
[TestClass]
public class VerdictJournalTest
{
    private static readonly TimeGranularity Minute = new("1m", 60);
    private static readonly TimeGranularity Hour = new("1h", 3600);
    private static readonly TimeGranularity Day = new("1d", 86400);

    /// <summary>
    /// A moment of the test market.
    /// </summary>
    private static readonly DateTime Start = new(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc);

    /// <summary>
    /// Folder of the test files.
    /// </summary>
    private string _folder;

    /// <summary>
    /// The candles that were asked of the test exchange: the size and the first and last moment.
    /// </summary>
    private readonly List<(TimeGranularity Granularity, DateTime From, DateTime To)> _requests = new();

    [TestInitialize]
    public void Initialize() =>
        _folder = Path.Combine(Path.GetTempPath(), "BAnalyzerVerdictTest-" + Guid.NewGuid().ToString("N"));

    [TestCleanup]
    public void Cleanup()
    {
        if (Directory.Exists(_folder))
            Directory.Delete(_folder, recursive: true);
    }

    /// <summary>
    /// Path to the file of the test journal.
    /// </summary>
    private string FilePath => Path.Combine(_folder, "verdicts.xml");

    /// <summary>
    /// The price of the test market at the given moment: it swings within hours and drifts upwards over
    /// the days.
    /// </summary>
    private static double PriceAt(DateTime time)
    {
        var hours = (time - Start).TotalHours;
        return 100 * Math.Exp(0.0001 * hours) * (1 + 0.02 * Math.Sin(hours / 5));
    }

    /// <summary>
    /// Returns an exchange that has candles of the test market for the given pairs, from the given moment
    /// on (the listing of the coins).
    /// </summary>
    private StubToolClient CreateClient(DateTime listedFrom, params string[] symbols) =>
        new([], granularities: [Minute, Hour, Day])
        {
            Symbols = symbols,
            KLinesHandler = (symbol, granularity, from, to) =>
            {
                _requests.Add((granularity, from, to));

                if (!symbols.Contains(symbol))
                    return Task.FromResult<(IList<KLine>, bool)>((null, false));

                // The candles of the time, as the exchange client gives them: the one in which the time
                // begins is among them.
                var first = new DateTime(Math.Max(from.Ticks, listedFrom.Ticks) / granularity.Span.Ticks *
                                         granularity.Span.Ticks, DateTimeKind.Utc);
                var candles = new List<KLine>();

                for (var open = first; open <= to; open += granularity.Span)
                    candles.Add(new KLine
                    {
                        OpenTime = open, CloseTime = open + granularity.Span - TimeSpan.FromMilliseconds(1),
                        OpenPrice = PriceAt(open), ClosePrice = PriceAt(open + granularity.Span),
                        HighPrice = Math.Max(PriceAt(open), PriceAt(open + granularity.Span)),
                        LowPrice = Math.Min(PriceAt(open), PriceAt(open + granularity.Span)), Volume = 1,
                    });

                return Task.FromResult<(IList<KLine>, bool)>((candles, true));
            },
            PriceHandler = symbol => Task.FromResult<IPriceData>(symbols.Contains(symbol)
                ? new PriceData(PriceAt(Start), symbol, Start) : null),
        };

    /// <summary>
    /// Returns what <see cref="VerdictFormat"/> reads of the given verdict lines.
    /// </summary>
    private static VerdictReading Read(params string[] lines) => VerdictFormat.Read(string.Join("\n", lines));

    /// <summary>
    /// Returns a verdict line.
    /// </summary>
    private static string Line(string symbol, string direction, double confidence, string horizon) =>
        FormattableString.Invariant($"VERDICT: {symbol}; direction={direction}; confidence={confidence}; ") +
        $"horizon={horizon}";

    /// <summary>
    /// Returns a record of an outlook with the given prices.
    /// </summary>
    private static VerdictRecord Record(VerdictDirection direction, double confidence, double? price,
        double? priceAtEnd, double? usualMove = 0.1, string model = "model-a", string problem = null) => new()
    {
        Id = Guid.NewGuid(), Model = model, MadeUtc = Start, Question = "?", Symbol = "BTCUSDT",
        Direction = direction, Confidence = confidence, Horizon = TimeSpan.FromDays(1), HorizonText = "1 day",
        Price = price, PriceAtEnd = priceAtEnd, UsualMove = usualMove, Problem = problem,
    };

    #region The journal

    [TestMethod]
    public void VerdictsAndRefusedLinesAreRecordedAndSurviveSavingAndLoading()
    {
        // Arrange
        var journal = VerdictJournal.Load(FilePath, out var warning);
        warning.Should().BeNull();
        var reading = Read("Analysis.", Line("BTCUSDT", "down", -0.35, "7 days"),
            Line("ETHUSDT", "up", 0.5, "12 hours"), Line("SOLUSDT", "up", -0.8, "1 day"));

        // Act
        var added = journal.Add("model-a", Start, "  What is the outlook?  ", reading,
            new Dictionary<string, double> { ["BTCUSDT"] = 50000, ["XRPUSDT"] = 1 });
        journal.Save();
        var loaded = VerdictJournal.Load(FilePath, out warning);

        // Assert
        warning.Should().BeNull();
        added.Should().HaveCount(2);
        journal.Records.Should().Equal(added);
        loaded.Records.Should().Equal(added);
        loaded.Refused.Should().Equal(journal.Refused);

        var first = loaded.Records[0];
        first.Id.Should().NotBe(Guid.Empty).And.NotBe(loaded.Records[1].Id);
        first.Should().Be(new VerdictRecord
        {
            Id = first.Id, Model = "model-a", MadeUtc = Start, Question = "What is the outlook?",
            Symbol = "BTCUSDT", Direction = VerdictDirection.Down, Confidence = -0.35,
            Horizon = TimeSpan.FromDays(7), HorizonText = "7 days", Price = 50000,
        });
        first.MadeUtc.Kind.Should().Be(DateTimeKind.Utc);
        first.DueUtc.Should().Be(Start.AddDays(7));
        first.Verdict.Describe().Should().Be("BTCUSDT over 7 days: down, confidence -0.35");
        first.Result.Should().Be(VerdictResult.Pending);
        // A coin whose price is not among the given ones has none yet.
        loaded.Records[1].Price.Should().BeNull();

        loaded.Refused.Should().ContainSingle().Which.Should().Be(new RefusedVerdict("model-a", Start,
            Line("SOLUSDT", "up", -0.8, "1 day"),
            "It contradicts itself: the direction is up, and a confidence of -0.8 means down."));
    }

    [TestMethod]
    public void LongQuestionIsCutAndRecordsAreKeptInTheOrderOfTheirTime()
    {
        var journal = VerdictJournal.Load(FilePath, out _);
        var question = new string('q', VerdictJournal.MaxQuestionLength + 50);

        journal.Add("model-a", Start.AddHours(2), question, Read(Line("BTCUSDT", "up", 0.1, "1 day")), null);
        journal.Add("model-b", Start, null, Read(Line("ETHUSDT", "up", 0.1, "1 day")), null);

        journal.Records.Select(x => x.Model).Should().Equal("model-b", "model-a");
        journal.Records[0].Question.Should().BeEmpty();
        journal.Records[1].Question.Should().Be(new string('q', VerdictJournal.MaxQuestionLength) + "…");
        journal.Records.Should().OnlyContain(x => x.Price == null);
    }

    [TestMethod]
    public void RecordIsReplacedByTheOneWithItsIdentifier()
    {
        var journal = VerdictJournal.Load(FilePath, out _);
        var record = journal.Add("model-a", Start, "?", Read(Line("BTCUSDT", "up", 0.1, "1 day")), null)[0];

        journal.Update(record with { Price = 1, PriceAtEnd = 2 }).Should().BeTrue();
        journal.Update(record with { Id = Guid.NewGuid(), Price = 3 }).Should().BeFalse();

        journal.Records.Should().ContainSingle().Which.Should().Be(record with { Price = 1, PriceAtEnd = 2 });
    }

    [TestMethod]
    [DataRow("this is not a journal", DisplayName = "Not XML")]
    [DataRow("<VerdictJournal xmlns=\"BAnalyzer.Verdicts\"><Version>0</Version></VerdictJournal>",
        DisplayName = "No version")]
    [DataRow("<Other xmlns=\"BAnalyzer.Verdicts\"/>", DisplayName = "Another document")]
    public void FileThatCanNotBeReadIsSetAsideAndANewJournalIsStarted(string content)
    {
        // Arrange
        Directory.CreateDirectory(_folder);
        File.WriteAllText(FilePath, content);

        // Act
        var journal = VerdictJournal.Load(FilePath, out var warning);

        // Assert: the file is kept under another name, so that saving the new journal does not destroy it.
        journal.Records.Should().BeEmpty();
        warning.Should().StartWith("The journal of verdicts in ").And.Contain("A new journal has been started.");
        File.Exists(FilePath).Should().BeFalse();
        Directory.GetFiles(_folder, "verdicts.corrupt-*.xml").Should().ContainSingle()
            .Which.Should().Match(x => File.ReadAllText(x) == content);

        journal.Add("model-a", Start, "?", Read(Line("BTCUSDT", "up", 0.1, "1 day")), null);
        journal.Save();
        VerdictJournal.Load(FilePath, out warning).Records.Should().ContainSingle();
        warning.Should().BeNull();
    }

    [TestMethod]
    public void JournalCanBeSavedFromSeveralThreadsAtOnce()
    {
        // An answer is recorded while the outlooks of earlier answers are being scored.
        var journal = VerdictJournal.Load(FilePath, out _);

        Parallel.For(0, 40, i =>
        {
            journal.Add("model-" + i % 3, Start.AddMinutes(i), "?", Read(Line("BTCUSDT", "up", 0.1, "1 day")), null);
            journal.Save();
        });

        journal.Save();
        VerdictJournal.Load(FilePath, out var warning).Records.Should().HaveCount(40);
        warning.Should().BeNull();
    }

    #endregion

    #region The result of an outlook

    [TestMethod]
    [DataRow("Up", 100.0, 100.01, 0.1, "Right")]
    [DataRow("Up", 100.0, 100.0, 0.1, "Wrong", DisplayName = "Up: a price that has not moved is not higher")]
    [DataRow("Up", 100.0, 99.0, 0.1, "Wrong")]
    [DataRow("Down", 100.0, 99.99, 0.1, "Right")]
    [DataRow("Down", 100.0, 100.0, 0.1, "Wrong", DisplayName = "Down: a price that has not moved is not lower")]
    [DataRow("Down", 100.0, 101.0, 0.1, "Wrong")]
    [DataRow("Sideways", 100.0, 104.9, 0.1, "Right", DisplayName = "Sideways: less than half of the usual move")]
    [DataRow("Sideways", 100.0, 95.1, 0.1, "Right")]
    [DataRow("Sideways", 100.0, 105.0, 0.1, "Wrong", DisplayName = "Sideways: half of the usual move is a move")]
    [DataRow("Sideways", 100.0, 94.0, 0.1, "Wrong")]
    [DataRow("Sideways", 100.0, 100.0, 0.0, "Right", DisplayName = "Sideways: a coin that never moves, and did not")]
    [DataRow("Sideways", 100.0, 100.01, 0.0, "Wrong", DisplayName = "Sideways: a coin that never moves, and did")]
    public void OutlookIsJudgedByWhatThePriceDid(string direction, double price, double priceAtEnd, double usualMove,
        string result)
    {
        var record = Record(Enum.Parse<VerdictDirection>(direction), 0.1, price, priceAtEnd, usualMove);

        record.Result.Should().Be(Enum.Parse<VerdictResult>(result));
        record.Return.Should().BeApproximately(priceAtEnd / price - 1, 1e-12);
    }

    [TestMethod]
    public void OutlookWithoutPricesIsPendingAndOneWithAProblemCanNotBeScored()
    {
        Record(VerdictDirection.Up, 0.1, 100, null).Result.Should().Be(VerdictResult.Pending);
        Record(VerdictDirection.Up, 0.1, null, 101).Result.Should().Be(VerdictResult.Pending);
        Record(VerdictDirection.Up, 0.1, 0, 101).Result.Should().Be(VerdictResult.Pending);
        Record(VerdictDirection.Up, 0.1, 100, null).Return.Should().BeNull();

        // "Sideways" needs to know what is little for the coin; "up" and "down" do not.
        Record(VerdictDirection.Sideways, 0, 100, 101, usualMove: null).Result.Should().Be(VerdictResult.Unjudged);
        Record(VerdictDirection.Up, 0.1, 100, 101, usualMove: null).Result.Should().Be(VerdictResult.Right);
        // A price that has not moved at all has gone sideways by any measure.
        Record(VerdictDirection.Sideways, 0, 100, 100, usualMove: null).Result.Should().Be(VerdictResult.Right);

        Record(VerdictDirection.Up, 0.1, 100, 101, problem: "No.").Result.Should().Be(VerdictResult.Unscorable);
    }

    #endregion

    #region Recording and scoring

    [TestMethod]
    public async Task AnswerIsRecordedWithThePricesOfTheMomentAndSaved()
    {
        // Arrange: two outlooks for one coin, one for a coin the exchange has no price for, and a refused line.
        var asked = new List<string>();
        var client = new StubToolClient([])
        {
            PriceHandler = symbol =>
            {
                asked.Add(symbol);
                return symbol == "BTCUSDT"
                    ? Task.FromResult<IPriceData>(new PriceData(50000, symbol, Start))
                    : throw new InvalidOperationException("No connection.");
            },
        };
        var journal = VerdictJournal.Load(FilePath, out _);
        var reading = Read(Line("BTCUSDT", "down", -0.35, "7 days"), Line("BTCUSDT", "up", 0.2, "1 day"),
            Line("ETHUSDT", "up", 0.5, "12 hours"), Line("SOLUSDT", "up", 0.5, "soon"));

        // Act
        var records = await VerdictScorer.RecordAsync(journal, client, "model-a", Start, "Outlook?", reading);

        // Assert: a price is asked for once per coin; one that can't be fetched is left open.
        asked.Should().BeEquivalentTo("BTCUSDT", "ETHUSDT");
        records.Select(x => x.Price).Should().Equal(50000, 50000, null);
        var loaded = VerdictJournal.Load(FilePath, out _);
        loaded.Records.Should().Equal(records);
        loaded.Refused.Should().ContainSingle();
    }

    [TestMethod]
    public async Task AnswerWithoutAVerdictLineLeavesTheJournalAlone()
    {
        var journal = VerdictJournal.Load(FilePath, out _);

        var records = await VerdictScorer.RecordAsync(journal, new StubToolClient([]), "model-a", Start, "Spread?",
            VerdictFormat.Read("The spread is 0.01 USDT."));

        records.Should().BeEmpty();
        journal.Records.Should().BeEmpty();
        File.Exists(FilePath).Should().BeFalse();
    }

    [TestMethod]
    public async Task InstancesThatShareTheFileDoNotLoseWhatTheOtherOneHasRecorded()
    {
        // Arrange: both have loaded the same outlook; then the first one records another one and a refused line.
        var client = CreateClient(Start.AddDays(-400), "BTCUSDT");
        var first = VerdictJournal.Load(FilePath, out _);
        first.Add("model-a", Start, "?", Read(Line("BTCUSDT", "up", 0.4, "1 day")), null);
        first.Save();
        var second = VerdictJournal.Load(FilePath, out _);
        first.Add("model-b", Start.AddDays(1), "?", Read(Line("BTCUSDT", "up", 0.4, "7 days")), null);
        first.Add("model-b", Start.AddDays(1), "?", Read(Line("BTCUSDT", "higher?", 0.4, "1 day")), null);
        first.Save();

        // Act: the second one scores the outlook it knows, which saves its journal.
        await VerdictScorer.ScoreAsync(second, client, Start.AddDays(2), null, CancellationToken.None);

        // Assert
        second.Records.Select(x => (x.Model, x.PriceAtEnd != null)).Should()
            .Equal(("model-a", true), ("model-b", false));
        second.Refused.Should().ContainSingle();
        second.HasUnsavedChanges.Should().BeFalse();

        // The first one, where the outlook is not scored yet, does not undo it, and nothing is there twice.
        first.Add("model-c", Start.AddDays(3), "?", Read(Line("BTCUSDT", "up", 0.4, "7 days")), null);
        first.Save();
        first.Save();
        var loaded = VerdictJournal.Load(FilePath, out _);
        loaded.Records.Should().Equal(first.Records).And.HaveCount(3);
        loaded.Records[0].Should().Be(second.Records[0]);
        loaded.Refused.Should().Equal(second.Refused);
    }

    [TestMethod]
    public void RefreshingTakesOverWhatAnotherInstanceHasRecordedWithoutSaving()
    {
        // Arrange
        var first = VerdictJournal.Load(FilePath, out _);
        var second = VerdictJournal.Load(FilePath, out _);
        var record = first.Add("model-a", Start, "?", Read(Line("BTCUSDT", "up", 0.4, "1 day")), null).Single();
        first.Save();

        // Act, Assert: what has been taken over is in the file already.
        second.Refresh();
        second.Records.Should().Equal(record);
        second.HasUnsavedChanges.Should().BeFalse();

        // A change of its own remains one that is to be saved.
        second.Add("model-b", Start, "?", Read(Line("BTCUSDT", "up", 0.4, "1 day")), null);
        first.Update(record with { Price = 1, PriceAtEnd = 2 }).Should().BeTrue();
        first.Save();
        second.Refresh();
        second.Records.Should().HaveCount(2).And.Contain(x => x.PriceAtEnd == 2);
        second.HasUnsavedChanges.Should().BeTrue();
        VerdictJournal.Load(FilePath, out _).Records.Should().ContainSingle();

        // A round that began before the outlook was scored elsewhere does not undo it.
        second.Update(record with { Price = 1 }).Should().BeFalse();
        second.Records.Should().Contain(x => x.PriceAtEnd == 2);
    }

    [TestMethod]
    public void FileThatWasSpoiledMeanwhileIsSetAsideAndOneThatWasDeletedIsWrittenAgain()
    {
        var journal = VerdictJournal.Load(FilePath, out _);
        journal.Add("model-a", Start, "?", Read(Line("BTCUSDT", "up", 0.4, "1 day")), null);
        journal.Save();
        File.WriteAllText(FilePath, "not a journal");

        journal.Save();
        VerdictJournal.Load(FilePath, out var warning).Records.Should().Equal(journal.Records);
        warning.Should().BeNull();
        Directory.GetFiles(_folder, "*.corrupt-*").Should().ContainSingle().Which.Should()
            .Match(x => File.ReadAllText(x) == "not a journal");

        File.Delete(FilePath);
        journal.Save();
        VerdictJournal.Load(FilePath, out _).Records.Should().Equal(journal.Records);
    }

    [TestMethod]
    public void InstancesThatWriteAtTheSameTimeLoseNothing()
    {
        var journals = Enumerable.Range(0, 4).Select(_ => VerdictJournal.Load(FilePath, out var _)).ToArray();

        Parallel.For(0, journals.Length, i =>
        {
            for (var j = 0; j < 10; j++)
            {
                var reading = Read(Line("BTCUSDT", "up", 0.4, "1 day"));
                journals[i].Add($"model-{i}", Start.AddMinutes(j), "?", reading, null);
                journals[i].Save();

                // One that is started meanwhile does not take the file for a spoiled one.
                VerdictJournal.Load(FilePath, out var warning);
                warning.Should().BeNull();
            }
        });

        VerdictJournal.Load(FilePath, out _).Records.Should().HaveCount(40);
    }

    [TestMethod]
    public async Task OutlooksWhoseHorizonHasPassedAreScoredAgainstThePrices()
    {
        // Arrange: outlooks stated at different moments, one of them not due yet and one without its price.
        var client = CreateClient(Start.AddDays(-400), "BTCUSDT");
        var journal = VerdictJournal.Load(FilePath, out _);
        var made = Start.AddHours(7).AddSeconds(30);
        var due = journal.Add("model-a", made, "?", Read(Line("BTCUSDT", "up", 0.4, "12 hours")),
            new Dictionary<string, double> { ["BTCUSDT"] = 101 })[0];
        var unpriced = journal.Add("model-a", made.AddHours(1), "?", Read(Line("BTCUSDT", "sideways", 0, "3 days")),
            null)[0];
        var later = journal.Add("model-a", made, "?", Read(Line("BTCUSDT", "down", -0.4, "2 weeks")), null)[0];
        var now = made.AddDays(5);

        // Act
        var outcome = await VerdictScorer.ScoreAsync(journal, client, now, null, CancellationToken.None);

        // Assert
        outcome.Should().Be(new VerdictScoringOutcome(2, 0, 0, null));
        var records = VerdictJournal.Load(FilePath, out _).Records.ToDictionary(x => x.Id);
        records.Values.Should().BeEquivalentTo(journal.Records);

        // The price of a moment is the close of the last minute that had ended by then.
        static DateTime MinuteOf(DateTime time) => new(time.Ticks / TimeSpan.TicksPerMinute * TimeSpan.TicksPerMinute,
            DateTimeKind.Utc);
        records[due.Id].Price.Should().Be(101, "the price that was recorded is kept");
        records[due.Id].PriceAtEnd.Should().Be(PriceAt(MinuteOf(due.DueUtc)));
        records[unpriced.Id].Price.Should().Be(PriceAt(MinuteOf(unpriced.MadeUtc)));
        records[unpriced.Id].PriceAtEnd.Should().Be(PriceAt(MinuteOf(unpriced.DueUtc)));
        // The usual move is looked up for the "sideways", which is judged by it, and for nothing else.
        records[due.Id].UsualMove.Should().BeNull();
        records[due.Id].Result.Should().BeOneOf(VerdictResult.Right, VerdictResult.Wrong);
        records[unpriced.Id].UsualMove.Should().BeGreaterThan(0.001).And.BeLessThan(0.2);
        records[unpriced.Id].Result.Should().BeOneOf(VerdictResult.Right, VerdictResult.Wrong);
        _requests.Count(x => x.Granularity != Minute).Should().Be(1);
        records[later.Id].Should().Be(later, "its horizon has not passed");

        // Scoring again finds nothing to do, and asks the exchange nothing.
        _requests.Clear();
        (await VerdictScorer.ScoreAsync(journal, client, now, null, CancellationToken.None)).Should()
            .Be(new VerdictScoringOutcome(0, 0, 0, null));
        _requests.Should().BeEmpty();
    }

    [TestMethod]
    [DataRow(20, 0, 60, 20, 620, DisplayName = "Minutes: thirty horizons and one")]
    [DataRow(32, 0, 60, 32, 992, DisplayName = "The most minutes a horizon is made of")]
    [DataRow(33, 0, 3600, 1, 31, DisplayName = "Too many minutes, so hours")]
    [DataRow(30 * 60, 0, 3600, 30, 930, DisplayName = "Hours")]
    [DataRow(30 * 60, 1234, 3600, 30, 930, DisplayName = "Hours, from a moment within an hour")]
    [DataRow(10 * 1440, 0, 86400, 10, 310, DisplayName = "Ten days are 240 hours: too many, so days")]
    [DataRow(10 * 1440, 86399, 86400, 10, 310, DisplayName = "Days, from the last second of a day")]
    [DataRow(365 * 1440, 0, 86400, 365, 1000, DisplayName = "No candles are large enough: the largest ones")]
    public async Task UsualMoveIsTheMedianChangeOverTimesAsLongAsTheHorizon(int minutes, int secondsLater,
        int seconds, int perHorizon, int candles)
    {
        // Arrange: months are no size to measure with.
        var client = new StubToolClient([])
        {
            Granularities = [Day, new TimeGranularity("1M", 2592000), Minute, Hour],
            KLinesHandler = CreateClient(Start.AddDays(-2000), "BTCUSDT").KLinesHandler,
        };
        var granularity = TimeSpan.FromSeconds(seconds);
        var before = Start.AddSeconds(secondsLater);

        // Act
        var usual = await VerdictScorer.GetUsualMoveAsync(client, "BTCUSDT", before, TimeSpan.FromMinutes(minutes));

        // Assert: one candle more is asked for than is used, because the first one that comes can be one
        // that began before the time. The median is that of the changes over the horizon among the last
        // candles that had closed by the moment.
        var request = _requests.Should().ContainSingle().Subject;
        request.Granularity.Span.Should().Be(granularity);
        request.To.Should().Be(before);
        request.From.Should().Be(before - granularity * (candles + 1));

        var closes = Enumerable.Range(0, candles).Select(x => PriceAt(Start - granularity * (candles - 1 - x)))
            .ToArray();
        var changes = Enumerable.Range(0, closes.Length - perHorizon)
            .Select(x => Math.Abs(closes[x + perHorizon] / closes[x] - 1)).OrderBy(x => x).ToArray();
        var median = changes.Length % 2 == 1 ? changes[changes.Length / 2]
            : (changes[changes.Length / 2 - 1] + changes[changes.Length / 2]) / 2;
        usual.Should().Be((true, median));
        median.Should().BeGreaterThan(0);
    }

    /// <summary>
    /// Returns an exchange with the candles of the test market up to the given moment, at which the trading
    /// of the coin ended or was halted. The candles within which that happened close at the last price,
    /// except for the daily one, which is missing: the exchange client leaves out the last day of a coin
    /// that was taken off the exchange, because it is cut short. And as the exchange client does, it
    /// answers that there is nothing if the latest part of a time that takes more than one request has
    /// nothing, whatever there is before that part.
    /// </summary>
    private StubToolClient CreateHaltedClient(DateTime tradedUntil, DateTime listedFrom)
    {
        var source = CreateClient(listedFrom, "BTCUSDT").KLinesHandler;

        return new StubToolClient([], granularities: [Day, Hour, Minute])
        {
            Symbols = ["BTCUSDT"],
            KLinesHandler = async (symbol, granularity, from, to) =>
            {
                var (candles, isFetched) = await source(symbol, granularity, from, to);
                var isCutShortLeftOut = granularity == Day;
                var firstRequestFrom = to - granularity.Span * 999;

                if (from < firstRequestFrom && tradedUntil <= firstRequestFrom)
                    return (null, isFetched);

                return (candles.Where(x => x.OpenTime < tradedUntil &&
                                           (!isCutShortLeftOut || x.OpenTime + granularity.Span <= tradedUntil))
                    .Select(x => x.OpenTime + granularity.Span <= tradedUntil ? x : new KLine
                    {
                        OpenTime = x.OpenTime, CloseTime = x.CloseTime, OpenPrice = x.OpenPrice,
                        ClosePrice = PriceAt(tradedUntil), HighPrice = x.HighPrice, LowPrice = x.LowPrice,
                        Volume = 1,
                    }).Reverse().ToList(), isFetched);
            },
        };
    }

    [TestMethod]
    public async Task PriceOfAMomentIsTheCloseOfTheLastCandleThatHadEndedByThen()
    {
        // Arrange: trading was halted for the last twenty minutes before the moment.
        var halt = Start.AddHours(3).AddMinutes(-20);
        var moment = Start.AddHours(3).AddSeconds(59);
        var client = CreateHaltedClient(halt, Start.AddDays(-1));

        // Act
        var halted = await VerdictScorer.GetPriceAtAsync(client, "BTCUSDT", moment);
        var requests = _requests.ToArray();
        var running = await VerdictScorer.GetPriceAtAsync(client, "BTCUSDT", Start.AddHours(2).AddSeconds(59));
        var atClose = await VerdictScorer.GetPriceAtAsync(client, "BTCUSDT", Start.AddHours(2));
        var before = await VerdictScorer.GetPriceAtAsync(client, "BTCUSDT", Start.AddDays(-200));

        // Assert: the smallest candles are asked for, of the hour before the moment, and nothing else.
        requests.Should().Equal((Minute, moment.AddHours(-1), moment));
        halted.Should().Be((true, PriceAt(halt)));
        // The minute that is still running has no close yet; the one that ends at the moment has.
        running.Should().Be((true, PriceAt(Start.AddHours(2))));
        atClose.Should().Be((true, PriceAt(Start.AddHours(2))));
        before.Should().Be((true, null), "the coin was not traded yet, which is known");
    }

    [TestMethod]
    [DataRow(90, 1, DisplayName = "Halted for an hour and a half: the price of the hours before")]
    [DataRow(70 * 60, 1, DisplayName = "Halted for seventy hours")]
    [DataRow(899 * 60, 1, DisplayName = "Halted for 899 hours: still within the first part of the hours")]
    [DataRow(901 * 60, 2, DisplayName = "Halted for 901 hours: the second part")]
    [DataRow(250 * 1440, 7, DisplayName = "Ended 250 days ago: the seventh part")]
    public async Task EndPriceOfACoinThatWasNotTradedJustBeforeIsItsLastPriceSinceTheOutlook(int minutesHalted,
        int hourlyRequests)
    {
        // Arrange: the moment is within a minute and an hour, so that candles of both sizes are still
        // forming then. The trading stopped within an hour as well.
        var made = Start.AddDays(-200);
        var moment = Start.AddDays(100).AddHours(7).AddMinutes(42).AddSeconds(30);
        var halt = moment.AddSeconds(-30).AddMinutes(-minutesHalted);
        var client = CreateHaltedClient(halt, Start.AddDays(-400));

        // Act
        var price = await VerdictScorer.GetPriceAtAsync(client, "BTCUSDT", moment, made);

        // Assert: the last price there was. The hours are only asked for when the minutes have nothing,
        // the latest ones first and in parts that take one request each, because the exchange client says
        // "nothing" of a longer time whose latest part is empty. Days are not asked for at all: the last
        // day of a coin that was taken off the exchange is not among them.
        price.Should().Be((true, PriceAt(halt)));
        var part = TimeSpan.FromHours(VerdictScorer.HourlyCandlesPerPart);
        _requests.Should().Equal(Enumerable.Range(0, hourlyRequests)
            .Select(x => (Hour, moment - part * (x + 1), moment - part * x))
            .Prepend((Minute, moment.AddHours(-1), moment)));
        VerdictScorer.HourlyCandlesPerPart.Should().BeLessThan(999);
    }

    [TestMethod]
    public async Task EndPriceIsNeverAPriceFromBeforeTheOutlook()
    {
        // Arrange: the trading stopped at the 12th minute of an hour.
        var halt = Start.AddHours(5).AddMinutes(12);
        var client = CreateHaltedClient(halt, Start.AddDays(-400));
        var moment = Start.AddDays(3).AddSeconds(30);

        // Act: outlooks stated an hour before the trading stopped, in the hour it stopped in, and after it.
        var before = await VerdictScorer.GetPriceAtAsync(client, "BTCUSDT", moment, halt.AddMinutes(-72));
        _requests.Clear();
        var within = await VerdictScorer.GetPriceAtAsync(client, "BTCUSDT", moment, halt.AddMinutes(-5));
        var requests = _requests.ToArray();
        var after = await VerdictScorer.GetPriceAtAsync(client, "BTCUSDT", moment, halt.AddMinutes(1));
        _requests.Clear();
        var recent = await VerdictScorer.GetPriceAtAsync(client, "BTCUSDT", moment, moment.AddMinutes(-20));

        // Assert: only a candle that began after the outlook counts, so that nothing that was traded
        // before it can be its end price.
        before.Should().Be((true, PriceAt(halt)));

        // The hourly candle that was forming when the outlook was stated does not count, so what was
        // traded in the rest of that hour is looked for among its minutes, at last.
        within.Should().Be((true, PriceAt(halt)));
        requests.Should().Equal((Minute, moment.AddHours(-1), moment), (Hour, halt.AddMinutes(-5), moment),
            (Minute, halt.AddMinutes(-5), halt.AddMinutes(55)));
        after.Should().Be((true, null));

        // The time of an outlook that is shorter than an hour is searched once.
        recent.Should().Be((true, null));
        _requests.Should().Equal((Minute, moment.AddMinutes(-20), moment));
    }

    [TestMethod]
    [DataRow(90, true, DisplayName = "Halted for an hour and a half: the price of the hours before")]
    [DataRow(59 * 60 + 30, true, DisplayName = "Halted for sixty hours, less half an hour")]
    [DataRow(70 * 60, false, DisplayName = "Halted for seventy hours: no price")]
    public async Task StartPriceThatWasNotRecordedIsTheLastPriceOfTheHoursBefore(int minutesHalted, bool isFound)
    {
        // Arrange
        var moment = Start.AddDays(100).AddHours(7).AddMinutes(42).AddSeconds(30);
        var halt = moment.AddSeconds(-30).AddMinutes(-minutesHalted);
        var client = CreateHaltedClient(halt, Start.AddDays(-400));

        // Act
        var price = await VerdictScorer.GetPriceAtAsync(client, "BTCUSDT", moment);

        // Assert
        price.Should().Be((true, isFound ? PriceAt(halt) : null));
        _requests.Should().Equal((Minute, moment.AddHours(-1), moment),
            (Hour, moment.AddHours(-VerdictScorer.PriceCandles), moment));
    }

    [TestMethod]
    public async Task PriceThatCanNotBeFetchedIsNotTakenForAPriceThatIsNotThere()
    {
        // Arrange: the minutes come and have nothing; the hours can't be fetched.
        var halted = CreateHaltedClient(Start.AddDays(-1), Start.AddDays(-400));
        var client = new StubToolClient([], granularities: [Minute, Hour, Day])
        {
            KLinesHandler = (symbol, granularity, from, to) =>
            {
                if (granularity != Hour)
                    return halted.KLinesHandler(symbol, granularity, from, to);

                _requests.Add((granularity, from, to));
                return Task.FromResult<(IList<KLine>, bool)>(([], false));
            },
        };

        // Act
        var price = await VerdictScorer.GetPriceAtAsync(client, "BTCUSDT", Start);

        // Assert: nothing is known, and the days are not asked for instead.
        price.Should().Be((false, null));
        _requests.Select(x => x.Granularity).Should().Equal(Minute, Hour);
    }

    [TestMethod]
    public async Task OutlookForACoinWhoseTradingEndedIsScoredByItsLastPriceOrNotAtAll()
    {
        // Arrange: the trading ended three days after the first outlook; the coin is still on the list of
        // the exchange, as a coin that was taken off is.
        var ended = Start.AddDays(3);
        var client = CreateHaltedClient(ended, Start.AddDays(-400));
        var journal = VerdictJournal.Load(FilePath, out _);
        var prices = new Dictionary<string, double> { ["BTCUSDT"] = 1000 };
        var week = journal.Add("model-a", Start, "?", Read(Line("BTCUSDT", "up", 0.4, "7 days")), prices)[0];
        var months = journal.Add("model-a", Start.AddDays(1), "?", Read(Line("BTCUSDT", "up", 0.4, "3 months")),
            prices)[0];
        var year = journal.Add("model-a", Start.AddDays(2), "?", Read(Line("BTCUSDT", "up", 0.4, "12 months")),
            prices)[0];
        var late = journal.Add("model-a", Start.AddDays(4), "?", Read(Line("BTCUSDT", "down", -0.4, "7 days")),
            prices)[0];
        var unpriced = journal.Add("model-a", Start.AddDays(100), "?",
            Read(Line("BTCUSDT", "down", -0.4, "7 days")), null)[0];

        // Act
        var outcome = await VerdictScorer.ScoreAsync(journal, client, Start.AddDays(400), null, CancellationToken.None);

        // Assert: nothing waits. The outlooks that were stated while the coin was traded end at its last
        // price, however long before their end that was, so that an "up" for a coin that was taken off is
        // not left out of the count.
        outcome.Should().Be(new VerdictScoringOutcome(3, 2, 0, null));
        var records = VerdictJournal.Load(FilePath, out _).Records.ToDictionary(x => x.Id);
        records[week.Id].Should().Be(week with { PriceAtEnd = PriceAt(ended) });
        records[week.Id].Result.Should().Be(VerdictResult.Wrong);
        records[months.Id].Should().Be(months with { PriceAtEnd = PriceAt(ended) });
        records[year.Id].Should().Be(year with { PriceAtEnd = PriceAt(ended) });

        // No time was asked for that takes the exchange more than one request.
        _requests.Should().OnlyContain(x => (x.To - x.From) / x.Granularity.Span <= 900);

        // An outlook that was stated when the trading had ended has no price of its own time, whatever
        // price was recorded with it.
        records[late.Id].Should().Be(late with
        {
            Problem = "BTCUSDT was not traded between the outlook and the end of its time.",
        });
        records[unpriced.Id].Should().Be(unpriced with
        {
            Problem = "BTCUSDT had no price when the outlook was stated: it was not traded in the days before.",
        });

        // None of them is tried again.
        _requests.Clear();
        (await VerdictScorer.ScoreAsync(journal, client, Start.AddDays(401), null, CancellationToken.None)).Should()
            .Be(new VerdictScoringOutcome(0, 0, 0, null));
        _requests.Should().BeEmpty();
    }

    [TestMethod]
    public async Task OutlookWhoseEndPriceCanNotBeFetchedWaitsAndKeepsThePriceItWasRecordedWith()
    {
        // Arrange: the commonest failure, the exchange does not answer when the view is opened.
        var market = CreateClient(Start.AddDays(-400), "BTCUSDT");
        var isDown = true;
        var client = new StubToolClient([], granularities: [Minute, Hour, Day])
        {
            Symbols = ["BTCUSDT"],
            KLinesHandler = (symbol, granularity, from, to) => isDown
                ? Task.FromResult<(IList<KLine>, bool)>(([], false))
                : market.KLinesHandler(symbol, granularity, from, to),
        };
        var journal = VerdictJournal.Load(FilePath, out _);
        var record = journal.Add("model-a", Start, "?", Read(Line("BTCUSDT", "up", 0.4, "1 day")),
            new Dictionary<string, double> { ["BTCUSDT"] = 90 })[0];

        // Act
        var outcome = await VerdictScorer.ScoreAsync(journal, client, Start.AddDays(2), null, CancellationToken.None);

        // Assert: it is neither scored nor given up, and nothing is written.
        outcome.Should().Be(new VerdictScoringOutcome(0, 0, 1, "The prices could not be fetched."));
        journal.Records.Should().ContainSingle().Which.Should().Be(record);
        File.Exists(FilePath).Should().BeFalse();

        // When the exchange answers again, it is scored.
        isDown = false;
        (await VerdictScorer.ScoreAsync(journal, client, Start.AddDays(2), null, CancellationToken.None)).Should()
            .Be(new VerdictScoringOutcome(1, 0, 0, null));
        journal.Records.Should().ContainSingle().Which.Should()
            .Be(record with { PriceAtEnd = PriceAt(Start.AddDays(1)) });
    }

    [TestMethod]
    public async Task FailuresThatAreNotInARowDoNotStopTheScoring()
    {
        // Arrange: the candles of one coin can't be fetched, those of the other one can; the outlooks
        // for the first one are two, one and two in a row.
        var market = CreateClient(Start.AddDays(-400), "BTCUSDT");
        var client = new StubToolClient([], granularities: [Minute, Hour, Day])
        {
            Symbols = ["BTCUSDT", "ETHUSDT"],
            KLinesHandler = market.KLinesHandler,
        };
        var journal = VerdictJournal.Load(FilePath, out _);
        string[] symbols = ["ETHUSDT", "ETHUSDT", "BTCUSDT", "ETHUSDT", "BTCUSDT", "ETHUSDT", "ETHUSDT"];

        for (var i = 0; i < symbols.Length; i++)
            journal.Add("model-a", Start.AddHours(i), "?", Read(Line(symbols[i], "up", 0.4, "1 day")), null);

        var messages = new List<string>();

        // Act
        var outcome = await VerdictScorer.ScoreAsync(journal, client, Start.AddDays(3),
            new SynchronousProgress(messages.Add), CancellationToken.None);

        // Assert: every outlook was tried, because a success begins the count anew.
        outcome.Should().Be(new VerdictScoringOutcome(2, 0, 5, "The prices could not be fetched."));
        messages.Should().HaveCount(symbols.Length);
    }

    [TestMethod]
    public async Task TimeTheExchangeHasNothingForIsKnownToHaveNoPrice()
    {
        // Arrange: the exchange client answers with success and without candles, as it does for a time
        // after the trading of a coin has ended.
        var client = new StubToolClient([], granularities: [Minute, Hour, Day])
        {
            KLinesHandler = (_, granularity, from, to) =>
            {
                _requests.Add((granularity, from, to));
                return Task.FromResult<(IList<KLine>, bool)>((null, true));
            },
        };

        // Act
        var price = await VerdictScorer.GetPriceAtAsync(client, "BTCUSDT", Start);
        var usual = await VerdictScorer.GetUsualMoveAsync(client, "BTCUSDT", Start, TimeSpan.FromDays(1));

        // Assert: the minutes and the hours were asked for before the price was given up.
        price.Should().Be((true, null));
        usual.Should().Be((true, null));
        _requests.Select(x => x.Granularity).Should().Equal(Minute, Hour, Hour);
    }

    [TestMethod]
    public async Task SidewaysWhoseUsualMoveCanNotBeFetchedWaitsInsteadOfStayingUnjudged()
    {
        // Arrange: the minutes, which give the prices, come; the larger candles of the usual move do not.
        var market = CreateClient(Start.AddDays(-400), "BTCUSDT");
        var isDown = true;
        var client = new StubToolClient([], granularities: [Minute, Hour, Day])
        {
            KLinesHandler = (symbol, granularity, from, to) => granularity != Minute && isDown
                ? Task.FromResult<(IList<KLine>, bool)>(([], false))
                : market.KLinesHandler(symbol, granularity, from, to),
        };
        var journal = VerdictJournal.Load(FilePath, out _);
        var record = journal.Add("model-a", Start, "?", Read(Line("BTCUSDT", "sideways", 0, "3 days")), null)[0];
        var now = Start.AddDays(5);

        // Act
        var outcome = await VerdictScorer.ScoreAsync(journal, client, now, null, CancellationToken.None);

        // Assert: the outlook is not scored, so that it is tried again; its first price is kept.
        outcome.Should().Be(new VerdictScoringOutcome(0, 0, 1, "The prices could not be fetched."));
        var waiting = VerdictJournal.Load(FilePath, out _).Records.Should().ContainSingle().Subject;
        waiting.Should().Be(record with { Price = PriceAt(Start) });
        waiting.Result.Should().Be(VerdictResult.Pending);

        // When the exchange answers again, the outlook is scored and judged.
        isDown = false;
        (await VerdictScorer.ScoreAsync(journal, client, now, null, CancellationToken.None)).Should()
            .Be(new VerdictScoringOutcome(1, 0, 0, null));
        var scored = journal.Records.Should().ContainSingle().Subject;
        scored.UsualMove.Should().BeGreaterThan(0);
        scored.Result.Should().BeOneOf(VerdictResult.Right, VerdictResult.Wrong);
    }

    [TestMethod]
    public async Task OutlookForLessThanFiveMinutesIsNotScored()
    {
        // Arrange: times the reader refuses, as a journal of an earlier version can hold them, and the
        // shortest time it accepts.
        var client = CreateClient(Start.AddDays(-400), "BTCUSDT");
        var journal = VerdictJournal.Load(FilePath, out _);
        VerdictFormat.MinHorizon.Should().Be(TimeSpan.FromMinutes(5));

        foreach (var (model, seconds) in new[] { ("model-a", 36), ("model-b", 299), ("model-c", 300) })
        {
            var verdict = new Verdict("BTCUSDT", VerdictDirection.Up, 0.4, TimeSpan.FromSeconds(seconds), "a while");
            journal.Add(model, Start, "?", new VerdictReading("", [new VerdictLine("?", verdict, null)]), null);
        }

        // Act
        var outcome = await VerdictScorer.ScoreAsync(journal, client, Start.AddDays(1), null, CancellationToken.None);

        // Assert: the prices of whole minutes are too coarse for the first two.
        outcome.Should().Be(new VerdictScoringOutcome(1, 2, 0, null));
        journal.Records.Select(x => x.Problem).Should().Equal(
            "A time of less than 5 minutes is too short to be scored with the prices of whole minutes.",
            "A time of less than 5 minutes is too short to be scored with the prices of whole minutes.", null);
        journal.Records[2].Return.Should().NotBeNull();
    }

    [TestMethod]
    [DataRow(true, false, DisplayName = "The coins had a price when the outlooks were recorded")]
    [DataRow(false, true, DisplayName = "The coins are on the list of the exchange")]
    public async Task ScoringStopsWhenTheExchangeCanNotBeReached(bool isPriced, bool isListed)
    {
        // Arrange: five outlooks are due and no candles can be fetched.
        var client = new StubToolClient([], granularities: [Minute, Hour, Day])
        {
            Symbols = isListed ? ["BTCUSDT"] : null,
            KLinesHandler = (_, granularity, from, to) =>
            {
                _requests.Add((granularity, from, to));
                return Task.FromResult<(IList<KLine>, bool)>((null, false));
            },
        };
        var journal = VerdictJournal.Load(FilePath, out _);

        for (var i = 0; i < 5; i++)
            journal.Add("model-a", Start.AddHours(i), "?", Read(Line("BTCUSDT", "up", 0.4, "1 day")),
                isPriced ? new Dictionary<string, double> { ["BTCUSDT"] = 100 } : null);

        var messages = new List<string>();

        // Act
        var outcome = await VerdictScorer.ScoreAsync(journal, client, Start.AddDays(3),
            new SynchronousProgress(messages.Add), CancellationToken.None);

        // Assert: three outlooks are tried, the others wait with them.
        outcome.Should().Be(new VerdictScoringOutcome(0, 0, 5, "The prices could not be fetched."));
        messages.Should().HaveCount(VerdictScorer.MaxFailuresInARow);
        _requests.Should().HaveCount(VerdictScorer.MaxFailuresInARow);
    }

    [TestMethod]
    public async Task OutlooksForSomethingThatMayBeNoCoinDoNotStopTheScoring()
    {
        // Arrange: the oldest outlooks are for things a model took for coins, and the list of the
        // exchange, which would settle it, can't be fetched. The candles of the real coin come.
        var market = CreateClient(Start.AddDays(-400), "BTCUSDT");
        var client = new StubToolClient([], granularities: [Minute, Hour, Day])
        {
            KLinesHandler = market.KLinesHandler,
        };
        var journal = VerdictJournal.Load(FilePath, out _);
        string[] symbols = ["BTC", "ETH", "SOL", "XRP", "BTCUSDT", "BTCUSDT"];

        for (var i = 0; i < symbols.Length; i++)
            journal.Add("model-a", Start.AddHours(i), "?", Read(Line(symbols[i], "up", 0.4, "1 day")), null);

        // Act
        var outcome = await VerdictScorer.ScoreAsync(journal, client, Start.AddDays(3), null, CancellationToken.None);

        // Assert: what fails for a reason of its own says nothing about the exchange.
        outcome.Should().Be(new VerdictScoringOutcome(2, 0, 4, "The prices could not be fetched."));
    }

    [TestMethod]
    public async Task RequestGivenUpByTheExchangeClientIsAFailureAndNoCancellation()
    {
        // Arrange: the client gives up a request, as it does when it takes too long.
        var client = new StubToolClient([], granularities: [Minute, Hour, Day])
        {
            KLinesHandler = (_, _, _, _) => throw new TaskCanceledException("The request took too long."),
        };
        var journal = VerdictJournal.Load(FilePath, out _);
        journal.Add("model-a", Start, "?", Read(Line("BTCUSDT", "up", 0.4, "1 day")), null);

        // Act
        var outcome = await VerdictScorer.ScoreAsync(journal, client, Start.AddDays(3), null, CancellationToken.None);

        // Assert: the scoring was not cancelled, so it ends and says what has happened.
        outcome.Should().Be(new VerdictScoringOutcome(0, 0, 1, "The request took too long."));
    }

    [TestMethod]
    public async Task CoinWithTooLittleHistoryHasNoUsualMoveAndItsSidewaysIsNotJudged()
    {
        // Arrange: the coin was listed 25 hours before the outlooks; a horizon of six hours gives 19 changes.
        var client = CreateClient(Start.AddHours(-25), "NEWUSDT");
        var journal = VerdictJournal.Load(FilePath, out _);
        journal.Add("model-a", Start, "?", Read(Line("NEWUSDT", "sideways", 0, "6 hours"),
            Line("NEWUSDT", "sideways", 0.1, "5 hours")), null);
        journal.Add("model-b", Start.AddSeconds(1), "?", Read(Line("NEWUSDT", "up", 0.3, "6 hours")), null);

        // Act
        var outcome = await VerdictScorer.ScoreAsync(journal, client, Start.AddDays(1), null, CancellationToken.None);

        // Assert: twenty changes are enough, nineteen are not; "up" is judged all the same.
        outcome.Scored.Should().Be(3);
        journal.Records.Select(x => x.UsualMove != null).Should().Equal(false, true, false);
        journal.Records[0].Result.Should().Be(VerdictResult.Unjudged);
        journal.Records[1].Result.Should().BeOneOf(VerdictResult.Right, VerdictResult.Wrong);
        journal.Records[2].Result.Should().BeOneOf(VerdictResult.Right, VerdictResult.Wrong);
    }

    [TestMethod]
    public async Task OutlookForACoinTheExchangeDoesNotHaveCanNotBeScored()
    {
        // Arrange: "BTC" reads as a pair, and is none.
        var client = CreateClient(Start.AddDays(-400), "BTCUSDT");
        var journal = VerdictJournal.Load(FilePath, out _);
        journal.Add("model-a", Start, "?", Read(Line("BTC", "up", 0.4, "1 day"), Line("BTCUSDT", "up", 0.4, "1 day")),
            null);

        // Act
        var outcome = await VerdictScorer.ScoreAsync(journal, client, Start.AddDays(2), null, CancellationToken.None);

        // Assert
        outcome.Should().Be(new VerdictScoringOutcome(1, 1, 0, null));
        var record = VerdictJournal.Load(FilePath, out _).Records.Single(x => x.Symbol == "BTC");
        record.Problem.Should().Be("BTC is not traded on the exchange.");
        record.Result.Should().Be(VerdictResult.Unscorable);

        // It is not tried again.
        _requests.Clear();
        (await VerdictScorer.ScoreAsync(journal, client, Start.AddDays(3), null, CancellationToken.None)).Should()
            .Be(new VerdictScoringOutcome(0, 0, 0, null));
        _requests.Should().BeEmpty();
    }

    [TestMethod]
    [DataRow(false, DisplayName = "The exchange answers with a failure")]
    [DataRow(true, DisplayName = "The exchange can't be reached")]
    public async Task OutlookWhosePricesCanNotBeFetchedWaitsForTheNextTime(bool throws)
    {
        // Arrange: neither the candles nor the list of pairs can be had.
        var client = new StubToolClient([], granularities: [Minute, Hour, Day])
        {
            KLinesHandler = (_, _, _, _) => throws
                ? throw new InvalidOperationException("No connection.")
                : Task.FromResult<(IList<KLine>, bool)>((null, false)),
        };
        var journal = VerdictJournal.Load(FilePath, out _);
        var record = journal.Add("model-a", Start, "?", Read(Line("BTCUSDT", "up", 0.4, "1 day")), null)[0];

        // Act
        var outcome = await VerdictScorer.ScoreAsync(journal, client, Start.AddDays(2), null, CancellationToken.None);

        // Assert: nothing is decided about the outlook, and nothing is written.
        outcome.Should().Be(new VerdictScoringOutcome(0, 0, 1,
            throws ? "No connection." : "The prices could not be fetched."));
        journal.Records.Should().ContainSingle().Which.Should().Be(record);
        File.Exists(FilePath).Should().BeFalse();
    }

    [TestMethod]
    public async Task ScoringTellsHowFarItIsAndKeepsWhatItHasDoneWhenItIsCancelled()
    {
        // Arrange: the scoring is cancelled while it is at its first outlook.
        var client = CreateClient(Start.AddDays(-400), "BTCUSDT");
        var journal = VerdictJournal.Load(FilePath, out _);
        journal.Add("model-a", Start, "?", Read(Line("BTCUSDT", "up", 0.4, "1 day")), null);
        journal.Add("model-a", Start.AddHours(1), "?", Read(Line("BTCUSDT", "down", -0.4, "1 day")), null);
        using var cancellation = new CancellationTokenSource();
        var messages = new List<string>();
        var progress = new SynchronousProgress(x =>
        {
            messages.Add(x);

            cancellation.Cancel();
        });

        // Act
        var scoring = () => VerdictScorer.ScoreAsync(journal, client, Start.AddDays(3), progress, cancellation.Token);

        // Assert
        await scoring.Should().ThrowAsync<OperationCanceledException>();
        messages.Should().Equal("Scoring the outlooks: 1 of 2…");
        VerdictJournal.Load(FilePath, out _).Records.Select(x => x.Result == VerdictResult.Pending).Should()
            .Equal(false, true);
    }

    /// <summary>
    /// A progress that calls its handler at once, on the thread that reports.
    /// </summary>
    private sealed class SynchronousProgress(Action<string> handler) : IProgress<string>
    {
        public void Report(string value) => handler(value);
    }

    #endregion

    #region The track record

    [TestMethod]
    public void TrackRecordCountsWhatTheOutlooksOfEachModelWereWorth()
    {
        // Arrange: the outlooks of two models, and refused lines of one of them and of a third one.
        VerdictRecord[] records =
        [
            Record(VerdictDirection.Up, 0.5, 100, 110),                         // right, strong, the price rose
            Record(VerdictDirection.Up, 0.3, 100, 90),                          // wrong, weak, the price fell
            Record(VerdictDirection.Down, -0.31, 100, 95),                      // right, strong, the price fell
            Record(VerdictDirection.Down, -0.1, 100, 104),                      // wrong, weak, the price rose
            Record(VerdictDirection.Up, 0.1, 100, 100),                         // wrong, weak, no change
            Record(VerdictDirection.Sideways, 0, 100, 101),                     // right
            Record(VerdictDirection.Sideways, 0.1, 100, 120),                   // wrong
            Record(VerdictDirection.Sideways, 0, 100, 101, usualMove: null),    // can't be judged
            Record(VerdictDirection.Up, 0.5, 100, null),                        // pending
            Record(VerdictDirection.Up, 0.5, null, null, problem: "No."),       // can't be scored
            Record(VerdictDirection.Up, 0.9, 100, 102, model: "Model-B"),       // right, strong, the price rose
        ];
        RefusedVerdict[] refused =
        [
            new("model-a", Start, "VERDICT: x", "No."), new("model-a", Start, "VERDICT: y", "No."),
            new("model-c", Start, "VERDICT: z", "No."),
        ];

        // Act
        var track = VerdictTrackRecord.Create(records, refused);

        // Assert: all together first, then the models by their names.
        track.Select(x => x.Model).Should().Equal(null, "model-a", "Model-B", "model-c");
        track[1].Should().Be(new VerdictTrackRecord("model-a", Verdicts: 10, Pending: 1, Unscorable: 1, Committed: 5,
            CommittedRight: 2, AlwaysUpRight: 2, Sideways: 3, SidewaysJudged: 2, SidewaysRight: 1, Weak: 3,
            WeakRight: 0, Strong: 2, StrongRight: 2, MeanFollowedReturn: track[1].MeanFollowedReturn,
            MeanReturn: track[1].MeanReturn, Refused: 2));
        track[1].MeanFollowedReturn.Should().BeApproximately((0.10 - 0.10 + 0.05 - 0.04) / 5, 1e-12);
        track[1].MeanReturn.Should().BeApproximately((0.10 - 0.10 - 0.05 + 0.04) / 5, 1e-12);
        track[2].Should().Be(new VerdictTrackRecord("Model-B", 1, 0, 0, 1, 1, 1, 0, 0, 0, 0, 0, 1, 1,
            track[2].MeanFollowedReturn, track[2].MeanReturn, 0));
        track[2].MeanFollowedReturn.Should().BeApproximately(0.02, 1e-12);
        track[3].Should().Be(new VerdictTrackRecord("model-c", 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, null, null, 1));
        track[0].Should().Be(track[0] with
        {
            Verdicts = 11, Pending = 1, Unscorable = 1, Committed = 6, CommittedRight = 3, AlwaysUpRight = 3,
            Sideways = 3, SidewaysJudged = 2, SidewaysRight = 1, Weak = 3, WeakRight = 0, Strong = 3, StrongRight = 3,
            Refused = 3,
        });
    }

    [TestMethod]
    public void TrackRecordOfAnEmptyJournalIsThatOfNothing()
    {
        var track = VerdictTrackRecord.Create([], []);

        track.Should().ContainSingle().Which.Should()
            .Be(new VerdictTrackRecord(null, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, null, null, 0));
    }

    #endregion
}
