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

namespace BAnalyzerCore.TechnicalAnalysis;

/// <summary>
/// The MACD indicator: the line, its signal line and the difference between them.
/// </summary>
/// <param name="Line">Difference between the "fast" and the "slow" exponential moving averages.</param>
/// <param name="Signal">Exponential moving average of <paramref name="Line"/>.</param>
/// <param name="Histogram">Difference between <paramref name="Line"/> and <paramref name="Signal"/>.</param>
public readonly record struct MacdSeries(double[] Line, double[] Signal, double[] Histogram);

/// <summary>
/// The Bollinger Bands: a moving average with a band of a few standard deviations around it.
/// </summary>
public readonly record struct BandSeries(double[] Lower, double[] Middle, double[] Upper);

/// <summary>
/// How two series have been related to each other most recently.
/// </summary>
/// <param name="Sign">
/// "1" if the first series is above the second one at the end, "-1" if it is
/// below and "0" if they are equal there (or can't be compared).
/// </param>
/// <param name="Length">The number of the trailing entries the relation has held for.</param>
/// <param name="CrossObserved">
/// Indicates that the series were related differently before that, i.e. that
/// they have crossed within the data. Otherwise <paramref name="Length"/> is
/// merely the number of the entries that could be compared.
/// </param>
public readonly record struct Streak(int Sign, int Length, bool CrossObserved);

/// <summary>
/// The indicators of the "technical analysis": statistics of a series of prices
/// that are conventionally used to judge its trend and momentum.
/// </summary>
/// <remarks>
/// Every method returns a series of the same length as its input, so that the
/// entries of the two correspond to each other. The entries that can't be
/// calculated (there is not enough data before them) are "not a number".
/// The definitions are the conventional ones, so that the values agree with
/// what the charting software shows.
/// </remarks>
public static class TechnicalIndicators
{
    /// <summary>
    /// Returns an array of the given length filled with "not a number".
    /// </summary>
    private static double[] Blank(int length)
    {
        var result = new double[length];
        Array.Fill(result, double.NaN);

        return result;
    }

    /// <summary>
    /// Checks the arguments shared by all the indicators.
    /// </summary>
    private static void Validate(IReadOnlyList<double> values, int period, string periodName)
    {
        ArgumentNullException.ThrowIfNull(values);

        if (period <= 0)
            throw new ArgumentOutOfRangeException(periodName, period, "The period must be positive.");
    }

    /// <summary>
    /// The shortest period whose sums are made from those of the window before. Below it the mean of an
    /// array is summed anew, value by value, as fast as its sum is updated, so nothing is slower than it
    /// was. (The band, and the mean of a part of an array, would gain from a shorter period on already.)
    /// </summary>
    private const int ShortestUpdatedPeriod = 16;

    /// <summary>
    /// The share of an earlier size of it below which an updated sum is made anew: what has left the
    /// window was far larger than what remains, and has taken digits of the small values with it.
    /// </summary>
    private const double SmallestKeptShare = 1.0 / 1024;

    /// <summary>
    /// Simple moving average: the mean of the last <paramref name="period"/> values.
    /// </summary>
    public static double[] Sma(IReadOnlyList<double> values, int period)
    {
        Validate(values, period, nameof(period));

        var result = Blank(values.Count);
        Slide(values, period, result, null, null, 0);

        return result;
    }

    /// <summary>
    /// Fills the given arrays with the mean of the last <paramref name="period"/> values and, if asked
    /// for, with the band of the given number of standard deviations (of a population) around it, from
    /// the first entry that has that many values.
    /// </summary>
    /// <param name="values">The series.</param>
    /// <param name="period">The number of values of a window.</param>
    /// <param name="means">Gets the means.</param>
    /// <param name="lower">Gets the lower edge of the band, or "null" if the band is not needed.</param>
    /// <param name="upper">Gets the upper edge of the band, or "null" if the band is not needed.</param>
    /// <param name="width">The half-width of the band, in standard deviations.</param>
    private static void Slide(IReadOnlyList<double> values, int period, double[] means, double[] lower,
        double[] upper, double width)
    {
        if (period >= ShortestUpdatedPeriod)
        {
            SlideUpdating(values, period, means, lower, upper, width);
            return;
        }

        for (var i = period - 1; i < values.Count; i++)
        {
            means[i] = Sum(values, i, period) / period;

            if (lower == null)
                continue;

            var deviation = Math.Sqrt(SumSquares(values, i, period, means[i]) / period);

            lower[i] = means[i] - width * deviation;
            upper[i] = means[i] + width * deviation;
        }
    }

    /// <summary>
    /// Returns the sum of the <paramref name="period"/> values up to the one with the given index, made
    /// anew, value by value.
    /// </summary>
    private static double Sum(IReadOnlyList<double> values, int last, int period)
    {
        var result = 0.0;

        for (var i = last - period + 1; i <= last; i++)
            result += values[i];

        return result;
    }

    /// <summary>
    /// Returns the sum of the squared distances of the <paramref name="period"/> values up to the one
    /// with the given index to the given mean of theirs, made anew, value by value.
    /// </summary>
    private static double SumSquares(IReadOnlyList<double> values, int last, int period, double mean)
    {
        var result = 0.0;

        for (var i = last - period + 1; i <= last; i++)
            result += (values[i] - mean) * (values[i] - mean);

        return result;
    }

    /// <summary>
    /// Adds the given value to a sum that is kept in two parts, the sum as a number of its own and what
    /// that number is short of, so that the two together are the sum without any rounding.
    /// </summary>
    /// <remarks>
    /// The rounding error of the sum of two numbers is a number itself and can be calculated ("two-sum" of
    /// D. Knuth). The two parts hold twice the digits of one number, which is all the digits of the sum of
    /// a window unless its values differ in size by more than about twelve digits. A sum that is beyond
    /// all numbers ends up as "not a number" here, with the next value at the latest.
    /// </remarks>
    private static void Add(ref double sum, ref double rest, double value)
    {
        var total = sum + value;
        var share = total - sum;
        var error = sum - (total - share) + (value - share);

        rest += error;
        sum = total + rest;
        share = sum - total;
        rest = total - (sum - share) + (rest - share);
    }

    /// <summary>
    /// Adds the first of the given values to a sum that is kept in two parts (see <see cref="Add"/>) and
    /// takes the second one off it, with the same result as doing the one after the other.
    /// </summary>
    /// <remarks>
    /// The difference of the two values is made first, in two parts as well. It does not depend on the
    /// sum, so a step waits for half as many calculations of the step before as with two additions.
    /// </remarks>
    private static void Replace(ref double sum, ref double rest, double entering, double leaving)
    {
        var change = entering - leaving;
        var share = change - entering;
        var changeRest = entering - (change - share) + (-leaving - share);
        var total = sum + change;

        share = total - sum;
        rest += sum - (total - share) + (change - share) + changeRest;
        sum = total + rest;
        share = sum - total;
        rest = total - (sum - share) + (rest - share);
    }

    /// <summary>
    /// Does what <see cref="Slide"/> does, by making the sums of a window from those of the window before:
    /// the value that enters the window is added and the one that leaves is taken off, which costs the
    /// same for every period.
    /// </summary>
    /// <remarks>
    /// <para>The mean. The sum of the window is kept without any rounding (see <see cref="Add"/>), so the
    /// mean is the exact sum, rounded once, over the period: it depends on the values of its window alone,
    /// not on where the series begins, and a bot that is given the last candles only calculates what a
    /// backtest calculates from all of them. It is within the last digits of the sum made value by value,
    /// which rounds at every step. A sum that has lost most of the size it had since it was made anew is
    /// made anew, because values that large can have cost it digits. (A value fifteen digits smaller
    /// than the others costs a digit as well; that is not looked for, and the last digit of the means
    /// after it can then be the neighbouring one.) The mean of a run of one value is still made value by
    /// value: there the price equals its mean, what a rule decides hangs on the last digit, and it is
    /// the digit it always was. A window with a value that is not a number, and one whose sum is none, is
    /// summed value by value as well, with the same result as ever.</para>
    /// <para>The band. The sum of the squared distances to the mean is updated with rounding, so it is
    /// made anew once per period, when the window has just become a run of one value, and when it has
    /// lost most of the size it had when it was last made anew or is not a number. A value that leaves
    /// the window was in it when the sum was last made anew, so nothing large leaves unnoticed. That
    /// keeps the band within a few last digits of the one made anew for every window, and makes that of
    /// a run exactly what it was; the last digits elsewhere depend on where the series begins.</para>
    /// </remarks>
    private static void SlideUpdating(IReadOnlyList<double> values, int period, double[] means, double[] lower,
        double[] upper, double width)
    {
        var hasBand = lower != null;
        var (sum, rest, sumPeak, squares, squaresPeak) = (0.0, 0.0, 0.0, 0.0, 0.0);

        // The value before the current one, the number of the values up to the current one that are equal
        // to it without a break, and the mean of a window of such values.
        var (previous, run, runMean) = (double.NaN, 0, double.NaN);

        // The number of the values up to the current one that are numbers, without a break.
        var numbers = 0;

        // Index of the next entry whose sum of squares is made anew in any case.
        var anewAt = period - 1;

        for (var i = 0; i < values.Count; i++)
        {
            var entering = values[i];

            run = entering.Equals(previous) ? run + 1 : 1;
            numbers = double.IsFinite(entering) ? numbers + 1 : 0;
            previous = entering;

            if (i < period - 1)
                continue;

            var leaving = i >= period ? values[i - period] : double.NaN;

            // A window that has just become one of numbers only has no sum to update; one with a value
            // that is not a number has no sum at all.
            var isAnew = numbers <= period;

            if (!isAnew)
            {
                Replace(ref sum, ref rest, entering, leaving);
                sumPeak = Math.Max(sumPeak, Math.Abs(sum));
                // "Not a number" fails every comparison.
                isAnew = !(Math.Abs(sum) >= sumPeak * SmallestKeptShare);
            }

            if (isAnew && numbers >= period)
            {
                (sum, rest) = (0.0, 0.0);

                for (var j = i - period + 1; j <= i; j++)
                    Add(ref sum, ref rest, values[j]);

                sumPeak = Math.Abs(sum);
            }

            if (run == period)
                runMean = Sum(values, i, period) / period;

            var mean = run >= period ? runMean
                : numbers >= period && double.IsFinite(sum) ? sum / period
                : Sum(values, i, period) / period;

            means[i] = mean;

            if (!hasBand)
                continue;

            if (i == anewAt)
            {
                anewAt += period;
                isAnew = true;
            }

            // The sum of a window that has just become a run of one value is nothing, or the little the
            // rounding of its mean leaves; an update can't be relied on for that.
            isAnew |= run == period;

            if (!isAnew)
            {
                // The sum of the squared distances to the mean, from that of the window before. Rounding
                // can take a sum that is next to nothing below zero.
                squares += (entering - leaving) * (entering - mean + (leaving - means[i - 1]));
                isAnew = !(squares >= squaresPeak * SmallestKeptShare);
            }

            if (isAnew)
            {
                squares = SumSquares(values, i, period, mean);
                squaresPeak = squares;
            }

            var deviation = Math.Sqrt(squares / period);

            lower[i] = mean - width * deviation;
            upper[i] = mean + width * deviation;
        }
    }

    /// <summary>
    /// Exponential moving average with the smoothing factor of 2 / (period + 1).
    /// It starts from the simple average of the first <paramref name="period"/> values.
    /// </summary>
    public static double[] Ema(IReadOnlyList<double> values, int period)
    {
        Validate(values, period, nameof(period));

        var result = Blank(values.Count);

        if (values.Count < period)
            return result;

        var factor = 2.0 / (period + 1);
        var average = 0.0;

        for (var i = 0; i < period; i++)
            average += values[i];

        average /= period;
        result[period - 1] = average;

        for (var i = period; i < values.Count; i++)
        {
            average += (values[i] - average) * factor;
            result[i] = average;
        }

        return result;
    }

    /// <summary>
    /// Moving average convergence/divergence.
    /// </summary>
    /// <param name="values">The series of prices.</param>
    /// <param name="fastPeriod">Period of the "fast" exponential moving average.</param>
    /// <param name="slowPeriod">Period of the "slow" exponential moving average.</param>
    /// <param name="signalPeriod">Period of the exponential moving average of the line.</param>
    public static MacdSeries Macd(IReadOnlyList<double> values, int fastPeriod = 12, int slowPeriod = 26,
        int signalPeriod = 9)
    {
        Validate(values, fastPeriod, nameof(fastPeriod));
        Validate(values, slowPeriod, nameof(slowPeriod));
        Validate(values, signalPeriod, nameof(signalPeriod));

        if (fastPeriod >= slowPeriod)
            throw new ArgumentException("The fast period must be shorter than the slow one.", nameof(fastPeriod));

        var count = values.Count;
        var line = Blank(count);
        var signal = Blank(count);
        var histogram = Blank(count);

        var fast = Ema(values, fastPeriod);
        var slow = Ema(values, slowPeriod);

        // The line exists from the moment the slow average does.
        var start = slowPeriod - 1;

        if (count <= start)
            return new MacdSeries(line, signal, histogram);

        for (var i = start; i < count; i++)
            line[i] = fast[i] - slow[i];

        // The signal line is the average of the line alone, i.e. of the part of it that exists.
        var lineSignal = Ema(new ArraySegment<double>(line, start, count - start), signalPeriod);

        for (var i = start; i < count; i++)
        {
            signal[i] = lineSignal[i - start];
            histogram[i] = line[i] - signal[i];
        }

        return new MacdSeries(line, signal, histogram);
    }

    /// <summary>
    /// Bollinger Bands: the simple moving average of the last <paramref name="period"/>
    /// values and the band of <paramref name="width"/> standard deviations around it.
    /// </summary>
    /// <remarks>
    /// The standard deviation is the one of a population (divided by the number
    /// of the values, not by one less), as the author of the indicator defines it.
    /// </remarks>
    public static BandSeries BollingerBands(IReadOnlyList<double> values, int period = 20, double width = 2)
    {
        Validate(values, period, nameof(period));

        var middle = Blank(values.Count);
        var lower = Blank(values.Count);
        var upper = Blank(values.Count);
        Slide(values, period, middle, lower, upper, width);

        return new BandSeries(lower, middle, upper);
    }

    /// <summary>
    /// Relative strength index (from 0 to 100) with the smoothing of its author, J. W. Wilder.
    /// </summary>
    /// <remarks>
    /// A series that has not changed at all within the period has neither
    /// gains nor losses to compare; the index is reported as 50 then.
    /// </remarks>
    public static double[] Rsi(IReadOnlyList<double> values, int period = 14)
    {
        Validate(values, period, nameof(period));

        var result = Blank(values.Count);

        if (values.Count <= period)
            return result;

        var gain = 0.0;
        var loss = 0.0;

        // The first averages are the plain ones of the first "period" changes.
        for (var i = 1; i <= period; i++)
        {
            var change = values[i] - values[i - 1];

            if (change > 0) gain += change;
            else loss -= change;
        }

        gain /= period;
        loss /= period;
        result[period] = ToIndex(gain, loss);

        for (var i = period + 1; i < values.Count; i++)
        {
            var change = values[i] - values[i - 1];

            gain = (gain * (period - 1) + Math.Max(change, 0)) / period;
            loss = (loss * (period - 1) + Math.Max(-change, 0)) / period;
            result[i] = ToIndex(gain, loss);
        }

        return result;
    }

    /// <summary>
    /// Converts the average gain and the average loss into the relative strength index.
    /// </summary>
    private static double ToIndex(double gain, double loss)
    {
        if (loss <= 0)
            return gain > 0 ? 100 : 50;

        return 100 - 100 / (1 + gain / loss);
    }

    /// <summary>
    /// Tells how the given series are related to each other at their end and
    /// for how long: for example, that the first one has been above the second
    /// one for the last five entries, having been below it before.
    /// </summary>
    /// <param name="first">The first series.</param>
    /// <param name="second">The second series.</param>
    /// <param name="tolerance">
    /// The largest difference between two values that still counts as none.
    /// Without it the rounding errors decide which of two series that are
    /// equal in fact (the averages of a price that does not move) is "above".
    /// </param>
    public static Streak LastStreak(IReadOnlyList<double> first, IReadOnlyList<double> second,
        double tolerance = 0)
    {
        ArgumentNullException.ThrowIfNull(first);
        ArgumentNullException.ThrowIfNull(second);

        if (first.Count != second.Count)
            throw new ArgumentException("The series must be of the same length.", nameof(second));

        // "0" stands for both "equal" and "can't be compared".
        int SignAt(int index)
        {
            var difference = first[index] - second[index];

            return double.IsNaN(difference) || Math.Abs(difference) <= tolerance ? 0 : Math.Sign(difference);
        }

        var last = first.Count - 1;

        if (last < 0 || SignAt(last) == 0)
            return new Streak(0, 0, false);

        var sign = SignAt(last);
        var length = 1;

        for (var i = last - 1; i >= 0; i--)
        {
            var current = SignAt(i);

            if (current == sign)
            {
                length++;
                continue;
            }

            // The relation was different here, unless there is simply nothing to compare.
            var comparable = !double.IsNaN(first[i] - second[i]);

            return new Streak(sign, length, comparable);
        }

        return new Streak(sign, length, false);
    }
}
