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
using BAnalyzer.Utils;
using BAnalyzerCore.Backtest;
using BAnalyzerCore.Bots;
using BAnalyzerCore.TradeSim;
using FluentAssertions;

namespace BAnalyzerCoreTest;

/// <summary>
/// Tests of <see cref="OptimizationResultModel"/>, the logic of the result view of an optimization, and of
/// <see cref="BacktestFormat"/>.
/// </summary>
[TestClass]
public class OptimizationResultModelTest
{
    /// <summary>
    /// The first day of the period of the test reports.
    /// </summary>
    private static readonly DateTime Begin = new(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    /// <summary>
    /// The first day of the check part of the test reports.
    /// </summary>
    private static readonly DateTime CheckBegin = new(2026, 5, 26, 0, 0, 0, DateTimeKind.Utc);

    /// <summary>
    /// The end of the period of the test reports.
    /// </summary>
    private static readonly DateTime End = new DateTime(2026, 12, 31, 0, 0, 0, DateTimeKind.Utc).AddMilliseconds(-1);

    /// <summary>
    /// What a bot makes in a test backtest: the returns of the two parts and the numbers of trades.
    /// </summary>
    private sealed record Made(double Tuning, double Check, int Trades, int TuningTrades);

    /// <summary>
    /// A bot of a test optimization.
    /// </summary>
    /// <param name="Original">The bot as it was.</param>
    /// <param name="Before">What it makes; "null" if it can't be tested.</param>
    /// <param name="Optimized">The bot that was found ("null": the original one).</param>
    /// <param name="After">What the found bot makes ("null": what the original one makes).</param>
    /// <param name="Skipped">Why the bot was not optimized, or "null".</param>
    /// <param name="Tries">The number of tries.</param>
    /// <param name="IsComplete">"True" if everything was tried.</param>
    /// <param name="IsLocalBest">"True" if no step improves the result.</param>
    private sealed record Case(BotDefinition Original, Made Before, BotDefinition Optimized = null, Made After = null,
        string Skipped = null, int Tries = 4000, bool IsComplete = false, bool IsLocalBest = true);

    /// <summary>
    /// Returns an SMA bot with the given period.
    /// </summary>
    private static BotDefinition Sma(int period)
    {
        var result = BotCatalog.Find("sma").CreateDefinition();
        result.SetValue("period", period.ToString());
        return result;
    }

    /// <summary>
    /// Returns the bot that buys and holds.
    /// </summary>
    private static BotDefinition Hold() => BotCatalog.Find("hold").CreateDefinition();

    /// <summary>
    /// Returns the result of the given bot in a test backtest.
    /// </summary>
    private static BotResult Result(BotDefinition bot, Made made, bool isSplit)
    {
        var name = BotCatalog.Describe(bot);

        if (made == null)
            return new BotResult { Name = name, Problem = "It can't be tested." };

        static PerformanceFigures Figures(double total) => new(total, null, null, null);

        return new BotResult
        {
            Name = name, Rule = "The rule of " + name,
            Total = Figures(isSplit ? (1 + made.Tuning) * (1 + made.Check) - 1 : made.Tuning),
            Tuning = isSplit ? Figures(made.Tuning) : null, Check = isSplit ? Figures(made.Check) : null,
            Trades = made.Trades, TuningTrades = isSplit ? made.TuningTrades : null,
        };
    }

    /// <summary>
    /// Returns the outcome of an optimization of the given bots, with or without a check part.
    /// </summary>
    private static OptimizationOutcome Outcome(bool isSplit, string warning, params Case[] cases)
    {
        BacktestReport Report(Func<Case, BotResult> result) => new()
        {
            Begin = Begin, End = End, CheckBegin = isSplit ? CheckBegin : null, Bots = cases.Select(result).ToArray(),
        };

        return new OptimizationOutcome(
            cases.Select(x => new OptimizedBot(x.Original, x.Optimized ?? x.Original, x.Skipped,
                x.Skipped == null ? (x.After ?? x.Before)?.Tuning : null, x.Skipped == null ? x.Tries : 0,
                x.IsComplete, x.IsLocalBest)).ToArray(),
            Report(x => Result(x.Original, x.Before, isSplit)),
            Report(x => Result(x.Optimized ?? x.Original, x.After ?? x.Before, isSplit)), null, warning);
    }

    /// <summary>
    /// The outcome most of the tests show: the yardstick, a bot with a better one found, a bot whose found
    /// one is worse in the check part, a bot nothing better was found for, and one that can't be tested.
    /// </summary>
    private static OptimizationOutcome Usual() => Outcome(true, null,
        new Case(Hold(), new Made(0.553, 0.098, 1, 1), Skipped: "It has no parameter that can be optimized."),
        new Case(Sma(20), new Made(0.124, -0.031, 300, 214), Sma(87), new Made(0.41, 0.022, 80, 58), Tries: 499,
            IsComplete: true),
        new Case(Sma(30), new Made(-0.08, -0.015, 400, 301), Sma(144), new Made(0.375, -0.119, 12, 9)),
        new Case(Sma(50), new Made(0.2, 0.05, 90, 60), IsLocalBest: false),
        new Case(Sma(60), null, Skipped: "It can't be tested."));

    [TestMethod]
    public void EachBotIsShownAsItIsAndWithWhatWasFoundBelowIt()
    {
        var lines = new OptimizationResultModel(Usual(), 12).Lines;

        lines.Select(x => x.Name).Should().Equal("Buy and hold", "SMA(20)", "→ SMA(87)", "SMA(30)", "→ SMA(144)",
            "SMA(50)", "⚠ SMA(60)");
        lines.Select(x => x.Bot).Should().Equal(0, 1, 1, 2, 2, 3, 4);
        lines.Select(x => x.IsFound).Should().Equal(false, false, true, false, true, false, false);
        lines.Select(x => x.Tuning).Should().Equal("+55.30 %", "+12.40 %", "+41.00 %", "-8.00 %", "+37.50 %",
            "+20.00 %", "–");
        lines.Select(x => x.Check).Should().Equal("+9.80 %", "-3.10 %", "+2.20 %", "-1.50 %", "-11.90 % ⚠",
            "+5.00 %", "–");
        // The trades are those of the tuning part.
        lines.Select(x => x.Trades).Should().Equal("1", "214", "58", "301", "9 (few)", "60", "–");
        // A bot says nothing about itself if the line below does: an empty note would show an empty tool-tip.
        lines.Select(x => x.Note).Should().Equal("It has no parameter that can be optimized.", null,
            "All 499 sets of values tried: the best.", null, "4,000 tries: no single step improves it.",
            "4,000 tries: nothing better found.", "It can't be tested.");
        lines.Select(x => x.HasActions).Should().Equal(false, false, true, false, true, false, false);
        lines.Where(x => x.HasActions).Should().OnlyContain(x => x.CanApply && x.CanCopy);
        new OptimizationResultModel(Usual(), 12).FoundCount.Should().Be(2);
    }

    [TestMethod]
    public void MarksAreExplainedWhereTheyAre()
    {
        var lines = new OptimizationResultModel(Usual(), 12).Lines;

        lines[2].CheckToolTip.Should().BeNull();
        lines[2].TradesToolTip.Should().BeNull();
        lines[4].CheckToolTip.Should().Contain("did not carry over");
        lines[4].TradesToolTip.Should().Contain("Fewer than 10");
        lines[1].ToolTip.Should().Be("SMA(20)\nThe rule of SMA(20)");
        lines[2].ToolTip.Should().Be("SMA(87)\nThe rule of SMA(87)");
        lines[6].ToolTip.Should().Be("It can't be tested.");
    }

    [TestMethod]
    [DataRow(9, true)]
    [DataRow(10, false)]
    public void ResultWithFewTradesInTheTuningPartIsMarked(int tuningTrades, bool isMarked)
    {
        // The present bot has few trades as well, and is not marked: the mark is for what was found.
        var model = new OptimizationResultModel(Outcome(true, null,
            new Case(Sma(20), new Made(0.1, 0.1, 5, 3), Sma(40), new Made(0.2, 0.2, 50, tuningTrades))), 12);

        model.Lines[0].Trades.Should().Be("3");
        model.Lines[0].TradesToolTip.Should().BeNull();
        model.Lines[1].Trades.Should().Be(isMarked ? "9 (few)" : "10");
        (model.Lines[1].TradesToolTip != null).Should().Be(isMarked);
    }

    [TestMethod]
    [DataRow(0.01004, 0.01, false, DisplayName = "Worse by less than what is shown")]
    [DataRow(0.01, 0.01004, false, DisplayName = "Better by less than what is shown")]
    [DataRow(0.01006, 0.01, true, DisplayName = "Worse by the last digit that is shown")]
    [DataRow(-0.01, -0.01004, false, DisplayName = "A loss that is worse by less than what is shown")]
    [DataRow(-0.01, -0.01006, true, DisplayName = "A loss that is worse by the last digit that is shown")]
    public void CheckPartsAreComparedAsTheyAreShown(double before, double after, bool isWorse)
    {
        // Two check returns that read the same are not called different.
        var model = new OptimizationResultModel(Outcome(true, null,
            new Case(Sma(20), new Made(0.1, before, 50, 30), Sma(40), new Made(0.2, after, 50, 30))), 12);

        model.Lines[1].Check.EndsWith('⚠').Should().Be(isWorse);
        (model.Lines[1].CheckToolTip != null).Should().Be(isWorse);
        (model.Lines[0].Check != model.Lines[1].Check.TrimEnd(' ', '⚠')).Should().Be(isWorse);
        model.ApplyAllCount.Should().Be(isWorse ? 0 : 1);
    }

    [TestMethod]
    [DataRow("apply")]
    [DataRow("copy")]
    [DataRow("apply all")]
    public void ListIsAnotherOneAfterAnyOfTheThreeWaysOfTakingOver(string way)
    {
        // The Backtester takes the list over, and tests it, only if the view says that it has changed.
        var model = new OptimizationResultModel(Usual(), 12);
        model.HasChanges.Should().BeFalse();

        _ = way switch
        {
            "apply" => model.Apply(1),
            "copy" => model.Copy(1),
            _ => model.ApplyAll() == 1,
        };

        model.HasChanges.Should().BeTrue();
        model.GetBots().Select(x => BotCatalog.Describe(x.Definition)).Should().Contain("SMA(87)");
    }

    [TestMethod]
    public void UnchangedBotSaysHowMuchTheSearchKnows()
    {
        var model = new OptimizationResultModel(Outcome(true, null,
            new Case(Sma(20), new Made(0.1, 0.1, 50, 30), Tries: 499, IsComplete: true),
            new Case(Sma(30), new Made(0.1, 0.1, 50, 30)),
            new Case(Sma(40), new Made(0.1, 0.1, 50, 30), Sma(41), new Made(0.2, 0.1, 50, 30), IsLocalBest: false)),
            12);

        model.Lines.Select(x => x.Note).Should().Equal("All 499 sets of values tried: these are the best.",
            "4,000 tries: nothing better found.", null, "4,000 tries: the tries ran out.");
        model.ApplyAllCount.Should().Be(1);
    }

    [TestMethod]
    public void ApplyReplacesTheBotAndCopyAddsOneBelowIt()
    {
        // Arrange
        var outcome = Usual();
        var model = new OptimizationResultModel(outcome, 12);
        model.HasChanges.Should().BeFalse();

        // Act
        model.Apply(1).Should().BeTrue();
        model.Copy(2).Should().BeTrue();

        // Assert: the list that results, with where each bot comes from.
        model.HasChanges.Should().BeTrue();
        var bots = model.GetBots();
        bots.Select(x => BotCatalog.Describe(x.Definition)).Should().Equal("Buy and hold", "SMA(87)", "SMA(30)",
            "SMA(144)", "SMA(50)", "SMA(60)");
        bots.Select(x => x.Source).Should().Equal(0, 1, 2, 2, 3, 4);
        bots.Select(x => x.IsAdded).Should().Equal(false, false, false, true, false, false);
        // The list is made of copies: changing it does not change the outcome.
        bots[1].Definition.Should().NotBeSameAs(outcome.Bots[1].Optimized);

        // What is used can't be used again, in either way, and says so.
        var lines = model.Lines;
        lines[2].Note.Should().Be("✔ Applied.");
        lines[4].Note.Should().Be("✔ Added as a copy.");
        new[] { lines[2], lines[4] }.Should().OnlyContain(x => x.HasActions && !x.CanApply && !x.CanCopy);
        model.Apply(1).Should().BeFalse();
        model.Copy(1).Should().BeFalse();
        model.Apply(2).Should().BeFalse();
        model.Copy(2).Should().BeFalse();
        model.GetBots().Should().HaveCount(6);
    }

    [TestMethod]
    [DataRow(0, DisplayName = "Nothing was found for it: it was not optimized")]
    [DataRow(3, DisplayName = "Nothing was found for it: nothing is better")]
    [DataRow(4, DisplayName = "It can't be tested")]
    [DataRow(-1, DisplayName = "No such bot")]
    [DataRow(5, DisplayName = "No such bot either")]
    public void NothingIsTakenOverWhereNothingWasFound(int bot)
    {
        var model = new OptimizationResultModel(Usual(), 12);

        model.Apply(bot).Should().BeFalse();
        model.Copy(bot).Should().BeFalse();
        model.HasChanges.Should().BeFalse();
        model.GetBots().Select(x => BotCatalog.Describe(x.Definition)).Should().Equal("Buy and hold", "SMA(20)",
            "SMA(30)", "SMA(50)", "SMA(60)");
    }

    [TestMethod]
    public void CopyIsRefusedWhenTheListIsFull()
    {
        // Arrange: room for one more bot.
        var model = new OptimizationResultModel(Usual(), 6);
        model.Lines.Where(x => x.HasActions).Should().OnlyContain(x => x.CanCopy);

        // Act
        model.Copy(1).Should().BeTrue();

        // Assert: the list is full now; applying still works.
        var line = model.Lines.Single(x => x is { IsFound: true, Bot: 2 });
        line.CanCopy.Should().BeFalse();
        line.CanApply.Should().BeTrue();
        line.CopyToolTip.Should().Be("No more than 6 bots can be tested at once");
        model.Copy(2).Should().BeFalse();
        model.Apply(2).Should().BeTrue();
        model.GetBots().Should().HaveCount(6);
    }

    [TestMethod]
    public void ApplyAllAppliesWhatIsNotUsedYetAndNotWorseInTheCheckPart()
    {
        // Arrange: three found bots; the check part of the last one got worse.
        var model = new OptimizationResultModel(Outcome(true, null,
            new Case(Sma(20), new Made(0.1, 0.01, 50, 30), Sma(21), new Made(0.2, 0.02, 50, 30)),
            new Case(Sma(30), new Made(0.1, 0.01, 50, 30), Sma(31), new Made(0.2, 0.01, 50, 30)),
            new Case(Sma(40), new Made(0.1, 0.01, 50, 30), Sma(41), new Made(0.2, 0.02, 50, 30)),
            new Case(Sma(50), new Made(0.1, 0.01, 50, 30), Sma(51), new Made(0.2, 0.00, 50, 30))), 12);
        model.ApplyAllCount.Should().Be(3);
        model.Copy(1).Should().BeTrue();
        model.ApplyAllCount.Should().Be(2);

        // Act
        model.ApplyAll().Should().Be(2);

        // Assert: the copy stays a copy, the worse one stays as it was and can still be applied by hand.
        model.ApplyAllCount.Should().Be(0);
        model.ApplyAll().Should().Be(0);
        model.GetBots().Select(x => BotCatalog.Describe(x.Definition)).Should().Equal("SMA(21)", "SMA(30)", "SMA(31)",
            "SMA(41)", "SMA(50)");
        model.Apply(3).Should().BeTrue();
        model.GetBots().Select(x => BotCatalog.Describe(x.Definition)).Should().Equal("SMA(21)", "SMA(30)", "SMA(31)",
            "SMA(41)", "SMA(51)");
    }

    [TestMethod]
    public void WithoutACheckPartTheWholePeriodIsWhatWasTunedOn()
    {
        var model = new OptimizationResultModel(Outcome(false, null,
            new Case(Sma(20), new Made(0.1, 0, 50, 0), Sma(21), new Made(0.2, 0, 7, 0))), 12);

        model.IsSplit.Should().BeFalse();
        model.TuningHeader.Should().Be("Whole period");
        model.TradesHeader.Should().Be("Trades");
        model.PartsText.Should().Be("The whole period was tuned on, 2025-01-01 to 2026-12-30: no part of it was " +
                                    "set aside, so nothing shows what the results are worth.");
        model.Lines.Select(x => x.Tuning).Should().Equal("+10.00 %", "+20.00 %");
        model.Lines.Select(x => x.Check).Should().Equal("–", "–");
        // The trades are those of the whole period then.
        model.Lines.Select(x => x.Trades).Should().Equal("50", "7 (few)");
        model.Lines[1].CheckToolTip.Should().BeNull();
        model.ApplyAllCount.Should().Be(1);
    }

    [TestMethod]
    public void PartsOfThePeriodAndTheWarningAreTold()
    {
        var model = new OptimizationResultModel(Outcome(true, "Keep this in mind.",
            new Case(Sma(20), new Made(0.1, 0.1, 50, 30))), 12);

        model.IsSplit.Should().BeTrue();
        model.TuningHeader.Should().Be("Tuning part");
        model.TradesHeader.Should().Be("Trades, tuning part");
        model.PartsText.Should().Be("Tuning part: 2025-01-01 to 2026-05-25. Check part: 2026-05-26 to " +
                                    "2026-12-30; the search has not seen it.");
        model.Warning.Should().Be("Keep this in mind.");
        new OptimizationResultModel(Usual(), 12).Warning.Should().BeNull();
    }

    [TestMethod]
    public void FoundBotTheBacktestCanNotTestIsNotOffered()
    {
        // The optimizer leaves such a bot as it was; should it not, the view offers nothing it can't show.
        var outcome = Outcome(true, null, new Case(Sma(20), new Made(0.1, 0.1, 50, 30), Sma(21)));
        outcome = outcome with
        {
            After = outcome.After with { Bots = [new BotResult { Name = "SMA(21)", Problem = "It can't be tested." }] },
        };
        var model = new OptimizationResultModel(outcome, 12);

        model.Lines.Should().ContainSingle().Which.Name.Should().Be("SMA(20)");
        model.Apply(0).Should().BeFalse();
        model.ApplyAllCount.Should().Be(0);
    }

    [TestMethod]
    public void OutcomeOfAnOptimizationThatWasNotMadeIsRefused()
    {
        var failed = () => new OptimizationResultModel(new OptimizationOutcome(null, null, null, "No.", null), 12);
        var missing = () => new OptimizationResultModel(null, 12);
        var usual = Usual();
        var uneven = () => new OptimizationResultModel(usual with { Bots = usual.Bots.Take(2).ToArray() }, 12);

        failed.Should().Throw<ArgumentException>();
        missing.Should().Throw<ArgumentNullException>();
        uneven.Should().Throw<ArgumentException>();
    }

    [TestMethod]
    public void BacktesterWritesItsFiguresTheSameWayEverywhere()
    {
        BacktestFormat.FormatPercent(0.12345).Should().Be("+12.35 %");
        BacktestFormat.FormatPercent(-0.5).Should().Be("-50.00 %");
        BacktestFormat.FormatPercent(0).Should().Be("0.00 %");
        BacktestFormat.FormatPercent(double.NaN).Should().Be(BacktestFormat.NoFigure);
        BacktestFormat.FormatRatio(1.234).Should().Be("1.23");
        BacktestFormat.FormatRatio(null).Should().Be(BacktestFormat.NoFigure);
        BacktestFormat.FormatRatio(double.PositiveInfinity).Should().Be(BacktestFormat.NoFigure);
        BacktestFormat.FormatCount(1234567).Should().Be("1,234,567");
        BacktestFormat.FormatDate(End).Should().Be("2026-12-30");
        BacktestFormat.FormatMoment(End).Should().Be("2026-12-30 23:59");
        BacktestFormat.TryParseDate(" 2026-05-26 ", out var day).Should().BeTrue();
        day.Should().Be(CheckBegin);
        day.Kind.Should().Be(DateTimeKind.Utc);
        BacktestFormat.TryParseDate("26.05.2026", out _).Should().BeFalse();
        BacktestFormat.TryParseDate(null, out _).Should().BeFalse();
    }
}
