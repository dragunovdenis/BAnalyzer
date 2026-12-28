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
    /// Simple moving average: the mean of the last <paramref name="period"/> values.
    /// </summary>
    public static double[] Sma(IReadOnlyList<double> values, int period)
    {
        Validate(values, period, nameof(period));

        var result = Blank(values.Count);

        for (var i = period - 1; i < values.Count; i++)
        {
            // Summed anew for every window: a running sum is faster but
            // accumulates the rounding errors, and the series are short.
            var sum = 0.0;

            for (var j = i - period + 1; j <= i; j++)
                sum += values[j];

            result[i] = sum / period;
        }

        return result;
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

        var middle = Sma(values, period);
        var lower = Blank(values.Count);
        var upper = Blank(values.Count);

        for (var i = period - 1; i < values.Count; i++)
        {
            var sumOfSquares = 0.0;

            for (var j = i - period + 1; j <= i; j++)
                sumOfSquares += (values[j] - middle[i]) * (values[j] - middle[i]);

            var deviation = Math.Sqrt(sumOfSquares / period);

            lower[i] = middle[i] - width * deviation;
            upper[i] = middle[i] + width * deviation;
        }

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
