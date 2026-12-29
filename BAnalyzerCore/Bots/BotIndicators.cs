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

namespace BAnalyzerCore.Bots;

/// <summary>
/// A number that is calculated for every candle from that candle and the ones before it,
/// and that a bot watches (see <see cref="LadderSetup"/>).
/// </summary>
public interface IBotIndicator
{
    /// <summary>
    /// What the value is, in words, e.g. "the price against its average of 20 candles, in percent".
    /// </summary>
    string Description { get; }

    /// <summary>
    /// The number of candles the indicator needs before the candle of the first decision of a bot (the last
    /// candle before the tested period), so that its values within the period do not depend on where the
    /// history starts. A backtest gives the indicator that many candles and no more.
    /// </summary>
    int WarmUp { get; }

    /// <summary>
    /// The open time (UTC) of the first candle a bot on this indicator may be tested on, or "null" if it may
    /// be tested on any. What was fitted to a part of the history must not be tested on that part.
    /// </summary>
    DateTime? AvailableFrom { get; }

    /// <summary>
    /// "True" if the indicator is the price itself. A bot on it has orders waiting at its levels and trades
    /// when a candle reaches one; a bot on any other indicator decides and trades at the close of a candle.
    /// </summary>
    bool TradesAtLevel { get; }

    /// <summary>
    /// Returns the value of the indicator for each candle ("not a number" where it has none). The value for
    /// a candle must depend on that candle and the ones before it only.
    /// </summary>
    /// <param name="closes">The closing prices of the candles, the oldest first. A backtest passes the last
    /// candles of its history: the tested period and <see cref="WarmUp"/> + 1 candles before it.</param>
    double[] Compute(IReadOnlyList<double> closes);
}

/// <summary>
/// The price itself.
/// </summary>
public sealed class PriceIndicator : IBotIndicator
{
    /// <inheritdoc/>
    public string Description => "the price";

    /// <inheritdoc/>
    public int WarmUp => 0;

    /// <inheritdoc/>
    public DateTime? AvailableFrom => null;

    /// <inheritdoc/>
    public bool TradesAtLevel => true;

    /// <inheritdoc/>
    public double[] Compute(IReadOnlyList<double> closes)
    {
        ArgumentNullException.ThrowIfNull(closes);
        return closes.ToArray();
    }
}

/// <summary>
/// How far the price is above its simple moving average, in percent of the average.
/// It is positive exactly when the price is above the average.
/// </summary>
public sealed class PriceAgainstAverageIndicator : IBotIndicator
{
    /// <summary>
    /// The period of the average.
    /// </summary>
    private readonly int _period;

    /// <summary>
    /// Constructor.
    /// </summary>
    public PriceAgainstAverageIndicator(int period)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(period, 1);
        _period = period;
    }

    /// <inheritdoc/>
    public string Description => $"the price against its average of {_period} candles, in percent";

    /// <inheritdoc/>
    public int WarmUp => _period;

    /// <inheritdoc/>
    public DateTime? AvailableFrom => null;

    /// <inheritdoc/>
    public bool TradesAtLevel => false;

    /// <inheritdoc/>
    public double[] Compute(IReadOnlyList<double> closes)
    {
        ArgumentNullException.ThrowIfNull(closes);

        var average = TechnicalIndicators.Sma(closes, _period);
        var result = new double[closes.Count];

        // "Not a number" before the average exists.
        for (var i = 0; i < result.Length; i++)
            result[i] = 100 * (closes[i] - average[i]) / average[i];

        return result;
    }
}

/// <summary>
/// How far the short simple moving average of the price is above the long one, in percent of the long one.
/// It is positive exactly when the short average is above the long one.
/// </summary>
public sealed class AveragesIndicator : IBotIndicator
{
    /// <summary>
    /// The period of the short average.
    /// </summary>
    private readonly int _shortPeriod;

    /// <summary>
    /// The period of the long average.
    /// </summary>
    private readonly int _longPeriod;

    /// <summary>
    /// Constructor.
    /// </summary>
    public AveragesIndicator(int shortPeriod, int longPeriod)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(shortPeriod, 1);

        if (shortPeriod >= longPeriod)
            throw new ArgumentException("The short period must be shorter than the long one.", nameof(shortPeriod));

        _shortPeriod = shortPeriod;
        _longPeriod = longPeriod;
    }

    /// <inheritdoc/>
    public string Description =>
        $"the average of {_shortPeriod} candles against the average of {_longPeriod}, in percent";

    /// <inheritdoc/>
    public int WarmUp => _longPeriod;

    /// <inheritdoc/>
    public DateTime? AvailableFrom => null;

    /// <inheritdoc/>
    public bool TradesAtLevel => false;

    /// <inheritdoc/>
    public double[] Compute(IReadOnlyList<double> closes)
    {
        ArgumentNullException.ThrowIfNull(closes);

        var shortAverage = TechnicalIndicators.Sma(closes, _shortPeriod);
        var longAverage = TechnicalIndicators.Sma(closes, _longPeriod);
        var result = new double[closes.Count];

        for (var i = 0; i < result.Length; i++)
            result[i] = 100 * (shortAverage[i] - longAverage[i]) / longAverage[i];

        return result;
    }
}

/// <summary>
/// The MACD line minus its signal line, in percent of the price. It is positive exactly when the MACD line
/// is above the signal line; the division by the price makes its size comparable between coins.
/// </summary>
public sealed class MacdIndicator : IBotIndicator
{
    /// <summary>
    /// How many times its periods the indicator needs before the tested period. The averages are
    /// exponential, so what they are started with never leaves them completely; after this many periods
    /// what is left is too small to matter.
    /// </summary>
    private const int SettlingFactor = 5;

    /// <summary>
    /// The period of the fast average.
    /// </summary>
    private readonly int _fastPeriod;

    /// <summary>
    /// The period of the slow average.
    /// </summary>
    private readonly int _slowPeriod;

    /// <summary>
    /// The period of the signal line.
    /// </summary>
    private readonly int _signalPeriod;

    /// <summary>
    /// Constructor.
    /// </summary>
    public MacdIndicator(int fastPeriod, int slowPeriod, int signalPeriod)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(fastPeriod, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(signalPeriod, 1);

        if (fastPeriod >= slowPeriod)
            throw new ArgumentException("The fast period must be shorter than the slow one.", nameof(fastPeriod));

        _fastPeriod = fastPeriod;
        _slowPeriod = slowPeriod;
        _signalPeriod = signalPeriod;
    }

    /// <inheritdoc/>
    public string Description => $"the MACD({_fastPeriod},{_slowPeriod}) line against its signal line " +
                                 $"of {_signalPeriod} candles, in percent of the price";

    /// <inheritdoc/>
    public int WarmUp => SettlingFactor * (_slowPeriod + _signalPeriod);

    /// <inheritdoc/>
    public DateTime? AvailableFrom => null;

    /// <inheritdoc/>
    public bool TradesAtLevel => false;

    /// <inheritdoc/>
    public double[] Compute(IReadOnlyList<double> closes)
    {
        ArgumentNullException.ThrowIfNull(closes);

        var macd = TechnicalIndicators.Macd(closes, _fastPeriod, _slowPeriod, _signalPeriod);
        var result = new double[closes.Count];

        for (var i = 0; i < result.Length; i++)
            result[i] = 100 * (macd.Line[i] - macd.Signal[i]) / closes[i];

        return result;
    }
}

/// <summary>
/// Where the price is within its Bollinger band: 0 at the lower band, 1 at the upper one. It is below 0
/// exactly when the price is below the lower band, and above 1 exactly when it is above the upper one.
/// </summary>
public sealed class BandPositionIndicator : IBotIndicator
{
    /// <summary>
    /// The period of the moving average in the middle of the band.
    /// </summary>
    private readonly int _period;

    /// <summary>
    /// The half-width of the band in standard deviations.
    /// </summary>
    private readonly double _width;

    /// <summary>
    /// Constructor.
    /// </summary>
    public BandPositionIndicator(int period, double width)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(period, 1);

        if (!(double.IsFinite(width) && width > 0))
            throw new ArgumentOutOfRangeException(nameof(width), width, "The width must be positive.");

        _period = period;
        _width = width;
    }

    /// <inheritdoc/>
    public string Description => FormattableString.Invariant(
        $"the place of the price in its Bollinger band ({_period} candles, {_width} deviations): ") +
        "0 at the lower band, 1 at the upper one";

    /// <inheritdoc/>
    /// <remarks>
    /// One candle less than the period: the candle of the first decision is the last one of the first band.
    /// </remarks>
    public int WarmUp => _period - 1;

    /// <inheritdoc/>
    public DateTime? AvailableFrom => null;

    /// <inheritdoc/>
    public bool TradesAtLevel => false;

    /// <inheritdoc/>
    public double[] Compute(IReadOnlyList<double> closes)
    {
        ArgumentNullException.ThrowIfNull(closes);

        var bands = TechnicalIndicators.BollingerBands(closes, _period, _width);
        var result = new double[closes.Count];

        for (var i = 0; i < result.Length; i++)
            result[i] = GetPosition(closes[i], bands.Lower[i], bands.Upper[i]);

        return result;
    }

    /// <summary>
    /// Returns the place of the given price in the given band.
    /// </summary>
    internal static double GetPosition(double price, double lower, double upper)
    {
        if (double.IsNaN(lower) || double.IsNaN(upper))
            return double.NaN;

        // In a band without width (a price that did not move) the price is neither low nor high.
        if (!(upper > lower))
            return price < lower ? double.BitDecrement(0) : price > upper ? double.BitIncrement(1) : 0.5;

        var position = (price - lower) / (upper - lower);

        // The rounding of the division must not move a price across a band.
        if (price < lower)
            return Math.Min(position, double.BitDecrement(0));

        if (price > upper)
            return Math.Max(position, double.BitIncrement(1));

        return Math.Clamp(position, 0, 1);
    }
}

/// <summary>
/// The relative strength index of the price: from 0 (the price only fell lately) to 100 (it only rose).
/// </summary>
public sealed class RsiIndicator : IBotIndicator
{
    /// <summary>
    /// How many times its period the indicator needs before the tested period. Its averages of the rises
    /// and of the falls are smoothed ones, so what they are started with never leaves them completely;
    /// after this many periods what is left is too small to matter.
    /// </summary>
    private const int SettlingFactor = 10;

    /// <summary>
    /// The period of the index.
    /// </summary>
    private readonly int _period;

    /// <summary>
    /// Constructor.
    /// </summary>
    public RsiIndicator(int period)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(period, 1);
        _period = period;
    }

    /// <inheritdoc/>
    public string Description => $"the RSI of {_period} candles, from 0 to 100";

    /// <inheritdoc/>
    public int WarmUp => SettlingFactor * _period;

    /// <inheritdoc/>
    public DateTime? AvailableFrom => null;

    /// <inheritdoc/>
    public bool TradesAtLevel => false;

    /// <inheritdoc/>
    public double[] Compute(IReadOnlyList<double> closes)
    {
        ArgumentNullException.ThrowIfNull(closes);
        return TechnicalIndicators.Rsi(closes, _period);
    }
}

/// <summary>
/// The probability a model gives the next candle of closing higher. The model was fitted to a part of
/// the history, so the indicator must not be tested on that part.
/// </summary>
public sealed class ProbabilityIndicator : IBotIndicator
{
    /// <summary>
    /// The probability that the next candle closes higher, for each candle of the history.
    /// </summary>
    private readonly double[] _probabilities;

    /// <summary>
    /// Constructor.
    /// </summary>
    /// <param name="probabilities">For each candle of the history a bot is going to be replayed on, the
    /// probability that the next candle closes higher ("not a number" if there is no prediction).
    /// The indicator is asked for the last candles of that history, however many.</param>
    /// <param name="availableFrom">The open time of the first candle the model has not been fitted to.</param>
    public ProbabilityIndicator(IReadOnlyList<double> probabilities, DateTime? availableFrom)
    {
        ArgumentNullException.ThrowIfNull(probabilities);

        _probabilities = probabilities.ToArray();
        AvailableFrom = availableFrom;
    }

    /// <inheritdoc/>
    public string Description => "the probability the network gives the next candle of closing higher";

    /// <inheritdoc/>
    public int WarmUp => 0;

    /// <inheritdoc/>
    public DateTime? AvailableFrom { get; }

    /// <inheritdoc/>
    public bool TradesAtLevel => false;

    /// <summary>
    /// Returns "true" if there is a prediction for the candle that follows the one with the given index
    /// of the history.
    /// </summary>
    public bool HasPrediction(int index) =>
        index >= 0 && index < _probabilities.Length && !double.IsNaN(_probabilities[index]);

    /// <inheritdoc/>
    public double[] Compute(IReadOnlyList<double> closes)
    {
        ArgumentNullException.ThrowIfNull(closes);

        // The probabilities are those of the whole history; the candles are the last ones of it.
        if (closes.Count > _probabilities.Length)
            throw new ArgumentException("The probabilities were calculated for another history.", nameof(closes));

        return _probabilities.Skip(_probabilities.Length - closes.Count).ToArray();
    }
}
