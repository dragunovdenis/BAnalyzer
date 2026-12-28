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

using BAnalyzerCore.TechnicalAnalysis;
using FluentAssertions;

namespace BAnalyzerCoreTest;

/// <summary>
/// Tests of <see cref="TechnicalIndicators"/>.
/// </summary>
/// <remarks>
/// The expected values of the "reference series" tests were calculated
/// independently (outside of this code base) for the series returned by
/// <see cref="ReferenceSeries"/>.
/// </remarks>
[TestClass]
public class TechnicalIndicatorsTest
{
    private const double Tolerance = 1e-9;

    /// <summary>
    /// A series that both trends and oscillates, so that none of the indicators degenerates on it.
    /// </summary>
    private static double[] ReferenceSeries() =>
        Enumerable.Range(0, 60).Select(i => 100 + 10 * Math.Sin(0.3 * i) + 0.5 * i).ToArray();

    [TestMethod]
    public void Sma_IsTheMeanOfTheLastValues()
    {
        var result = TechnicalIndicators.Sma([1, 2, 3, 4, 5], 3);

        result.Take(2).Should().OnlyContain(x => double.IsNaN(x), "there is nothing to average yet");
        result.Skip(2).Should().Equal(2, 3, 4);
    }

    [TestMethod]
    public void Sma_PeriodLongerThanTheSeries_GivesNothing()
    {
        TechnicalIndicators.Sma([1, 2], 3).Should().OnlyContain(x => double.IsNaN(x));
        TechnicalIndicators.Sma([], 3).Should().BeEmpty();
    }

    [TestMethod]
    public void Ema_StartsFromTheSimpleAverageAndFollowsTheSeries()
    {
        // The factor is 2 / (3 + 1) = 0.5, so each value is the mean of the
        // new price and the previous average. The jump at the end tells it
        // from the simple average, which would be 5 and 7 there.
        var result = TechnicalIndicators.Ema([1, 2, 3, 10, 8], 3);

        result.Take(2).Should().OnlyContain(x => double.IsNaN(x));
        result.Skip(2).Should().Equal(2, 6, 7);
    }

    [TestMethod]
    public void ReferenceSeries_MovingAverages_MatchTheIndependentCalculation()
    {
        var series = ReferenceSeries();

        TechnicalIndicators.Sma(series, 20)[^1].Should().BeApproximately(125.10720133532804, Tolerance);
        TechnicalIndicators.Ema(series, 12)[^1].Should().BeApproximately(122.45502522233963, Tolerance);
    }

    [TestMethod]
    public void ReferenceSeries_Macd_MatchesTheIndependentCalculation()
    {
        var macd = TechnicalIndicators.Macd(ReferenceSeries());

        macd.Line[^1].Should().BeApproximately(0.9637532073126067, Tolerance);
        macd.Signal[^1].Should().BeApproximately(2.6258964446240745, Tolerance);
        macd.Histogram[^1].Should().BeApproximately(-1.6621432373114677, Tolerance);
    }

    [TestMethod]
    public void Macd_ExistsFromTheMomentItsAveragesDo()
    {
        var macd = TechnicalIndicators.Macd(ReferenceSeries());

        // The line needs the slow average (26 values), the signal line needs 9 values of the line.
        double.IsNaN(macd.Line[24]).Should().BeTrue();
        double.IsNaN(macd.Line[25]).Should().BeFalse();
        double.IsNaN(macd.Signal[32]).Should().BeTrue();
        double.IsNaN(macd.Signal[33]).Should().BeFalse();
        double.IsNaN(macd.Histogram[32]).Should().BeTrue();
    }

    [TestMethod]
    public void Macd_SeriesTooShort_GivesNothingInsteadOfThrowing()
    {
        var macd = TechnicalIndicators.Macd([1, 2, 3]);

        macd.Line.Should().HaveCount(3).And.OnlyContain(x => double.IsNaN(x));
        macd.Signal.Should().OnlyContain(x => double.IsNaN(x));
    }

    [TestMethod]
    public void ReferenceSeries_BollingerBands_MatchTheIndependentCalculation()
    {
        var bands = TechnicalIndicators.BollingerBands(ReferenceSeries());

        bands.Lower[^1].Should().BeApproximately(113.24816491239709, Tolerance);
        bands.Middle[^1].Should().BeApproximately(125.10720133532804, Tolerance);
        bands.Upper[^1].Should().BeApproximately(136.966237758259, Tolerance);
    }

    [TestMethod]
    public void BollingerBands_UseTheStandardDeviationOfAPopulation()
    {
        // The deviation of {1, 2, 3} is sqrt(2 / 3) when divided by the
        // number of the values (and 1 when divided by one less).
        var bands = TechnicalIndicators.BollingerBands([1, 2, 3], 3, 2);

        bands.Middle[^1].Should().Be(2);
        bands.Upper[^1].Should().BeApproximately(2 + 2 * Math.Sqrt(2.0 / 3), Tolerance);
        bands.Lower[^1].Should().BeApproximately(2 - 2 * Math.Sqrt(2.0 / 3), Tolerance);
    }

    [TestMethod]
    public void ReferenceSeries_Rsi_MatchesTheIndependentCalculation()
    {
        TechnicalIndicators.Rsi(ReferenceSeries())[^1].Should().BeApproximately(48.06019434252731, Tolerance);
    }

    [TestMethod]
    public void Rsi_MatchesThePublishedExample()
    {
        // The widely reproduced worked example of the 14-period index. The
        // published prices are rounded to two decimals while the published
        // index was calculated from the unrounded ones, hence the tolerance.
        double[] prices =
        [
            44.34, 44.09, 44.15, 43.61, 44.33, 44.83, 45.10, 45.42, 45.84, 46.08,
            45.89, 46.03, 45.61, 46.28, 46.28, 46.00, 46.03, 46.41, 46.22, 45.64
        ];

        double[] published = [70.53, 66.32, 66.55, 69.41, 66.36, 57.97];

        var result = TechnicalIndicators.Rsi(prices);

        result.Take(14).Should().OnlyContain(x => double.IsNaN(x));

        for (var i = 0; i < published.Length; i++)
            result[14 + i].Should().BeApproximately(published[i], 0.1);
    }

    [TestMethod]
    public void Rsi_AtItsExtremes()
    {
        var rising = Enumerable.Range(0, 30).Select(i => (double)i).ToArray();
        var falling = rising.Reverse().ToArray();
        var flat = Enumerable.Repeat(5.0, 30).ToArray();

        TechnicalIndicators.Rsi(rising)[^1].Should().Be(100);
        TechnicalIndicators.Rsi(falling)[^1].Should().Be(0);
        TechnicalIndicators.Rsi(flat)[^1].Should().Be(50, "there are neither gains nor losses to compare");
    }

    [TestMethod]
    public void LastStreak_TellsHowLongTheRelationHasHeld()
    {
        double[] first = [1, 1, 5, 5, 5];
        double[] second = [3, 3, 3, 3, 3];

        TechnicalIndicators.LastStreak(first, second).Should().Be(new Streak(1, 3, true));
        TechnicalIndicators.LastStreak(second, first).Should().Be(new Streak(-1, 3, true));
    }

    [TestMethod]
    public void LastStreak_WithoutACross_SaysSo()
    {
        double[] first = [double.NaN, double.NaN, 5, 5, 5];
        double[] second = [3, 3, 3, 3, 3];

        // The relation has held for everything that can be compared, which
        // is not the same as having started three entries ago.
        TechnicalIndicators.LastStreak(first, second).Should().Be(new Streak(1, 3, false));
        TechnicalIndicators.LastStreak([4, 5], [1, 2]).Should().Be(new Streak(1, 2, false));
    }

    [TestMethod]
    public void LastStreak_EqualOrIncomparableAtTheEnd_HasNoSign()
    {
        TechnicalIndicators.LastStreak([1, 2], [1, 2]).Sign.Should().Be(0);
        TechnicalIndicators.LastStreak([1, double.NaN], [1, 2]).Sign.Should().Be(0);
        TechnicalIndicators.LastStreak([], []).Sign.Should().Be(0);
    }

    [TestMethod]
    public void LastStreak_DifferenceWithinTheTolerance_IsNoDifference()
    {
        // The averages of a price that does not move differ by the rounding
        // errors only, and it is not for those to decide which one is "above".
        double[] first = [1, 1, 1 + 1e-13];
        double[] second = [1, 1, 1];

        TechnicalIndicators.LastStreak(first, second).Sign.Should().Be(1);
        TechnicalIndicators.LastStreak(first, second, 1e-9).Sign.Should().Be(0);
    }

    [TestMethod]
    public void LastStreak_EntriesWithinTheTolerance_EndTheStreak()
    {
        double[] first = [3, 1 + 1e-13, 5, 5];
        double[] second = [1, 1, 1, 1];

        TechnicalIndicators.LastStreak(first, second, 1e-9).Should().Be(new Streak(1, 2, true));
    }

    [TestMethod]
    public void Indicators_RejectANonPositivePeriod()
    {
        var sma = () => TechnicalIndicators.Sma([1, 2, 3], 0);
        var ema = () => TechnicalIndicators.Ema([1, 2, 3], -1);
        var rsi = () => TechnicalIndicators.Rsi([1, 2, 3], 0);
        var bands = () => TechnicalIndicators.BollingerBands([1, 2, 3], 0);

        sma.Should().Throw<ArgumentOutOfRangeException>();
        ema.Should().Throw<ArgumentOutOfRangeException>();
        rsi.Should().Throw<ArgumentOutOfRangeException>();
        bands.Should().Throw<ArgumentOutOfRangeException>();
    }

    [TestMethod]
    public void Macd_RejectsAFastPeriodThatIsNotTheShorterOne()
    {
        var reversed = () => TechnicalIndicators.Macd([1, 2, 3], 26, 12);
        var equal = () => TechnicalIndicators.Macd([1, 2, 3], 12, 12);

        reversed.Should().Throw<ArgumentException>();
        equal.Should().Throw<ArgumentException>();
    }
}
