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

using System.Numerics;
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

    /// <summary>
    /// The mean of the last values with every window summed anew, value by value, rounding at every step:
    /// the calculation <see cref="TechnicalIndicators.Sma"/> made before its sums were updated.
    /// </summary>
    private static double[] MeansSummedAnew(double[] values, int period)
    {
        var result = Enumerable.Repeat(double.NaN, values.Length).ToArray();

        for (var i = period - 1; i < values.Length; i++)
        {
            var sum = 0.0;

            for (var j = i - period + 1; j <= i; j++)
                sum += values[j];

            result[i] = sum / period;
        }

        return result;
    }

    /// <summary>
    /// The standard deviation (of a population) of the last values around the given means, with every
    /// window summed anew.
    /// </summary>
    private static double[] DeviationsSummedAnew(double[] values, double[] means, int period)
    {
        var result = Enumerable.Repeat(double.NaN, values.Length).ToArray();

        for (var i = period - 1; i < values.Length; i++)
        {
            var sum = 0.0;

            for (var j = i - period + 1; j <= i; j++)
                sum += (values[j] - means[i]) * (values[j] - means[i]);

            result[i] = Math.Sqrt(sum / period);
        }

        return result;
    }

    /// <summary>
    /// Returns the given number as a whole number of the smallest steps a number can have (2^-1074).
    /// </summary>
    private static BigInteger ToSteps(double value)
    {
        var bits = BitConverter.DoubleToInt64Bits(value);
        var exponent = (int)((bits >> 52) & 0x7FF);
        var fraction = bits & 0xFFFFFFFFFFFFFL;
        var result = exponent == 0 ? fraction : new BigInteger(fraction | (1L << 52)) << (exponent - 1);

        return bits < 0 ? -result : result;
    }

    /// <summary>
    /// Returns the number that is nearest to the given number of smallest steps (an even one of two that
    /// are equally near).
    /// </summary>
    private static double FromSteps(BigInteger steps)
    {
        var size = BigInteger.Abs(steps);
        var shift = (int)Math.Max(0, size.GetBitLength() - 53);
        var kept = size >> shift;

        if (shift > 0)
        {
            var (dropped, half) = (size - (kept << shift), BigInteger.One << (shift - 1));

            if (dropped > half || (dropped == half && !kept.IsEven))
                kept++;
        }

        return steps.Sign * Math.ScaleB((double)kept, shift - 1074);
    }

    /// <summary>
    /// The mean of the last values with the sum of every window made without any rounding and rounded
    /// once: what <see cref="TechnicalIndicators.Sma"/> is to return for a period its sums are updated with.
    /// </summary>
    private static double[] MeansOfExactSums(double[] values, int period)
    {
        var result = Enumerable.Repeat(double.NaN, values.Length).ToArray();
        var sum = BigInteger.Zero;

        for (var i = 0; i < values.Length; i++)
        {
            sum += ToSteps(values[i]);

            if (i >= period)
                sum -= ToSteps(values[i - period]);

            if (i >= period - 1)
                result[i] = FromSteps(sum) / period;
        }

        return result;
    }

    /// <summary>
    /// Returns the largest size of a value in each window of the given series.
    /// </summary>
    private static double[] WindowSizes(double[] values, int period)
    {
        var result = Enumerable.Repeat(double.NaN, values.Length).ToArray();

        for (var i = period - 1; i < values.Length; i++)
        {
            result[i] = 0;

            for (var j = i - period + 1; j <= i; j++)
                result[i] = Math.Max(result[i], Math.Abs(values[j]));
        }

        return result;
    }

    /// <summary>
    /// Returns a random series of the given kind: "prices" wander like the prices of a coin, with two
    /// decimals; "coarse" are prices with one decimal, among which equal ones and averages that equal a
    /// price are common; "changes" are of both signs around zero; "large" and "tiny" are prices of another
    /// size.
    /// </summary>
    private static double[] RandomSeries(string kind, int count, int seed)
    {
        var random = new Random(seed);
        var result = new double[count];
        var price = 250.0;

        for (var i = 0; i < count; i++)
        {
            price = Math.Max(1, price * Math.Exp(0.02 * (random.NextDouble() - 0.5)));
            result[i] = kind switch
            {
                "prices" => Math.Round(price, 2),
                "coarse" => Math.Round(150 + 3 * Math.Sin(0.001 * i) + random.NextDouble(), 1),
                "changes" => random.NextDouble() - 0.5,
                "large" => price * 1e9,
                "tiny" => price * 1e-9,
                _ => throw new ArgumentOutOfRangeException(nameof(kind)),
            };
        }

        return result;
    }

    /// <summary>
    /// Returns the largest distance between the entries of the given series, each in units of the given
    /// size of its window; entries that are not numbers must be the same ones.
    /// </summary>
    private static double LargestDistance(double[] expected, double[] actual, double[] sizes)
    {
        actual.Should().HaveCount(expected.Length);
        var result = 0.0;

        for (var i = 0; i < expected.Length; i++)
            if (double.IsFinite(expected[i]) && double.IsFinite(actual[i]))
                result = Math.Max(result, Math.Abs(actual[i] - expected[i]) / sizes[i]);
            else if (!expected[i].Equals(actual[i]))
                Assert.Fail($"Entry {i}: expected {expected[i]}, actual {actual[i]}.");

        return result;
    }

    /// <summary>
    /// Asserts that the given series are the same in every digit.
    /// </summary>
    private static void AssertSame(double[] expected, double[] actual, int from = 0, int to = int.MaxValue)
    {
        actual.Should().HaveCount(expected.Length);

        for (var i = from; i < Math.Min(to, expected.Length); i++)
            if (!expected[i].Equals(actual[i]))
                Assert.Fail($"Entry {i}: expected {expected[i]:R}, actual {actual[i]:R}.");
    }

    /// <summary>
    /// Asserts that the given bands are those of the old calculation, given the means the bands have:
    /// within the given distance (in units of the size of the window) from the entry with the given index
    /// on, and the same in every digit at the entries the given function picks.
    /// </summary>
    private static void AssertBands(BandSeries bands, double[] values, int period, double distance,
        Func<int, bool> isSame = null, int from = 0)
    {
        var deviations = DeviationsSummedAnew(values, bands.Middle, period);
        var lower = bands.Middle.Zip(deviations, (x, y) => x - 2 * y).ToArray();
        var upper = bands.Middle.Zip(deviations, (x, y) => x + 2 * y).ToArray();
        var sizes = WindowSizes(values, period);

        LargestDistance(lower[from..], bands.Lower[from..], sizes[from..]).Should().BeLessThan(distance);
        LargestDistance(upper[from..], bands.Upper[from..], sizes[from..]).Should().BeLessThan(distance);

        for (var i = 0; isSame != null && i < values.Length; i++)
            if (isSame(i) && !(lower[i].Equals(bands.Lower[i]) && upper[i].Equals(bands.Upper[i])))
                Assert.Fail($"Entry {i}: expected {lower[i]:R} and {upper[i]:R}, actual {bands.Lower[i]:R} " +
                            $"and {bands.Upper[i]:R}.");
    }

    [TestMethod]
    [DataRow("prices", 1)]
    [DataRow("prices", 2)]
    [DataRow("coarse", 5)]
    [DataRow("prices", 11)]
    [DataRow("prices", 15)]
    [DataRow("changes", 7)]
    public void MovingAverageAndBands_OfAShortPeriod_AreSummedAnewForEveryWindow(string kind, int period)
    {
        var values = RandomSeries(kind, 20000, period);
        var means = MeansSummedAnew(values, period);

        var bands = TechnicalIndicators.BollingerBands(values, period, 2);

        AssertSame(means, bands.Middle);
        AssertSame(means, TechnicalIndicators.Sma(values, period));
        AssertBands(bands, values, period, 1e-12, _ => true);
    }

    [TestMethod]
    [DataRow("prices", 16)]
    [DataRow("prices", 17)]
    [DataRow("prices", 20)]
    [DataRow("prices", 200)]
    [DataRow("prices", 1000)]
    [DataRow("coarse", 16)]
    [DataRow("coarse", 50)]
    [DataRow("changes", 20)]
    [DataRow("changes", 200)]
    [DataRow("large", 50)]
    [DataRow("tiny", 50)]
    public void MovingAverage_IsTheExactSumOfItsWindowOverThePeriod(string kind, int period)
    {
        // Arrange: a long series, so that an error that grows with every step would show.
        var values = RandomSeries(kind, 60000, period);

        // Act
        var average = TechnicalIndicators.Sma(values, period);

        // Assert: to the last digit, and so within the rounding of the sum made value by value.
        AssertSame(MeansOfExactSums(values, period), average);
        LargestDistance(MeansSummedAnew(values, period), average, WindowSizes(values, period)).Should()
            .BeLessThan(period * 1.2e-16);
    }

    [TestMethod]
    [DataRow("prices", 16)]
    [DataRow("prices", 17)]
    [DataRow("prices", 20)]
    [DataRow("prices", 200)]
    [DataRow("prices", 1000)]
    [DataRow("coarse", 50)]
    [DataRow("changes", 20)]
    [DataRow("large", 50)]
    [DataRow("tiny", 50)]
    public void Bands_AgreeWithEveryWindowSummedAnew(string kind, int period)
    {
        // Arrange
        var values = RandomSeries(kind, 60000, period);

        // Act
        var bands = TechnicalIndicators.BollingerBands(values, period, 2);

        // Assert: the last digits at most, and once per period the sums are made anew.
        AssertSame(TechnicalIndicators.Sma(values, period), bands.Middle);
        AssertBands(bands, values, period, 1e-12, x => (x + 1) % period == 0);
    }

    [TestMethod]
    [DataRow("coarse", 16, 3)]
    [DataRow("coarse", 20, 1)]
    [DataRow("coarse", 50, 17)]
    [DataRow("prices", 20, 7)]
    [DataRow("changes", 30, 11)]
    public void MovingAverage_DependsOnTheValuesOfItsWindowOnly(string kind, int period, int skipped)
    {
        // Arrange: a running bot is given the last candles only, a backtest all of them, and two backtests
        // begin at different candles. Where the price equals its average, the last digit decides what a
        // bot does, so it must not depend on where the series begins. A run of one value is in it as well.
        var values = RandomSeries(kind, 4000, period);

        for (var i = 1000; i < 1000 + 3 * period; i++)
            values[i] = values[1000];

        var whole = TechnicalIndicators.Sma(values, period);

        // Act and assert: the series from a later candle on, from within the run, and one window alone.
        foreach (var from in new[] { skipped, 1000 + period + skipped, 2000 + skipped })
            AssertSame(whole.Skip(from + period - 1).ToArray(),
                TechnicalIndicators.Sma(values.Skip(from).ToArray(), period).Skip(period - 1).ToArray());

        for (var i = period - 1; i < values.Length; i += 37)
            TechnicalIndicators.Sma(new ArraySegment<double>(values, i - period + 1, period), period)[^1].Should()
                .Be(whole[i]);

        // The bands of a series that begins later differ in their last digits at most.
        var bands = TechnicalIndicators.BollingerBands(values, period, 2);
        var later = TechnicalIndicators.BollingerBands(values.Skip(skipped).ToArray(), period, 2);
        var sizes = WindowSizes(values, period).Skip(skipped).ToArray();
        AssertSame(bands.Middle.Skip(skipped + period - 1).ToArray(), later.Middle.Skip(period - 1).ToArray());
        LargestDistance(bands.Upper.Skip(skipped).ToArray()[(period - 1)..], later.Upper[(period - 1)..],
            sizes[(period - 1)..]).Should().BeLessThan(1e-12);
    }

    [TestMethod]
    [DataRow(0.1, 16, 21)]
    [DataRow(0.7, 20, 0)]
    [DataRow(1234.57, 50, 55)]
    [DataRow(0.00012345, 17, 1)]
    [DataRow(65431.99, 200, 205)]
    public void MovingAverageAndBands_OfARunOfOneValue_AreExactlyThoseSummedAnew(double value, int period, int from)
    {
        // Arrange: prices, then a price that stays (trading was halted, say) up to the end or with prices
        // after it. The average of equal values is not always that value in the last digit, and a rule
        // that compares the price with its average depends on that digit there.
        var values = RandomSeries("prices", 5 * period + 3, period).Select(x => x * value / 250).ToArray();
        var to = from == 0 ? values.Length : from + 3 * period;

        for (var i = from; i < to; i++)
            values[i] = value;

        var means = MeansSummedAnew(values, period);
        var deviations = DeviationsSummedAnew(values, means, period);

        // Act
        var bands = TechnicalIndicators.BollingerBands(values, period, 2);

        // Assert: every window that lies in the run.
        AssertSame(means, bands.Middle, from + period - 1, to);
        AssertSame(means.Zip(deviations, (x, y) => x - 2 * y).ToArray(), bands.Lower, from + period - 1, to);
        AssertSame(means.Zip(deviations, (x, y) => x + 2 * y).ToArray(), bands.Upper, from + period - 1, to);
        AssertSame(bands.Middle, TechnicalIndicators.Sma(values, period));
    }

    [TestMethod]
    [DataRow(104.66, 63, 5)]
    [DataRow(104.66, 16, 1)]
    [DataRow(0.7474, 200, 40)]
    [DataRow(65431.99, 20, 1000)]
    public void Bands_OfARunAmongValuesNextToIt_AreExactlyThoseSummedAnew(double value, int period, int steps)
    {
        // Arrange: the values around the run differ from it by a few of the smallest steps a number can
        // make, so that the sum of squares has next to nothing to lose when the window becomes the run.
        var random = new Random(period);
        var step = Math.BitIncrement(value) - value;
        var values = Enumerable.Range(0, 6 * period).Select(_ => value + random.Next(-steps, steps + 1) * step)
            .ToArray();
        var (from, to) = (2 * period + 3, 5 * period);

        for (var i = from; i < to; i++)
            values[i] = value;

        var means = MeansSummedAnew(values, period);
        var deviations = DeviationsSummedAnew(values, means, period);

        // Act
        var bands = TechnicalIndicators.BollingerBands(values, period, 2);

        // Assert: every window that lies in the run.
        AssertSame(means, bands.Middle, from + period - 1, to);
        AssertSame(means.Zip(deviations, (x, y) => x - 2 * y).ToArray(), bands.Lower, from + period - 1, to);
        AssertSame(means.Zip(deviations, (x, y) => x + 2 * y).ToArray(), bands.Upper, from + period - 1, to);
    }

    [TestMethod]
    public void MovingAverage_OfValuesWhoseSumIsBeyondAllNumbersOnlyOnTheWay_IsTheExactOne()
    {
        // Arrange: the largest values of both signs. Summed value by value, the window that ends at the
        // entry 36 passes beyond all numbers on the way and stays there; its sum is a number, though.
        const int period = 16;
        var values = Enumerable.Repeat(1.0, 60).ToArray();
        (values[20], values[21], values[22], values[36]) = (-1e308, 1.7e308, 1e307, -1e308);

        // Act
        var average = TechnicalIndicators.Sma(values, period);

        // Assert
        MeansSummedAnew(values, period)[36].Should().Be(double.PositiveInfinity);
        average[36].Should().Be(MeansOfExactSums(values, period)[36]).And.BeApproximately(5e306, 1e305);
        AssertSame(MeansOfExactSums(values, period), average, 38);
        AssertSame(MeansOfExactSums(values, period), average, 0, 20);
    }

    [TestMethod]
    [DataRow(1e12, 1e9, 20)]
    [DataRow(1e6, 1e3, 100)]
    [DataRow(-1e9, 1e9, 33)]
    [DataRow(-1e12, 1e12, 20)]
    [DataRow(1e30, 1e-30, 20)]
    [DataRow(-1e200, 1e200, 16)]
    [DataRow(2e16, 250, 1000)]
    [DataRow(250, -3e17, 500)]
    public void MovingAverageAndBands_AfterValuesFarFromTheOthers_LoseNoDigits(double one, double other, int period)
    {
        // Arrange: values far larger or smaller than the others enter the window and leave it again.
        // Taken off a sum, a large one would take the digits of the small values with it.
        var values = RandomSeries("prices", 6 * period, period);
        values[2 * period + 1] = one;
        values[2 * period + 4] = other;

        // Act
        var bands = TechnicalIndicators.BollingerBands(values, period, 2);

        // Assert: the windows the far values have left, and those before them.
        var after = 3 * period + 4;
        var exact = MeansOfExactSums(values, period);
        AssertSame(exact, bands.Middle, 0, 2 * period + 1);
        AssertSame(exact, bands.Middle, after + 1);
        AssertSame(bands.Middle, TechnicalIndicators.Sma(values, period));
        AssertBands(bands, values, period, 1e-11, null, after + 1);

        // With them in the window the results are as good as their size allows.
        LargestDistance(MeansSummedAnew(values, period), bands.Middle, WindowSizes(values, period)).Should()
            .BeLessThan(1e-14);
        AssertBands(bands, values, period, 1e-6);
    }

    [TestMethod]
    [DataRow(16)]
    [DataRow(40)]
    public void MovingAverageAndBands_OfAPriceThatCollapses_LoseNoDigits(int period)
    {
        // Arrange: a price that loses a few percent with every candle, sixty orders of magnitude in all.
        var values = RandomSeries("prices", 2000, period);

        for (var i = 0; i < values.Length; i++)
            values[i] *= Math.Pow(0.93, i);

        // Act
        var bands = TechnicalIndicators.BollingerBands(values, period, 2);

        // Assert
        AssertSame(MeansOfExactSums(values, period), bands.Middle);
        AssertBands(bands, values, period, 1e-11);
    }

    [TestMethod]
    [DataRow(double.NaN, double.NaN)]
    [DataRow(double.PositiveInfinity, double.NaN)]
    [DataRow(double.PositiveInfinity, double.NegativeInfinity)]
    [DataRow(double.NegativeInfinity, double.NegativeInfinity)]
    [DataRow(1e308, 1e308)]
    [DataRow(1e308, -1e308)]
    public void MovingAverageAndBands_WithEntriesThatAreNoUsableNumbers_AreThoseSummedAnew(double one, double other)
    {
        // Arrange: entries that are not numbers, or so large that their sum is none, apart and within one
        // window, at the beginning and at the end.
        const int period = 16;
        var values = RandomSeries("prices", 200, 3);
        values[0] = one;
        values[40] = one;
        values[90] = one;
        values[95] = other;
        values[102] = one;
        values[150] = one;
        values[151] = one;
        values[199] = other;
        var means = MeansSummedAnew(values, period);
        var sizes = WindowSizes(values, period);

        // Act
        var bands = TechnicalIndicators.BollingerBands(values, period, 2);

        // Assert: the same entries are not numbers, in the same way, and the others are not touched by them.
        LargestDistance(means, bands.Middle, sizes).Should().BeLessThan(1e-14);
        AssertBands(bands, values, period, 1e-11);
        AssertSame(bands.Middle, TechnicalIndicators.Sma(values, period));

        var clean = Enumerable.Range(0, values.Length).Where(x => x >= period - 1 && Enumerable
            .Range(x - period + 1, period).All(y => Math.Abs(values[y]) < 1e300)).ToArray();
        var exact = MeansOfExactSums(values.Select(x => Math.Abs(x) < 1e300 ? x : 0).ToArray(), period);
        clean.Should().HaveCountGreaterThan(100, "most of the windows hold usable numbers only");
        clean.Should().OnlyContain(x => bands.Middle[x].Equals(exact[x]));
    }

    [TestMethod]
    public void MovingAverageAndBands_OfAPeriodOfTheLengthOfTheSeriesOrLonger()
    {
        var values = RandomSeries("prices", 30, 1);

        var bands = TechnicalIndicators.BollingerBands(values, 30, 2);

        bands.Middle.Take(29).Should().OnlyContain(x => double.IsNaN(x));
        bands.Middle[^1].Should().Be(MeansOfExactSums(values, 30)[^1]);
        bands.Upper[^1].Should().Be(bands.Middle[^1] + 2 * DeviationsSummedAnew(values, bands.Middle, 30)[^1]);
        TechnicalIndicators.Sma(values, 30).Should().Equal(bands.Middle);
        TechnicalIndicators.Sma(values, 31).Should().OnlyContain(x => double.IsNaN(x));
        TechnicalIndicators.BollingerBands(values, 31, 2).Lower.Should().OnlyContain(x => double.IsNaN(x));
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
