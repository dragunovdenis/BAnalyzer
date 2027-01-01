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
using BAnalyzerCore.Ollama;
using FluentAssertions;

namespace BAnalyzerCoreTest;

/// <summary>
/// Tests of <see cref="VerdictFormat"/>: the form in which a model states its outlook, and its reader.
/// </summary>
[TestClass]
public class VerdictFormatTest
{
    /// <summary>
    /// A verdict line as a model writes it.
    /// </summary>
    private const string Example = "VERDICT: BTCUSDT; direction=down; confidence=-0.35; horizon=7 days";

    [TestMethod]
    public void VerdictAtTheEndOfAnAnswerIsReadAndTakenOutOfIt()
    {
        // Arrange
        var answer = "The trend is weak.\n\n| Level | Price |\n|---|---|\n| SMA(20) | 47,400 |\n\n" + Example + "\n";

        // Act
        var reading = VerdictFormat.Read(answer);

        // Assert
        reading.Answer.Should().Be("The trend is weak.\n\n| Level | Price |\n|---|---|\n| SMA(20) | 47,400 |");
        var line = reading.Lines.Should().ContainSingle().Subject;
        line.Text.Should().Be(Example);
        line.Problem.Should().BeNull();
        line.Verdict.Should().Be(new Verdict("BTCUSDT", VerdictDirection.Down, -0.35, TimeSpan.FromDays(7), "7 days"));
        reading.Verdicts.Should().Equal(line.Verdict);
        line.Verdict.Describe().Should().Be("BTCUSDT over 7 days: down, confidence -0.35");
    }

    [TestMethod]
    public void InstructionAndReaderAgree()
    {
        // The instruction and the reader must not drift apart.
        VerdictFormat.Instruction.Should().Contain(VerdictFormat.Marker + ":");

        // The examples the model is shown are for coins that do not exist, so that a model that copies one
        // of them is found out; the line that describes the form is no verdict either.
        var copied = VerdictFormat.Read(VerdictFormat.Instruction).Lines;
        copied.Should().HaveCount(4);
        copied[0].Problem.Should().NotBeNull();
        copied.Skip(1).Should().OnlyContain(x => x.Problem == "It is one of the examples of the form, not an outlook.");

        // With coins that exist, each example is a verdict the reader accepts.
        var real = VerdictFormat.Read(VerdictFormat.Instruction.Replace("AAAUSDT", "BTCUSDT")
            .Replace("BBBUSDT", "ETHUSDT").Replace("CCCUSDT", "SOLUSDT")).Lines;
        real.Skip(1).Select(x => x.Verdict.Describe()).Should().Equal(
            "BTCUSDT over 12 hours: up, confidence +0.60", "ETHUSDT over 2 months: down, confidence -0.40",
            "SOLUSDT over 5 days: sideways, confidence 0.00");

        // Every unit the model is told is one the reader knows, and so are the limits of a horizon.
        foreach (var unit in new[] { "minutes", "hours", "days", "weeks", "months" })
        {
            VerdictFormat.Instruction.Split('\n')[1].Should().Contain(unit);
            VerdictFormat.Read($"VERDICT: BTCUSDT; direction=up; confidence=0.1; horizon=6 {unit}").Verdicts
                .Should().ContainSingle();
        }

        VerdictFormat.Instruction.Should().Contain("from 5 minutes to 12 months");
        VerdictFormat.MinHorizon.Should().Be(TimeSpan.FromMinutes(5));
    }

    [TestMethod]
    [DataRow("**VERDICT:** btcusdt; Direction = UP; Confidence = +0.6; Horizon = 2 Weeks",
        "BTCUSDT", "Up", 0.6, 336.0, "2 weeks")]
    [DataRow("`VERDICT: ETHUSDT; direction=sideways; confidence=0; horizon=24h`",
        "ETHUSDT", "Sideways", 0.0, 24.0, "24 hours")]
    [DataRow("> VERDICT : SOLUSDT | direction: down | confidence: -1 | horizon: 1 day",
        "SOLUSDT", "Down", -1.0, 24.0, "1 day")]
    [DataRow("verdict: symbol=DOGEUSDT; horizon=3 months; confidence=0.05; direction=up.",
        "DOGEUSDT", "Up", 0.05, 2160.0, "3 months")]
    [DataRow("  - VERDICT: 1INCHUSDT; direction=up; confidence=1.0; horizon=1.5 days  ",
        "1INCHUSDT", "Up", 1.0, 36.0, "1.5 days")]
    [DataRow("### VERDICT: BTCUSDT; direction=\"down\"; confidence=-.5; horizon=1 hour",
        "BTCUSDT", "Down", -0.5, 1.0, "1 hour")]
    [DataRow("VERDICT: BTCUSDT; direction=down; confidence=-0.5; horizon=12 months",
        "BTCUSDT", "Down", -0.5, 8640.0, "12 months")]
    [DataRow("VERDICT: BTCUSDT; direction=<up>; confidence=<0.3>; horizon=<2 wks>",
        "BTCUSDT", "Up", 0.3, 336.0, "2 weeks")]
    [DataRow("1. VERDICT: BTCUSDT; direction=up; confidence=.1; horizon=1 year",
        "BTCUSDT", "Up", 0.1, 8760.0, "1 year")]
    [DataRow("• **VERDICT**: BTC/USDT; **direction**: down; **confidence**: \u22120.35; **horizon**: 366 days",
        "BTCUSDT", "Down", -0.35, 8784.0, "366 days")]
    [DataRow("+ VERDICT: $btc-usdt; `direction`=sideways; confidence=\u20130.125; horizon=0.25 hours.",
        "BTCUSDT", "Sideways", -0.125, 0.25, "0.25 hours")]
    [DataRow("VERDICT: BTCUSDT; direction=up; confidence=0.350; horizon=1.00 days",
        "BTCUSDT", "Up", 0.35, 24.0, "1 day")]
    [DataRow("VERDICT: **`BTC_USDT`**; direction=*\"down\"*.; confidence=**`\u20110.35`.**; horizon=_<`3 d`>_.",
        "BTCUSDT", "Down", -0.35, 72.0, "3 days")]
    [DataRow("VERDICT: BTCUSDT; direction=up; confidence=0.1; horizon=30 minutes",
        "BTCUSDT", "Up", 0.1, 0.5, "30 minutes")]
    [DataRow("VERDICT: BTCUSDT; direction=up; confidence=0.1; horizon=90min",
        "BTCUSDT", "Up", 0.1, 1.5, "90 minutes")]
    [DataRow("VERDICT: BTCUSDT; direction=up; confidence=0.1; horizon=45 minute",
        "BTCUSDT", "Up", 0.1, 0.75, "45 minutes")]
    [DataRow("VERDICT: BTCUSDT; direction=up; confidence=0.1; horizon=7.5 Mins",
        "BTCUSDT", "Up", 0.1, 0.125, "7.5 minutes")]
    [DataRow("VERDICT: BTCUSDT; direction=up; confidence=0.1; horizon=5 minutes",
        "BTCUSDT", "Up", 0.1, 5 / 60.0, "5 minutes", DisplayName = "The shortest horizon")]
    [DataRow("VERDICT: BTCUSDT; direction=up; confidence=0.1; horizon=527040 minutes",
        "BTCUSDT", "Up", 0.1, 8784.0, "527040 minutes", DisplayName = "The longest horizon, in minutes")]
    public void ReaderIsLenientWithHowALineIsWritten(string line, string symbol, string direction, double confidence,
        double hours, string horizonText)
    {
        var read = VerdictFormat.Read("Some analysis.\n" + line).Lines.Should().ContainSingle().Subject;

        read.Problem.Should().BeNull();
        read.Verdict.Should().Be(new Verdict(symbol, Enum.Parse<VerdictDirection>(direction), confidence,
            TimeSpan.FromHours(hours), horizonText));
        // The line is reported as it was written, without the blanks around it.
        read.Text.Should().Be(line.Trim());
    }

    [TestMethod]
    [DataRow("BTCUSDT; direction=up; confidence=-0.8; horizon=7 days",
        "It contradicts itself: the direction is up, and a confidence of -0.8 means down.")]
    [DataRow("BTCUSDT; direction=down; confidence=0.3; horizon=7 days",
        "It contradicts itself: the direction is down, and a confidence of +0.3 means up.")]
    [DataRow("BTCUSDT; direction=sideways; confidence=0.4; horizon=7 days",
        "It contradicts itself: the direction is sideways, and a confidence of +0.4 means up.")]
    [DataRow("BTCUSDT; direction=up; confidence=0; horizon=7 days",
        "It contradicts itself: the direction is up, and a confidence of 0 means sideways.")]
    [DataRow("BTCUSDT; direction=down; confidence=-0; horizon=7 days",
        "It contradicts itself: the direction is down, and a confidence of 0 means sideways.")]
    [DataRow("BTCUSDT; direction=up; confidence=1.5; horizon=7 days",
        "The confidence \"1.5\" is not a number from -1 to +1 with three decimals at most.")]
    [DataRow("BTCUSDT; direction=up; confidence=60%; horizon=7 days",
        "The confidence \"60%\" is not a number from -1 to +1 with three decimals at most.")]
    [DataRow("BTCUSDT; direction=up; confidence=high; horizon=7 days",
        "The confidence \"high\" is not a number from -1 to +1 with three decimals at most.")]
    [DataRow("BTCUSDT; direction=up; confidence=NaN; horizon=7 days",
        "The confidence \"NaN\" is not a number from -1 to +1 with three decimals at most.")]
    [DataRow("BTCUSDT; direction=up; confidence=0,6; horizon=7 days",
        "The confidence \"0,6\" is not a number from -1 to +1 with three decimals at most.")]
    [DataRow("BTCUSDT; direction=up; confidence=1e-1; horizon=7 days",
        "The confidence \"1e-1\" is not a number from -1 to +1 with three decimals at most.")]
    [DataRow("BTCUSDT; direction=up; confidence=0.3501; horizon=7 days",
        "The confidence \"0.3501\" is not a number from -1 to +1 with three decimals at most.")]
    [DataRow("BTCUSDT; direction=up; confidence=<0.3; horizon=7 days",
        "The confidence \"<0.3\" is not a number from -1 to +1 with three decimals at most.")]
    [DataRow("BTCUSDT; direction=up; confidence=0.3 (moderate); horizon=7 days",
        "The confidence \"0.3 (moderate)\" is not a number from -1 to +1 with three decimals at most.")]
    [DataRow("BTCUSDT; direction=bullish; confidence=0.6; horizon=7 days",
        "The direction \"bullish\" is not up, down or sideways.")]
    [DataRow("BTCUSDT; direction=1; confidence=0.6; horizon=7 days",
        "The direction \"1\" is not up, down or sideways.")]
    [DataRow("BTCUSDT; direction=up, down; confidence=-0.3; horizon=7 days",
        "The direction \"up, down\" is not up, down or sideways.")]
    [DataRow("BTCUSDT; direction=sideways, up; confidence=0.1; horizon=7 days",
        "The direction \"sideways, up\" is not up, down or sideways.")]
    [DataRow("BTC USDT; direction=up; confidence=0.6; horizon=7 days",
        "\"BTC USDT\" is not a trading pair such as BTCUSDT.")]
    [DataRow("the price of bitcoin; direction=up; confidence=0.6; horizon=7 days",
        "\"the price of bitcoin\" is not a trading pair such as BTCUSDT.")]
    [DataRow("BTC/USDT/ETH; direction=up; confidence=0.6; horizon=7 days",
        "\"BTC/USDT/ETH\" is not a trading pair such as BTCUSDT.")]
    [DataRow("BTC--USDT; direction=up; confidence=0.6; horizon=7 days",
        "\"BTC--USDT\" is not a trading pair such as BTCUSDT.")]
    [DataRow("$$BTCUSDT; direction=up; confidence=0.6; horizon=7 days",
        "\"$$BTCUSDT\" is not a trading pair such as BTCUSDT.")]
    [DataRow("BT; direction=up; confidence=0.6; horizon=7 days",
        "\"BT\" is not a trading pair such as BTCUSDT.")]
    [DataRow("ABCDEFGHIJKLMNOPQRSTU; direction=up; confidence=0.6; horizon=7 days",
        "\"ABCDEFGHIJKLMNOPQRSTU\" is not a trading pair such as BTCUSDT.")]
    [DataRow("AAAUSDT; direction=up; confidence=0.6; horizon=12 hours",
        "It is one of the examples of the form, not an outlook.")]
    [DataRow("direction=up; confidence=0.6; horizon=7 days",
        "It has no symbol.")]
    [DataRow("BTCUSDT; confidence=0.6; horizon=7 days",
        "It has no direction.")]
    [DataRow("BTCUSDT; direction=up; horizon=7 days",
        "It has no confidence.")]
    [DataRow("BTCUSDT; direction=up; confidence=0.6",
        "It has no horizon.")]
    [DataRow("BTCUSDT; direction=up; confidence=; horizon=7 days",
        "It has no confidence.")]
    [DataRow("BTCUSDT; direction=up; direction=down; confidence=0.6; horizon=7 days",
        "It has \"direction\" twice.")]
    [DataRow("BTCUSDT; symbol=ETHUSDT; direction=up; confidence=0.6; horizon=7 days",
        "It has \"symbol\" twice.")]
    [DataRow("BTCUSDT; ETHUSDT; direction=up; confidence=0.6; horizon=7 days",
        "It has \"ETHUSDT\", which is not part of a verdict.")]
    [DataRow("BTCUSDT; direction=up; confidence=0.6; horizon=7 days; not investment advice",
        "It has \"not investment advice\", which is not part of a verdict.")]
    [DataRow("BTCUSDT; direction=up; confidence=0.6; horizon=7 days; target=52000",
        "It has \"target\", which is not part of a verdict.")]
    [DataRow("BTCUSDT; direction=up; confidence=0.6; horizon=soon",
        "The horizon \"soon\" is not a time from 5 minutes to a year in minutes, hours, days, " +
        "weeks or months (with two decimals at most), such as 30 minutes, 12 hours, 7 days or 3 months.")]
    [DataRow("BTCUSDT; direction=up; confidence=0.6; horizon=0 days",
        "The horizon \"0 days\" is not a time from 5 minutes to a year in minutes, hours, days, " +
        "weeks or months (with two decimals at most), such as 30 minutes, 12 hours, 7 days or 3 months.")]
    [DataRow("BTCUSDT; direction=up; confidence=0.6; horizon=2 years",
        "The horizon \"2 years\" is not a time from 5 minutes to a year in minutes, hours, days, " +
        "weeks or months (with two decimals at most), such as 30 minutes, 12 hours, 7 days or 3 months.")]
    [DataRow("BTCUSDT; direction=up; confidence=0.6; horizon=367 days",
        "The horizon \"367 days\" is not a time from 5 minutes to a year in minutes, hours, days, " +
        "weeks or months (with two decimals at most), such as 30 minutes, 12 hours, 7 days or 3 months.")]
    [DataRow("BTCUSDT; direction=up; confidence=0.6; horizon=13 months",
        "The horizon \"13 months\" is not a time from 5 minutes to a year in minutes, hours, days, " +
        "weeks or months (with two decimals at most), such as 30 minutes, 12 hours, 7 days or 3 months.")]
    [DataRow("BTCUSDT; direction=up; confidence=0.6; horizon=30m",
        "The horizon \"30m\" is not a time from 5 minutes to a year in minutes, hours, days, " +
        "weeks or months (with two decimals at most), such as 30 minutes, 12 hours, 7 days or 3 months.")]
    [DataRow("BTCUSDT; direction=up; confidence=0.6; horizon=6m",
        "The horizon \"6m\" is not a time from 5 minutes to a year in minutes, hours, days, " +
        "weeks or months (with two decimals at most), such as 30 minutes, 12 hours, 7 days or 3 months.")]
    [DataRow("BTCUSDT; direction=up; confidence=0.6; horizon=6 m",
        "The horizon \"6 m\" is not a time from 5 minutes to a year in minutes, hours, days, " +
        "weeks or months (with two decimals at most), such as 30 minutes, 12 hours, 7 days or 3 months.")]
    [DataRow("BTCUSDT; direction=up; confidence=0.6; horizon=4 minutes",
        "The horizon \"4 minutes\" is not a time from 5 minutes to a year in minutes, hours, days, " +
        "weeks or months (with two decimals at most), such as 30 minutes, 12 hours, 7 days or 3 months.")]
    [DataRow("BTCUSDT; direction=up; confidence=0.6; horizon=4.99 minutes",
        "The horizon \"4.99 minutes\" is not a time from 5 minutes to a year in minutes, hours, days, " +
        "weeks or months (with two decimals at most), such as 30 minutes, 12 hours, 7 days or 3 months.")]
    [DataRow("BTCUSDT; direction=up; confidence=0.6; horizon=0.08 hours",
        "The horizon \"0.08 hours\" is not a time from 5 minutes to a year in minutes, hours, days, " +
        "weeks or months (with two decimals at most), such as 30 minutes, 12 hours, 7 days or 3 months.")]
    [DataRow("BTCUSDT; direction=up; confidence=0.6; horizon=0 minutes",
        "The horizon \"0 minutes\" is not a time from 5 minutes to a year in minutes, hours, days, " +
        "weeks or months (with two decimals at most), such as 30 minutes, 12 hours, 7 days or 3 months.")]
    [DataRow("BTCUSDT; direction=up; confidence=0.6; horizon=527041 minutes",
        "The horizon \"527041 minutes\" is not a time from 5 minutes to a year in minutes, hours, days, " +
        "weeks or months (with two decimals at most), such as 30 minutes, 12 hours, 7 days or 3 months.")]
    [DataRow("BTCUSDT; direction=up; confidence=0.6; horizon=.5 days",
        "The horizon \".5 days\" is not a time from 5 minutes to a year in minutes, hours, days, " +
        "weeks or months (with two decimals at most), such as 30 minutes, 12 hours, 7 days or 3 months.")]
    [DataRow("BTCUSDT; direction=up; confidence=0.6; horizon=0.999 days",
        "The horizon \"0.999 days\" is not a time from 5 minutes to a year in minutes, hours, days, " +
        "weeks or months (with two decimals at most), such as 30 minutes, 12 hours, 7 days or 3 months.")]
    [DataRow("BTCUSDT; direction=up; confidence=0.6; horizon=7",
        "The horizon \"7\" is not a time from 5 minutes to a year in minutes, hours, days, " +
        "weeks or months (with two decimals at most), such as 30 minutes, 12 hours, 7 days or 3 months.")]
    [DataRow("BTCUSDT; direction=up; confidence=0.6; horizon=a week",
        "The horizon \"a week\" is not a time from 5 minutes to a year in minutes, hours, days, " +
        "weeks or months (with two decimals at most), such as 30 minutes, 12 hours, 7 days or 3 months.")]
    public void ReaderIsStrictWithWhatALineSays(string body, string problem)
    {
        var reading = VerdictFormat.Read("Some analysis.\nVERDICT: " + body);

        // The line is taken out of the answer and reported; nothing of it is guessed.
        reading.Answer.Should().Be("Some analysis.");
        var line = reading.Lines.Should().ContainSingle().Subject;
        line.Verdict.Should().BeNull();
        line.Problem.Should().Be(problem);
        line.Text.Should().Be("VERDICT: " + body);
        reading.Verdicts.Should().BeEmpty();
    }

    [TestMethod]
    [DataRow("sideways", 0.0, true)]
    [DataRow("sideways", -0.1, true)]
    [DataRow("sideways", 0.2, true)]
    [DataRow("sideways", -0.2, true)]
    [DataRow("sideways", 0.201, false)]
    [DataRow("sideways", -0.201, false)]
    [DataRow("up", 0.001, true)]
    [DataRow("up", 0.0, false)]
    [DataRow("up", -0.001, false)]
    [DataRow("down", -0.001, true)]
    [DataRow("down", 0.0, false)]
    [DataRow("down", 0.001, false)]
    public void WeakLeanCanBeCalledSidewaysButUpAndDownNeedTheirSign(string direction, double confidence,
        bool isUsable)
    {
        // A model that sees a weak lean and calls it sideways hedges; one that calls a fall "up" contradicts
        // itself.
        var line = VerdictFormat.Read(FormattableString.Invariant(
            $"VERDICT: BTCUSDT; direction={direction}; confidence={confidence}; horizon=7 days")).Lines.Single();

        (line.Verdict != null).Should().Be(isUsable);
        (line.Problem?.StartsWith("It contradicts itself") ?? false).Should().Be(!isUsable);

        if (isUsable)
            line.Verdict.Confidence.Should().Be(confidence);
    }

    [TestMethod]
    public void WeakConfidenceIsNotDescribedAsNone()
    {
        var verdict = VerdictFormat.Read("VERDICT: BTCUSDT; direction=up; confidence=0.004; horizon=7 days")
            .Verdicts[0];

        verdict.Describe().Should().Be("BTCUSDT over 7 days: up, confidence +0.004");
    }

    [TestMethod]
    public void AnswerCanStateAnOutlookForSeveralCoinsAndHorizons()
    {
        var reading = VerdictFormat.Read("BTC is weak, SOL is strong.\n" +
                                         "VERDICT: BTCUSDT; direction=down; confidence=-0.2; horizon=1 month\n" +
                                         "VERDICT: SOLUSDT; direction=up; confidence=0.4; horizon=1 month\n" +
                                         "VERDICT: SOLUSDT; direction=sideways; confidence=0; horizon=1 day");

        reading.Answer.Should().Be("BTC is weak, SOL is strong.");
        reading.Verdicts.Select(x => x.Describe()).Should().Equal("BTCUSDT over 1 month: down, confidence -0.20",
            "SOLUSDT over 1 month: up, confidence +0.40", "SOLUSDT over 1 day: sideways, confidence 0.00");
        reading.Verdicts[0].Horizon.Should().Be(TimeSpan.FromDays(30));
    }

    [TestMethod]
    public void TwoDifferentOutlooksForOneCoinOverOneHorizonAreBothRefused()
    {
        // Seven days and a week are the same horizon.
        var reading = VerdictFormat.Read("VERDICT: BTCUSDT; direction=down; confidence=-0.2; horizon=7 days\n" +
                                         "VERDICT: ETHUSDT; direction=up; confidence=0.2; horizon=7 days\n" +
                                         "VERDICT: btcusdt; direction=up; confidence=0.5; horizon=1 week");

        reading.Lines.Select(x => x.Problem).Should().Equal(
            "There is more than one verdict for BTCUSDT over 7 days.", null,
            "There is more than one verdict for BTCUSDT over 1 week.");
        reading.Verdicts.Should().ContainSingle().Which.Symbol.Should().Be("ETHUSDT");
    }

    [TestMethod]
    public void OutlookThatIsStatedAgainIsOne()
    {
        // After the part about the coin and once more in a summary, say; in another wording of the horizon too.
        var reading = VerdictFormat.Read("About BTC.\n" + Example + "\nAbout ETH.\n" +
                                         "VERDICT: ETHUSDT; direction=up; confidence=0.2; horizon=1 day\n" +
                                         "Summary.\n**VERDICT:** btcusdt; direction=down; confidence=-0.350; " +
                                         "horizon=1 week\n" + Example);

        reading.Answer.Should().Be("About BTC.\nAbout ETH.\nSummary.");
        reading.Lines.Select(x => x.Problem).Should().Equal(null, null);
        reading.Verdicts.Select(x => x.Describe()).Should().Equal("BTCUSDT over 7 days: down, confidence -0.35",
            "ETHUSDT over 1 day: up, confidence +0.20");

        // A horizon is the same one to the second, in whatever unit it is written.
        VerdictFormat.Read("VERDICT: BTCUSDT; direction=up; confidence=0.3; horizon=0.7 days\n" +
                           "VERDICT: BTCUSDT; direction=up; confidence=0.3; horizon=16.8 hours").Verdicts.Should()
            .ContainSingle().Which.Horizon.Should().Be(TimeSpan.FromHours(16.8));

        VerdictFormat.Read("VERDICT: BTCUSDT; direction=up; confidence=0.3; horizon=30 minutes\n" +
                           "VERDICT: BTCUSDT; direction=up; confidence=0.3; horizon=0.5 hours").Verdicts.Should()
            .ContainSingle().Which.Describe().Should().Be("BTCUSDT over 30 minutes: up, confidence +0.30");

        // And no coarser than that: 324 and 325 seconds are two horizons.
        VerdictFormat.Read("VERDICT: BTCUSDT; direction=up; confidence=0.3; horizon=0.09 hours\n" +
                           "VERDICT: BTCUSDT; direction=down; confidence=-0.3; horizon=5.42 minutes").Verdicts
            .Select(x => x.Horizon).Should().Equal(TimeSpan.FromSeconds(324), TimeSpan.FromSeconds(325));
    }

    [TestMethod]
    [DataRow("The price has fallen by 3 % today.")]
    [DataRow("Verdict: the trend is intact, but the volume is thin.")]
    [DataRow("**Verdict:** BTC looks weak; ETH is holding up.")]
    [DataRow("My verdict: direction=up is what the indicators say.")]
    [DataRow("The final VERDICT is that nothing can be said.")]
    [DataRow("**Verdict:** The short-term direction: unclear. Wait for a break of the range.")]
    [DataRow("**Verdict:** no clear direction: the market is ranging.")]
    [DataRow("Verdict: I have low confidence: the volume is thin.")]
    [DataRow("Verdict: BTC is weak. Direction: down.")]
    [DataRow("**Verdict:** Bearish bias; confidence: moderate; watch 47,000.")]
    [DataRow("| VERDICT | direction | confidence |")]
    [DataRow("")]
    public void SentenceThatIsNotMeantToBeAVerdictStaysInTheAnswer(string answer)
    {
        var reading = VerdictFormat.Read(answer);

        reading.Lines.Should().BeEmpty();
        reading.Verdicts.Should().BeEmpty();
        reading.Answer.Should().Be(answer);
    }

    [TestMethod]
    public void VerdictInTheMiddleOfAnAnswerIsReadAsWell()
    {
        // A model may add a sentence after its verdict, whatever it was told; line ends of both kinds occur.
        var reading = VerdictFormat.Read("First part.\r\n" + Example + "\r\n\r\nThis is not investment advice.\r\n");

        reading.Answer.Should().Be("First part.\n\nThis is not investment advice.");
        reading.Verdicts.Should().ContainSingle().Which.Symbol.Should().Be("BTCUSDT");
    }

    [TestMethod]
    [DataRow("Analysis.\n\n```text\n" + Example + "\n```\n\nThe end.", "Analysis.\n\n```text\n```\n\nThe end.")]
    [DataRow("Analysis.\n```" + Example + "```\nNot advice.\n\n```\nsome code\n```",
        "Analysis.\nNot advice.\n\n```\nsome code\n```")]
    [DataRow("```" + Example + "\nSMA(20) = 47,400\n```\nAfter.", "SMA(20) = 47,400\n```\nAfter.")]
    [DataRow("```BTC``` looks weak.\n\n" + Example + "\n\n```\ncode\n```", "```BTC``` looks weak.\n\n\n```\ncode\n```")]
    [DataRow("```\nfirst\n```\n\n```python\nsecond\n```\n" + Example, "```\nfirst\n```\n\n```python\nsecond\n```")]
    [DataRow("> " + Example + "\n> quoted text\n~~~\n~~~", "> quoted text\n~~~\n~~~")]
    public void NothingButTheVerdictLineIsTakenOutOfAnAnswer(string answer, string rest)
    {
        // A model may put its verdict into a block of code, or next to one. The frame of such a block is
        // left where it is: what is around a verdict line is not the reader's to judge, and a line of the
        // answer must never be lost.
        var reading = VerdictFormat.Read(answer);

        reading.Answer.Should().Be(rest);
        reading.Verdicts.Should().ContainSingle().Which.Symbol.Should().Be("BTCUSDT");
    }

    [TestMethod]
    [Timeout(20000)]
    public void AnswerWithManyLinesTakesNoTime()
    {
        // Ten thousand empty lines around blocks of code, and as many verdicts that are stated again.
        var answer = Example + "\n```\ncode\n```\n" + new string('\n', 5000) + "More text.\n```\n" +
                     string.Concat(Enumerable.Repeat(" \n", 5000)) +
                     string.Concat(Enumerable.Repeat(Example + "\n", 10000));

        var reading = VerdictFormat.Read(answer);

        reading.Verdicts.Should().ContainSingle();
        reading.Answer.Should().StartWith("```\ncode\n```\n").And.EndWith("More text.\n```");
    }

    [TestMethod]
    [Timeout(20000)]
    public void LongLineThatBeginsWithTheWordTakesNoTime()
    {
        // Every part of such a line is cleaned before it is known whether the line is a verdict. (A full
        // stop is decoration at the end only: at the beginning it belongs to a number.)
        var (before, after) = (string.Concat(Enumerable.Repeat("* ` _ ", 50000)),
            string.Concat(Enumerable.Repeat("* . _ ", 50000)));

        var reading = VerdictFormat.Read("Verdict: the market is quiet " + after + "\n" +
                                         "VERDICT: BTCUSDT; direction=" + before + "up" + after +
                                         "; confidence=0.5; horizon=7 days");

        reading.Verdicts.Should().ContainSingle().Which.Direction.Should().Be(VerdictDirection.Up);
        reading.Answer.Should().StartWith("Verdict: the market is quiet");
    }

    [TestMethod]
    [DataRow("de-DE")]
    [DataRow("tr-TR")]
    [DataRow("uk-UA")]
    [DataRow("en-US")]
    public void ReaderDoesNotDependOnTheLanguageOfTheComputer(string culture)
    {
        var previous = CultureInfo.CurrentCulture;

        try
        {
            // A decimal comma, and the letter "i" of Turkish, must not change what is read.
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(culture);
            var reading = VerdictFormat.Read(
                "VERDICT: LINKUSDT; DIRECTION=SIDEWAYS; CONFIDENCE=-0.15; HORIZON=1.5 DAYS\n" +
                "VERDICT: BTCUSDT; direction=up; confidence=0,6; horizon=7 days");

            reading.Lines[0].Verdict.Describe().Should().Be("LINKUSDT over 1.5 days: sideways, confidence -0.15");
            reading.Lines[1].Problem.Should().Be(
                "The confidence \"0,6\" is not a number from -1 to +1 with three decimals at most.");
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [TestMethod]
    public void AnswerThatIsMissingHasNoVerdict()
    {
        var reading = VerdictFormat.Read(null);

        reading.Answer.Should().BeEmpty();
        reading.Lines.Should().BeEmpty();
    }
}
