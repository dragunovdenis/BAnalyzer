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

using System.Runtime.CompilerServices;
using BAnalyzerCore.DataStructures;
using BAnalyzerCore.Ollama;
using BAnalyzerCore.Utils;
using FluentAssertions;

namespace BAnalyzerCoreTest;

/// <summary>
/// Tests of the regular run of outlooks: <see cref="OutlookPlan"/>, <see cref="OutlookSchedule"/>,
/// <see cref="OutlookRunGate"/> and <see cref="OutlookRunner"/>.
/// </summary>
[TestClass]
public class OutlookRunnerTest
{
    /// <summary>
    /// A time zone without a change of the clock, three hours ahead of UTC.
    /// </summary>
    private static readonly TimeZoneInfo Zone =
        TimeZoneInfo.CreateCustomTimeZone("Test", TimeSpan.FromHours(3), "Test", "Test");

    /// <summary>
    /// The moment of the tests: 10:00 local time.
    /// </summary>
    private static readonly DateTime Now = new(2026, 6, 2, 7, 0, 0, DateTimeKind.Utc);

    /// <summary>
    /// The day of the tests.
    /// </summary>
    private static readonly DateTime Today = new(2026, 6, 2);

    /// <summary>
    /// Folder of the test files.
    /// </summary>
    private string _folder;

    [TestInitialize]
    public void Initialize() =>
        _folder = Path.Combine(Path.GetTempPath(), "BAnalyzerOutlookTest-" + Guid.NewGuid().ToString("N"));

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
    /// A clock that shows the moment of the tests in the time zone of the tests.
    /// </summary>
    private sealed class Clock : TimeProvider
    {
        public DateTime Time { get; set; } = Now;
        public override DateTimeOffset GetUtcNow() => new(Time, TimeSpan.Zero);
        public override TimeZoneInfo LocalTimeZone => Zone;
    }

    /// <summary>
    /// A service whose models give prepared answers.
    /// </summary>
    private sealed class StubOllama : IOllamaClient
    {
        /// <summary>
        /// The names of the models that can be used by the helper.
        /// </summary>
        public List<string> Models { get; init; } = ["model-a", "model-b"];

        public bool IsAvailable { get; set; } = true;

        /// <summary>
        /// The models the service does not tell the abilities of.
        /// </summary>
        public HashSet<string> Undescribed { get; } = [];

        /// <summary>
        /// Gives the answer of a model to a question; it can throw, and "null" is an answer that never comes.
        /// </summary>
        public Func<string, string, string> Answer { get; init; } = (_, question) => AnswerAll(question);

        /// <summary>
        /// The models and questions that were asked, and the number of messages of each conversation.
        /// </summary>
        public List<(string Model, string Question, int Messages)> Asked { get; } = [];

        /// <summary>
        /// The sizes of the context window the questions were asked with.
        /// </summary>
        public List<int?> ContextWindows { get; } = [];

        public Task<ModelsResult> TryGetModelsAsync(CancellationToken ct) => Task.FromResult(IsAvailable
            ? new ModelsResult(true, Models.Select(x => new ModelInfo(x, null, null, null, 32768,
                Undescribed.Contains(x) ? null : Caps(x))).ToList(), null)
            : new ModelsResult(false, [], "No connection."));

        /// <summary>
        /// Every model can use tools and think, except for one that only hears.
        /// </summary>
        private static ModelCaps? Caps(string model) => model == "voice"
            ? new ModelCaps(32768, Thinking: false, Completion: true, Vision: false, Tools: false, Audio: true)
            : new ModelCaps(32768, Thinking: true, Completion: true, Vision: false, Tools: true);

        public Task<ModelCaps?> GetModelCapsAsync(string model, CancellationToken ct) => Task.FromResult(Caps(model));

        public async IAsyncEnumerable<ChatChunk> ChatStreamAsync(string model, IReadOnlyList<ChatMessage> history,
            IReadOnlyList<ToolDefinition> tools, ChatRequestOptions options,
            [EnumeratorCancellation] CancellationToken ct)
        {
            Asked.Add((model, history[^1].Content, history.Count));
            ContextWindows.Add(options.ContextWindow);
            var answer = Answer(model, history[^1].Content);

            if (answer == null)
                await Task.Delay(Timeout.Infinite, ct);

            yield return new ChatChunk(answer, null, null);
        }

        public Task<TranscriptionResult> TranscribeAsync(string model, byte[] wavAudio, CancellationToken ct) =>
            throw new NotSupportedException();

        public Task<RunningModelsResult> GetRunningModelsAsync(CancellationToken ct) =>
            Task.FromResult(new RunningModelsResult(true, [], null));

        public void Dispose() { }
    }

    /// <summary>
    /// Tools the models can be offered and do not use.
    /// </summary>
    private sealed class StubTools : IToolExecutor
    {
        public IReadOnlyList<ToolDefinition> GetToolDefinitions() =>
            [new ToolDefinition("get_something", "Something.", [])];

        public Task<ToolCallResult> ExecuteAsync(ToolCall call, ToolBudget budget, CancellationToken ct) =>
            throw new NotSupportedException();
    }

    /// <summary>
    /// Returns an answer with an outlook for everything the given question asks for.
    /// </summary>
    private static string AnswerAll(string question)
    {
        var symbol = question.Split(' ').Single(x => x.EndsWith("USDT"));
        return "Analysis.\n" + string.Join("\n", question.TrimEnd('?').Split("over the next ").Skip(1)
            .Select(x => x.Replace(" and ", "").Replace(",", "").Trim())
            .Select(x => $"VERDICT: {symbol}; direction=up; confidence=0.3; horizon={x}"));
    }

    /// <summary>
    /// Returns a plan for the given models and coins over 24 hours and 7 days.
    /// </summary>
    private static OutlookPlan Plan(string[] models = null, string coins = "BTCUSDT, ETHUSDT") =>
        OutlookPlan.TryCreate(models ?? ["model-a", "model-b"], coins, "24 hours, 7 days", null, out _);

    /// <summary>
    /// Returns an exchange on which every coin costs 100.
    /// </summary>
    private static StubToolClient Exchange() => new([])
    {
        PriceHandler = x => Task.FromResult<IPriceData>(new PriceData(100, x, Now)),
    };

    /// <summary>
    /// Returns a runner.
    /// </summary>
    private static OutlookRunner Runner(StubOllama ollama, VerdictJournal journal, Clock clock = null,
        TimeSpan? timeout = null, OutlookRunGate gate = null) => new(ollama,
        () => new AiAgent(ollama, new StubTools(), "System."), journal, Exchange(), gate ?? new OutlookRunGate(),
        clock ?? new Clock()) { AnswerTimeout = timeout ?? TimeSpan.FromMinutes(10) };

    #region The plan and the settings

    [TestMethod]
    public void PlanIsReadFromWhatTheUserHasEntered()
    {
        var plan = OutlookPlan.TryCreate(["b", "a", "b", " "], " btc, ETHUSDT;btcusdt ,",
            "24 hours, 1 week; 1 day, 30min, 1 year; 12 months", ["BTCUSDT", "ETHUSDT"], out var problem);

        problem.Should().BeNull();
        plan.Models.Should().Equal("b", "a");
        // "BTC" is the coin that is traded for USDT; what is named twice is asked once.
        plan.Symbols.Should().Equal("BTCUSDT", "ETHUSDT");
        plan.Horizons.Should().Equal(new OutlookHorizon(TimeSpan.FromDays(1), "24 hours"),
            new OutlookHorizon(TimeSpan.FromDays(7), "1 week"),
            new OutlookHorizon(TimeSpan.FromMinutes(30), "30 minutes"),
            new OutlookHorizon(TimeSpan.FromDays(365), "1 year"));
    }

    [TestMethod]
    [DataRow(365, 360, true, DisplayName = "A year and twelve months")]
    [DataRow(360, 366, true, DisplayName = "Twelve months and the days of a leap year")]
    [DataRow(30, 31, false, DisplayName = "A month and 31 days")]
    [DataRow(30, 28, false, DisplayName = "A month and four weeks")]
    [DataRow(7, 7, true, DisplayName = "A week")]
    [DataRow(7, 8, false, DisplayName = "A week and a day")]
    public void HorizonIsTheSameIfModelsUseEitherWordForIt(int asked, int stated, bool expected) =>
        new OutlookHorizon(TimeSpan.FromDays(asked), "?").Matches(TimeSpan.FromDays(stated)).Should().Be(expected);

    [TestMethod]
    [DataRow("", "BTC", "1 day", "Choose at least one model.")]
    [DataRow("a", " , ", "1 day", "Enter at least one coin.")]
    [DataRow("a", "BTC, NOSUCH", "1 day", "\"NOSUCH\" is not traded on Binance.")]
    [DataRow("a", "BTC", "", "Enter at least one horizon.")]
    [DataRow("a", "BTC", "1 day, 2 minutes",
        "\"2 minutes\" is not a horizon from 5 minutes to a year, such as 30 minutes, 24 hours, 7 days or 1 month.")]
    [DataRow("a", "BTC", "1 day, 2 days, 3 days, 4 days, 5 days", "Enter 4 horizons at most.")]
    public void PlanSaysWhatIsWrongWithWhatTheUserHasEntered(string model, string coins, string horizons,
        string expected)
    {
        OutlookPlan.TryCreate([model], coins, horizons, ["BTCUSDT"], out var problem).Should().BeNull();
        problem.Should().Be(expected);
    }

    [TestMethod]
    public void NumberOfCoinsIsLimited()
    {
        string Coins(int count) => string.Join(",", Enumerable.Range(1, count).Select(x => $"C{x}USDT"));

        OutlookPlan.TryCreate(["a"], Coins(20), "1 day", null, out _).Symbols.Should().HaveCount(20);
        OutlookPlan.TryCreate(["a"], Coins(21), "1 day", null, out var problem).Should().BeNull();
        problem.Should().Be("Enter 20 coins at most.");
    }

    [TestMethod]
    public void DefaultSettingsAskAboutThreeCoinsOverTwoHorizonsAndDoNotStartByThemselves()
    {
        var settings = new OutlookRunSettings { Models = ["a"] };

        var plan = OutlookPlan.TryCreate(settings, out _);

        plan.Symbols.Should().Equal("BTCUSDT", "ETHUSDT", "SOLUSDT");
        plan.Horizons.Select(x => x.Text).Should().Equal("24 hours", "7 days");
        settings.IsDaily.Should().BeFalse();
        new OutlookSchedule(settings, new Clock()).IsDue.Should().BeFalse();
        OutlookPlan.TryCreate(new OutlookRunSettings(), out var problem).Should().BeNull();
        problem.Should().Be("Choose at least one model.");
    }

    [TestMethod]
    public void SettingsSurviveSavingAndLoading()
    {
        var settings = new OutlookRunSettings
        {
            Models = ["a", "b"], Coins = ["XRPUSDT"], Horizons = ["30 minutes"], IsDaily = true, DailyHour = 0,
            LastDailyRun = new DateTime(2026, 6, 1),
        };

        var loaded = DataContractSerializationUtils.Deserialize<OutlookRunSettings>(
            DataContractSerializationUtils.Serialize(settings));

        loaded.Should().BeEquivalentTo(settings);
    }

    [TestMethod]
    [DataRow(1, "What is your outlook for BTCUSDT over the next 1 day?")]
    [DataRow(2, "What is your outlook for BTCUSDT over the next 1 day and over the next 2 days?")]
    [DataRow(3, "What is your outlook for BTCUSDT over the next 1 day, over the next 2 days and over the next 3 days?")]
    public void QuestionNamesTheCoinAndEveryHorizon(int count, string expected) =>
        new OutlookQuestion("a", "BTCUSDT", Enumerable.Range(1, count)
            .Select(x => new OutlookHorizon(TimeSpan.FromDays(x), x == 1 ? "1 day" : $"{x} days")).ToArray())
            .Text.Should().Be(expected);

    #endregion

    #region The schedule

    /// <summary>
    /// Returns a clock that shows the given local time on the given day of June.
    /// </summary>
    private static Clock At(int day, int hour, int minute) => new() { Time = Utc(day, hour, minute) };

    /// <summary>
    /// Returns the given local time on the given day of June as UTC.
    /// </summary>
    private static DateTime Utc(int day, int hour, int minute) =>
        new DateTime(2026, 6, day, hour, minute, 0, DateTimeKind.Utc) - Zone.BaseUtcOffset;

    /// <summary>
    /// Returns settings with the daily run switched on from the given hour on.
    /// </summary>
    private static OutlookRunSettings Daily(int hour = 9) => new() { Models = ["a"], IsDaily = true, DailyHour = hour };

    [TestMethod]
    [DataRow(true, 9, 8, 59, null, false, DisplayName = "Before its hour")]
    [DataRow(true, 9, 9, 0, null, true, DisplayName = "At its hour, for the first time")]
    [DataRow(true, 9, 23, 59, 1, true, DisplayName = "Later, last done yesterday")]
    [DataRow(true, 9, 12, 0, 2, false, DisplayName = "Done today")]
    [DataRow(true, 0, 0, 0, 1, true, DisplayName = "At midnight")]
    [DataRow(false, 9, 12, 0, 1, false, DisplayName = "Switched off")]
    public void DailyRunIsDueOnceADayFromItsHourOn(bool isDaily, int dailyHour, int hour, int minute, int? lastDay,
        bool expected)
    {
        var settings = Daily(dailyHour);
        settings.IsDaily = isDaily;
        settings.LastDailyRun = lastDay is { } day ? new DateTime(2026, 6, day) : null;
        var schedule = new OutlookSchedule(settings, At(2, hour, minute));

        schedule.IsDue.Should().Be(expected);
        schedule.Today.Should().Be(Today);
        settings.Models = [];
        schedule.IsDue.Should().BeFalse("there is nobody to ask");
    }

    [TestMethod]
    public void FinishedRunIsDoneForItsDayAndNoOther()
    {
        // A run that begins at 23:50 and ends after midnight belongs to the day it was started on.
        var settings = Daily();
        var clock = At(2, 23, 50);
        var schedule = new OutlookSchedule(settings, clock);
        var day = schedule.Today;
        clock.Time = Utc(3, 0, 40);

        schedule.OnEnded(day, isFinished: true);

        settings.LastDailyRun.Should().Be(Today).And.Subject!.Value.Kind.Should().Be(DateTimeKind.Unspecified);
        schedule.IsDue.Should().BeFalse("its hour has not come");
        clock.Time = Utc(3, 9, 0);
        schedule.IsDue.Should().BeTrue();

        // The end of an older run does not take the present day back.
        settings.LastDailyRun = new DateTime(2026, 6, 3);
        schedule.OnEnded(Today, isFinished: true);
        settings.LastDailyRun.Should().Be(new DateTime(2026, 6, 3));
    }

    [TestMethod]
    public void RunBeforeTheHourDoesNotStandInForTheDailyRun()
    {
        var settings = Daily();
        var clock = At(2, 7, 0);
        var schedule = new OutlookSchedule(settings, clock);

        schedule.OnEnded(Today, isFinished: true);

        clock.Time = Utc(2, 9, 0);
        schedule.IsDue.Should().BeTrue();
    }

    [TestMethod]
    public void RunThatCouldNotBeFinishedIsTriedAgainAQuarterOfAnHourAfterItsEnd()
    {
        // The run has begun at 10:00 and ends at 11:00.
        var settings = Daily();
        var clock = At(2, 11, 0);
        var schedule = new OutlookSchedule(settings, clock);

        schedule.OnEnded(Today, isFinished: false);

        settings.LastDailyRun.Should().BeNull();
        clock.Time = Utc(2, 11, 14);
        schedule.IsDue.Should().BeFalse();
        clock.Time = Utc(2, 11, 15);
        schedule.IsDue.Should().BeTrue();
    }

    [TestMethod]
    [DataRow(9, 2, 10, 0, 2, DisplayName = "During the day")]
    [DataRow(9, 2, 7, 0, 2, DisplayName = "Before the hour: the daily run does not take it up")]
    [DataRow(9, 3, 0, 10, 2, DisplayName = "After midnight: the run of the new day is not touched")]
    [DataRow(0, 3, 0, 10, 3, DisplayName = "After midnight, if the run of the new day would start at once")]
    public void RunTheUserHasStoppedIsNotTakenUpAgain(int dailyHour, int day, int hour, int minute, int doneDay)
    {
        var settings = Daily(dailyHour);
        var schedule = new OutlookSchedule(settings, At(day, hour, minute));

        schedule.OnStopped(Today);

        settings.LastDailyRun.Should().Be(new DateTime(2026, 6, doneDay));
        schedule.IsDue.Should().BeFalse();
    }

    #endregion

    #region The run

    [TestMethod]
    public async Task EveryModelIsAskedTheSameAndItsOutlooksAreRecorded()
    {
        // Arrange
        var ollama = new StubOllama();
        var journal = VerdictJournal.Load(FilePath, out _);
        var progress = new List<OutlookRunProgress>();

        // Act
        var result = await Runner(ollama, journal).RunAsync(Plan(), Today, true,
            x => new ChatRequestOptions(ContextWindow: x == "model-a" ? 8192 : 16384),
            new SynchronousProgress(progress.Add), CancellationToken.None);

        // Assert: the models one after the other, every question in a conversation of its own.
        const string btc = "What is your outlook for BTCUSDT over the next 24 hours and over the next 7 days?";
        const string eth = "What is your outlook for ETHUSDT over the next 24 hours and over the next 7 days?";
        ollama.Asked.Should().Equal(("model-a", btc, 2), ("model-a", eth, 2), ("model-b", btc, 2), ("model-b", eth, 2));
        ollama.ContextWindows.Should().Equal([8192, 8192, 16384, 16384], "each model has a size of its own");
        result.Should().BeEquivalentTo(new OutlookRunResult(OutlookRunEnd.Finished, 4, 4, 8, 0, []));
        result.Describe().Should().Be("Finished. Questions asked: 4 of 4. Outlooks recorded: 8.");
        progress.Select(x => (x.Number, x.Total, x.Question.Model, x.Question.Symbol)).Should().Equal(
            (1, 4, "model-a", "BTCUSDT"), (2, 4, "model-a", "ETHUSDT"), (3, 4, "model-b", "BTCUSDT"),
            (4, 4, "model-b", "ETHUSDT"));

        var records = VerdictJournal.Load(FilePath, out _).Records;
        records.Should().HaveCount(8).And.OnlyContain(x =>
            x.IsRegular && x.RegularDay == Today && x.Price == 100 && x.MadeUtc == Now);
        records.Select(x => (x.Model, x.Symbol, x.Horizon)).Should().OnlyHaveUniqueItems();
        records.Select(x => x.Question).Distinct().Should().BeEquivalentTo(btc, eth);
    }

    [TestMethod]
    public async Task WhatTheRunOfTheDayHasIsNotAskedAgain()
    {
        // Arrange: the run of today has one of the two horizons of Bitcoin. The other one is from the run of
        // yesterday, which went on past midnight, and the user has asked for it today as well.
        var journal = VerdictJournal.Load(FilePath, out _);
        VerdictReading Read(string horizon) =>
            VerdictFormat.Read($"VERDICT: BTCUSDT; direction=up; confidence=0.3; horizon={horizon}");
        journal.Add("model-a", Now, "?", Read("1 day"), null, Today);
        journal.Add("model-a", Now, "?", Read("7 days"), null, Today.AddDays(-1));
        journal.Add("model-a", Now, "?", Read("7 days"), null);
        journal.Add("model-b", Now, "?", Read("7 days"), null, Today);
        var ollama = new StubOllama();
        var plan = Plan(["model-a"]);
        var runner = Runner(ollama, journal);

        // Act
        var result = await runner.RunAsync(plan, Today, true, null, null, CancellationToken.None);
        var again = await runner.RunAsync(plan, Today, true, null, null, CancellationToken.None);
        var tomorrow = await runner.RunAsync(plan, Today.AddDays(1), true, null, null, CancellationToken.None);

        // Assert
        ollama.Asked.Select(x => x.Question).Take(2).Should().Equal(
            "What is your outlook for BTCUSDT over the next 7 days?",
            "What is your outlook for ETHUSDT over the next 24 hours and over the next 7 days?");
        result.Recorded.Should().Be(3);
        again.Should().BeEquivalentTo(new OutlookRunResult(OutlookRunEnd.Finished, 0, 0, 0, 0, []));
        again.Describe().Should().Be("There is nothing left to ask today.");
        tomorrow.Recorded.Should().Be(4);
    }

    [TestMethod]
    public async Task WhatAnotherInstanceHasAskedTodayIsNotAskedAgain()
    {
        // Arrange: both instances have read the journal before the first one does the run.
        var ollama = new StubOllama();
        var first = Runner(ollama, VerdictJournal.Load(FilePath, out _));
        var second = Runner(ollama, VerdictJournal.Load(FilePath, out _));

        // Act
        await first.RunAsync(Plan(["model-a"]), Today, false, null, null, CancellationToken.None);
        var result = await second.RunAsync(Plan(), Today, false, null, null, CancellationToken.None);

        // Assert: the second one only asks the model the first one has not asked.
        ollama.Asked.Select(x => x.Model).Should().Equal("model-a", "model-a", "model-b", "model-b");
        result.Questions.Should().Be(2);
        VerdictJournal.Load(FilePath, out _).Records.Should().HaveCount(8);
    }

    [TestMethod]
    public async Task YearAndTwelveMonthsAreOneHorizon()
    {
        // Arrange: a year is asked for, and the model says it in both ways.
        var ollama = new StubOllama
        {
            Answer = (_, _) => "VERDICT: BTCUSDT; direction=up; confidence=0.3; horizon=12 months\n" +
                               "VERDICT: BTCUSDT; direction=up; confidence=0.3; horizon=1 year",
        };
        var journal = VerdictJournal.Load(FilePath, out _);
        var plan = OutlookPlan.TryCreate(["model-a"], "BTCUSDT", "1 year", null, out _);
        var runner = Runner(ollama, journal);

        // Act
        var result = await runner.RunAsync(plan, Today, true, null, null, CancellationToken.None);

        // Assert: it is recorded once, as the model has said it first, and not asked for again.
        (result.Recorded, result.Missing).Should().Be((1, 0));
        journal.Records.Should().ContainSingle().Which.HorizonText.Should().Be("12 months");
        (await runner.RunAsync(plan, Today, true, null, null, CancellationToken.None)).Questions.Should().Be(0);
    }

    [TestMethod]
    public async Task ModelTheServiceHasNotDescribedKeepsTheRunFromBeingFinished()
    {
        // Arrange: a server that is just waking up lists its models and does not say what they can do.
        var ollama = new StubOllama();
        ollama.Undescribed.Add("model-b");
        var journal = VerdictJournal.Load(FilePath, out _);
        var runner = Runner(ollama, journal);

        // Act
        var result = await runner.RunAsync(Plan(), Today, true, null, null, CancellationToken.None);
        ollama.Undescribed.Clear();
        var rest = await runner.RunAsync(Plan(), Today, true, null, null, CancellationToken.None);

        // Assert
        result.Should().BeEquivalentTo(new OutlookRunResult(OutlookRunEnd.Incomplete, 4, 2, 4, 0,
            ["model-b was not asked: the server has not said whether it can be used."]));
        result.Describe().Should().StartWith("Not finished: the Ollama service has not answered for every model. " +
                                             "Questions asked: 2 of 4.");
        (rest.End, rest.Questions, rest.Recorded).Should().Be((OutlookRunEnd.Finished, 2, 4));
    }

    [TestMethod]
    public async Task OnlyOutlooksThatWereAskedForAreRecorded()
    {
        // Arrange: one of the two horizons, one that was not asked for, another coin, and a refused line.
        var ollama = new StubOllama
        {
            Answer = (_, _) => "VERDICT: BTCUSDT; direction=up; confidence=0.3; horizon=1 day\n" +
                               "VERDICT: BTCUSDT; direction=up; confidence=0.3; horizon=3 days\n" +
                               "VERDICT: ETHUSDT; direction=up; confidence=0.3; horizon=7 days\n" +
                               "VERDICT: BTCUSDT; direction=down; confidence=0.3; horizon=7 days",
        };
        var journal = VerdictJournal.Load(FilePath, out _);

        // Act
        var result = await Runner(ollama, journal).RunAsync(Plan(["model-a"], "BTCUSDT"), Today, true, null, null,
            CancellationToken.None);

        // Assert: "1 day" is what was asked for as "24 hours".
        journal.Records.Should().ContainSingle().Which.Horizon.Should().Be(TimeSpan.FromHours(24));
        journal.Refused.Should().ContainSingle().Which.IsRegular.Should().BeTrue();
        result.Should().BeEquivalentTo(new OutlookRunResult(OutlookRunEnd.Finished, 1, 1, 1, 1,
        [
            "model-a, BTCUSDT: It contradicts itself: the direction is down, and a confidence of +0.3 means up.",
        ]));
        result.Describe().Should().StartWith("Finished. Questions asked: 1 of 1. Outlooks recorded: 1, " +
                                             "not given in a usable form: 1.\nmodel-a, BTCUSDT:");
        VerdictJournal.Load(FilePath, out _).Refused.Single().IsRegular.Should().BeTrue();
    }

    [TestMethod]
    public async Task ModelThatFailsDoesNotKeepTheOthersFromBeingAsked()
    {
        // Arrange: one model is not there, one only hears, one gives no outlook, one fails, one never ends.
        var ollama = new StubOllama
        {
            Models = ["voice", "silent", "failing", "endless", "model-a"],
            Answer = (model, question) => model switch
            {
                "silent" => "I can't say.",
                "failing" => throw new InvalidOperationException("Out of memory."),
                "endless" => null,
                _ => AnswerAll(question),
            },
        };
        var journal = VerdictJournal.Load(FilePath, out _);

        // Act
        var result = await Runner(ollama, journal, timeout: TimeSpan.FromMilliseconds(300)).RunAsync(
            Plan(["gone", "voice", "silent", "failing", "endless", "model-a"], "BTCUSDT"), Today, true, null, null,
            CancellationToken.None);

        // Assert
        (result.End, result.Questions, result.Asked, result.Recorded, result.Missing).Should()
            .Be((OutlookRunEnd.Finished, 6, 4, 2, 6));
        result.Notes.Should().HaveCount(5);
        result.Notes[0].Should().Be("gone was not asked: it is not on the server.");
        result.Notes[1].Should().Be("voice was not asked: it can't use the market data or think.");
        result.Notes[2].Should().Be("silent, BTCUSDT: the answer states no outlook for what was asked.");
        result.Notes[3].Should().StartWith("failing, BTCUSDT: ").And.Contain("Out of memory.");
        result.Notes[4].Should().StartWith("endless, BTCUSDT: no answer within ");
        journal.Records.Should().OnlyContain(x => x.Model == "model-a");
    }

    [TestMethod]
    public async Task NothingIsAskedIfTheServiceCanNotBeReached()
    {
        var ollama = new StubOllama { IsAvailable = false };
        var journal = VerdictJournal.Load(FilePath, out _);

        var result = await Runner(ollama, journal).RunAsync(Plan(), Today, true, null, null, CancellationToken.None);

        result.Should().BeEquivalentTo(new OutlookRunResult(OutlookRunEnd.ServiceUnavailable, 4, 0, 0, 0, []));
        result.Describe().Should().Be("Nothing was asked: the Ollama service can't be reached.");
        ollama.Asked.Should().BeEmpty();
        File.Exists(FilePath).Should().BeFalse();
    }

    [TestMethod]
    public async Task RunEndsWhenTheServiceGoesAwayAndGoesOnWhereItStopped()
    {
        // Arrange: the service goes away during the second question.
        StubOllama ollama = null;
        ollama = new StubOllama
        {
            Answer = (_, question) =>
            {
                if (ollama.Asked.Count == 2)
                {
                    ollama.IsAvailable = false;
                    throw new HttpRequestException("Connection lost.");
                }

                return AnswerAll(question);
            },
        };
        var journal = VerdictJournal.Load(FilePath, out _);

        var runner = Runner(ollama, journal);

        // Act
        var result = await runner.RunAsync(Plan(), Today, true, null, null, CancellationToken.None);
        ollama.IsAvailable = true;
        var rest = await runner.RunAsync(Plan(), Today, true, null, null, CancellationToken.None);

        // Assert: the question that was lost is asked again, after the others.
        result.Should().BeEquivalentTo(new OutlookRunResult(OutlookRunEnd.ServiceLost, 4, 1, 2, 0,
            ["The service was lost at the question to model-a about ETHUSDT."]));
        result.Describe().Should().Be("Stopped: the Ollama service can't be reached any more. " +
                                      "Questions asked: 1 of 4. Outlooks recorded: 2.\n" +
                                      "The service was lost at the question to model-a about ETHUSDT.");
        (rest.End, rest.Questions, rest.Recorded).Should().Be((OutlookRunEnd.Finished, 3, 6));
        ollama.Asked.Skip(2).Select(x => x.Model).Should().Equal("model-b", "model-b", "model-a");
        journal.Records.Select(x => (x.Model, x.Symbol, x.Horizon)).Should().HaveCount(8).And.OnlyHaveUniqueItems();
    }

    [TestMethod]
    public async Task QuestionThatTakesTheServiceDownIsGivenUpAfterThreeTimes()
    {
        // Arrange: the service goes away whenever the first model is asked.
        StubOllama ollama = null;
        ollama = new StubOllama
        {
            Answer = (model, question) =>
            {
                if (model != "model-a")
                    return AnswerAll(question);

                ollama.IsAvailable = false;
                throw new HttpRequestException("Connection lost.");
            },
        };
        var journal = VerdictJournal.Load(FilePath, out _);
        var runner = Runner(ollama, journal);
        var results = new List<OutlookRunResult>();

        async Task<OutlookRunResult> Run(DateTime day, bool isByUser)
        {
            ollama.IsAvailable = true;
            return await runner.RunAsync(Plan(coins: "BTCUSDT"), day, isByUser, null, null, CancellationToken.None);
        }

        // Act
        for (var i = 0; i < 4; i++)
            results.Add(await Run(Today, isByUser: false));

        // Assert: the other model is asked in the second run, before the question that is lost again.
        ollama.Asked.Select(x => x.Model).Should().Equal("model-a", "model-b", "model-a", "model-a");
        results.Select(x => x.End).Should().Equal(OutlookRunEnd.ServiceLost, OutlookRunEnd.ServiceLost,
            OutlookRunEnd.ServiceLost, OutlookRunEnd.Finished);
        results[3].Notes.Should().Equal("model-a, BTCUSDT: given up for today, because the Ollama service was lost " +
                                        "at this question 3 times.");

        // The user can have it asked all the same, and the next day it is asked again.
        ollama.Asked.Clear();
        (await Run(Today, isByUser: true)).End.Should().Be(OutlookRunEnd.ServiceLost);
        (await Run(Today.AddDays(1), isByUser: false)).End.Should().Be(OutlookRunEnd.ServiceLost);
        ollama.Asked.Should().HaveCount(2).And.OnlyContain(x => x.Model == "model-a");
    }

    [TestMethod]
    public async Task DailyRunDoesNotAskAgainWhatWasAskedToday()
    {
        // Arrange: one model is never described, so that the run is tried again and again; one contradicts
        // itself every time; one answers.
        var ollama = new StubOllama
        {
            Models = ["undescribed", "contradicting", "model-a"],
            Answer = (model, question) => model == "contradicting"
                ? AnswerAll(question).Replace("=up", "=down") : AnswerAll(question),
        };
        ollama.Undescribed.Add("undescribed");
        var journal = VerdictJournal.Load(FilePath, out _);
        var runner = Runner(ollama, journal);
        var plan = Plan(["undescribed", "contradicting", "model-a"], "BTCUSDT");
        var results = new List<OutlookRunResult>();

        // Act
        for (var i = 0; i < 5; i++)
            results.Add(await runner.RunAsync(plan, Today, false, null, null, CancellationToken.None));

        // Assert: only what was not asked is left.
        results.Should().OnlyContain(x => x.End == OutlookRunEnd.Incomplete);
        results.Select(x => x.Questions).Should().Equal(3, 1, 1, 1, 1);
        ollama.Asked.Select(x => x.Model).Should().Equal("contradicting", "model-a");
        journal.Refused.Should().HaveCount(2);

        // The user gets it asked again, and so does the next day.
        await runner.RunAsync(plan, Today, true, null, null, CancellationToken.None);
        ollama.Asked.Select(x => x.Model).Skip(2).Should().Equal("contradicting");
        await runner.RunAsync(plan, Today.AddDays(1), false, null, null, CancellationToken.None);
        ollama.Asked.Select(x => x.Model).Skip(3).Should().Equal("contradicting", "model-a");
    }

    [TestMethod]
    public async Task DailyRunAsksWhatWasAddedToTheChoicesAfterAnEarlierRun()
    {
        // Arrange: the answers can't be used, so that only what was asked tells the questions apart.
        var ollama = new StubOllama { Answer = (_, _) => "I can't say." };
        var runner = Runner(ollama, VerdictJournal.Load(FilePath, out _));
        OutlookPlan With(string coins, string horizons) =>
            OutlookPlan.TryCreate(["model-a"], coins, horizons, null, out _);

        // Act: the user tries it with one coin and one horizon, and adds one of each before the daily run.
        await runner.RunAsync(With("BTCUSDT", "24 hours"), Today, true, null, null, CancellationToken.None);
        ollama.Asked.Clear();
        var plan = With("BTCUSDT, ETHUSDT", "24 hours, 7 days");
        await runner.RunAsync(plan, Today, false, null, null, CancellationToken.None);

        // Assert
        ollama.Asked.Select(x => x.Question).Should().Equal("What is your outlook for BTCUSDT over the next 7 days?",
            "What is your outlook for ETHUSDT over the next 24 hours and over the next 7 days?");
    }

    [TestMethod]
    public async Task RunThatIsStoppedKeepsWhatItHas()
    {
        // Arrange: the run is stopped while the second answer is awaited.
        using var cancellation = new CancellationTokenSource();
        StubOllama ollama = null;
        ollama = new StubOllama
        {
            Answer = (_, question) =>
            {
                if (ollama.Asked.Count == 1)
                    return AnswerAll(question);

                cancellation.CancelAfter(50);
                return null;
            },
        };
        var journal = VerdictJournal.Load(FilePath, out _);

        // Act
        var result = await Runner(ollama, journal).RunAsync(Plan(), Today, true, null, null, cancellation.Token);

        // Assert
        result.Should().BeEquivalentTo(new OutlookRunResult(OutlookRunEnd.Stopped, 4, 1, 2, 0, []));
        result.Describe().Should().Be("Stopped. Questions asked: 1 of 4. Outlooks recorded: 2.");
        VerdictJournal.Load(FilePath, out _).Records.Should().HaveCount(2);
    }

    [TestMethod]
    public async Task RunMakesWayForTheUserAndAsksItsQuestionAgain()
    {
        // Arrange: the user begins to wait for an answer while the second question is being answered.
        var gate = new OutlookRunGate();
        StubOllama ollama = null;
        ollama = new StubOllama
        {
            Answer = (_, question) =>
            {
                if (ollama.Asked.Count != 2)
                    return AnswerAll(question);

                Task.Run(() => { gate.IsClosed = true; });
                return null;
            },
        };
        var journal = VerdictJournal.Load(FilePath, out _);
        var progress = new List<OutlookRunProgress>();

        // Act
        var run = Runner(ollama, journal, gate: gate).RunAsync(Plan(["model-a"]), Today, true, null,
            new SynchronousProgress(progress.Add), CancellationToken.None);
        await Task.Delay(300);

        // Assert: nothing is asked while the user waits.
        run.IsCompleted.Should().BeFalse();
        ollama.Asked.Should().HaveCount(2);
        gate.IsClosed = false;
        var result = await run;
        result.Should().BeEquivalentTo(new OutlookRunResult(OutlookRunEnd.Finished, 2, 2, 4, 0, []));
        ollama.Asked.Select(x => x.Question.Split(' ')[5]).Should().Equal("BTCUSDT", "ETHUSDT", "ETHUSDT");
        progress.Select(x => x.Number).Should().Equal(1, 2, 2);
    }

    [TestMethod]
    public async Task RunThatMakesWayCanBeStopped()
    {
        var gate = new OutlookRunGate { IsClosed = true };
        using var cancellation = new CancellationTokenSource(100);
        var ollama = new StubOllama();

        var result = await Runner(ollama, VerdictJournal.Load(FilePath, out _), gate: gate)
            .RunAsync(Plan(), Today, true, null, null, cancellation.Token);

        result.End.Should().Be(OutlookRunEnd.Stopped);
        ollama.Asked.Should().BeEmpty();
    }

    [TestMethod]
    public async Task GateLetsInWhileItIsOpenAndTellsWhenItIsClosed()
    {
        var gate = new OutlookRunGate();
        gate.IsClosed.Should().BeFalse();
        var first = await gate.EnterAsync(CancellationToken.None);
        first.IsCancellationRequested.Should().BeFalse();

        gate.IsClosed = true;
        gate.IsClosed = true;
        first.IsCancellationRequested.Should().BeTrue();
        var waiting = gate.EnterAsync(CancellationToken.None);
        waiting.IsCompleted.Should().BeFalse();

        gate.IsClosed = false;
        gate.IsClosed = false;
        (await waiting).IsCancellationRequested.Should().BeFalse();
        gate.IsClosed.Should().BeFalse();
    }

    [TestMethod]
    public async Task RunEndsIfTheJournalCanNotBeSaved()
    {
        // Arrange: a folder is where the file of the journal should be.
        var ollama = new StubOllama();
        var journal = VerdictJournal.Load(FilePath, out _);
        Directory.CreateDirectory(FilePath);

        var runner = Runner(ollama, journal);
        var plan = Plan(["model-a"], "BTCUSDT");

        // Act
        var result = await runner.RunAsync(plan, Today, true, null, null, CancellationToken.None);

        // Assert
        result.End.Should().Be(OutlookRunEnd.JournalFailed);
        result.Describe().Should().StartWith("Stopped: the journal could not be saved.");
        result.Notes.Should().ContainSingle();
        ollama.Asked.Should().ContainSingle();

        // What could not be saved is saved by the next run, which has nothing to ask.
        var again = await runner.RunAsync(plan, Today, true, null, null, CancellationToken.None);
        again.End.Should().Be(OutlookRunEnd.JournalFailed);
        Directory.Delete(FilePath);
        again = await runner.RunAsync(plan, Today, true, null, null, CancellationToken.None);
        (again.End, again.Questions).Should().Be((OutlookRunEnd.Finished, 0));
        ollama.Asked.Should().ContainSingle();
        VerdictJournal.Load(FilePath, out _).Records.Should().HaveCount(2);
    }

    [TestMethod]
    public void JournalOfAnEarlierVersionHasNoRegularOutlooks()
    {
        // Arrange: a journal as it was written before there was a regular run.
        var journal = VerdictJournal.Load(FilePath, out _);
        journal.Add("model-a", Now, "?", VerdictFormat.Read(AnswerAll("BTCUSDT over the next 1 day") +
            "\nVERDICT: BTCUSDT; direction=up; confidence=-1; horizon=1 day"), null, Today);
        journal.Save();
        var text = File.ReadAllText(FilePath);
        const string mark = "<RegularDay>2026-06-02T00:00:00</RegularDay>";
        text.Should().Contain(mark);
        File.WriteAllText(FilePath, text.Replace(mark, string.Empty));

        // Act
        var loaded = VerdictJournal.Load(FilePath, out var warning);

        // Assert
        warning.Should().BeNull();
        loaded.Records.Should().HaveCount(journal.Records.Count).And.OnlyContain(x => !x.IsRegular);
        loaded.Refused.Should().HaveCount(journal.Refused.Count).And.OnlyContain(x => !x.IsRegular);
    }

    /// <summary>
    /// A progress that calls its handler at once, on the thread that reports.
    /// </summary>
    private sealed class SynchronousProgress(Action<OutlookRunProgress> handler) : IProgress<OutlookRunProgress>
    {
        public void Report(OutlookRunProgress value) => handler(value);
    }

    #endregion
}
