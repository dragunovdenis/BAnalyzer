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

using BAnalyzerCore.Bots;
using BAnalyzerCore.TechnicalAnalysis;

namespace BAnalyzerCoreTest;

/// <summary>
/// A trading rule as the backtester knew it before its bots became ladders: after each candle it either
/// holds the coin or holds USDT, with everything it has. The rules are kept here, unchanged, as what the
/// presets of the bots are compared with.
/// </summary>
public interface IReferenceStrategy
{
    /// <summary>
    /// Name of the strategy, e.g. "SMA(20)".
    /// </summary>
    string Name { get; }

    /// <summary>
    /// The rule in words.
    /// </summary>
    string Rule { get; }

    /// <summary>
    /// The number of candles the strategy needs before the candle of its first decision (the last candle
    /// before the tested period), so that its decisions within the period do not depend on where the
    /// history starts. A backtest gives the strategy that many candles and no more.
    /// </summary>
    int WarmUp { get; }

    /// <summary>
    /// The open time (UTC) of the first candle the strategy may be tested on, or "null" if it may be
    /// tested on any. A strategy that was fitted to a part of the history must not be tested on that part.
    /// </summary>
    DateTime? AvailableFrom { get; }

    /// <summary>
    /// Returns, for each candle, whether the coin is held after the candle has closed. The decision
    /// for a candle must depend on that candle and the ones before it only.
    /// </summary>
    /// <param name="closes">The closing prices of the candles, the oldest first. A backtest passes the
    /// last candles of its history: the tested period and <see cref="WarmUp"/> + 1 candles before it.</param>
    bool[] Decide(IReadOnlyList<double> closes);
}

/// <summary>
/// Buys at the start and never sells: the yardstick of the other strategies.
/// </summary>
public sealed class BuyAndHoldStrategy : IReferenceStrategy
{
    /// <inheritdoc/>
    public string Name => "Buy and hold";

    /// <inheritdoc/>
    public string Rule => "Buys at the start and never sells.";

    /// <inheritdoc/>
    public int WarmUp => 0;

    /// <inheritdoc/>
    public DateTime? AvailableFrom => null;

    /// <inheritdoc/>
    public bool[] Decide(IReadOnlyList<double> closes)
    {
        ArgumentNullException.ThrowIfNull(closes);

        var result = new bool[closes.Count];
        Array.Fill(result, true);
        return result;
    }
}

/// <summary>
/// Holds the coin while its price is above its simple moving average.
/// </summary>
public sealed class MovingAverageStrategy : IReferenceStrategy
{
    /// <summary>
    /// The period of the moving average.
    /// </summary>
    private readonly int _period;

    /// <summary>
    /// Constructor.
    /// </summary>
    /// <param name="period">The period of the moving average.</param>
    public MovingAverageStrategy(int period = 20)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(period, 1);
        _period = period;
    }

    /// <inheritdoc/>
    public string Name => $"SMA({_period})";

    /// <inheritdoc/>
    public string Rule => $"Holds the coin while the price is above its average of the last {_period} candles.";

    /// <inheritdoc/>
    public int WarmUp => _period;

    /// <inheritdoc/>
    public DateTime? AvailableFrom => null;

    /// <inheritdoc/>
    public bool[] Decide(IReadOnlyList<double> closes)
    {
        ArgumentNullException.ThrowIfNull(closes);

        var average = TechnicalIndicators.Sma(closes, _period);
        var result = new bool[closes.Count];

        // A comparison with "not a number" is false: no position before the average exists.
        for (var i = 0; i < result.Length; i++)
            result[i] = closes[i] > average[i];

        return result;
    }
}

/// <summary>
/// Holds the coin while its short moving average is above the long one.
/// </summary>
public sealed class CrossoverStrategy : IReferenceStrategy
{
    /// <summary>
    /// The period of the short moving average.
    /// </summary>
    private readonly int _shortPeriod;

    /// <summary>
    /// The period of the long moving average.
    /// </summary>
    private readonly int _longPeriod;

    /// <summary>
    /// Constructor.
    /// </summary>
    /// <param name="shortPeriod">The period of the short moving average.</param>
    /// <param name="longPeriod">The period of the long moving average.</param>
    public CrossoverStrategy(int shortPeriod = 20, int longPeriod = 50)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(shortPeriod, 1);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(longPeriod, shortPeriod);

        _shortPeriod = shortPeriod;
        _longPeriod = longPeriod;
    }

    /// <inheritdoc/>
    public string Name => $"SMA({_shortPeriod}/{_longPeriod}) crossover";

    /// <inheritdoc/>
    public string Rule => $"Holds the coin while the average of the last {_shortPeriod} candles " +
                          $"is above the average of the last {_longPeriod}.";

    /// <inheritdoc/>
    public int WarmUp => _longPeriod;

    /// <inheritdoc/>
    public DateTime? AvailableFrom => null;

    /// <inheritdoc/>
    public bool[] Decide(IReadOnlyList<double> closes)
    {
        ArgumentNullException.ThrowIfNull(closes);

        var shortAverage = TechnicalIndicators.Sma(closes, _shortPeriod);
        var longAverage = TechnicalIndicators.Sma(closes, _longPeriod);
        var result = new bool[closes.Count];

        for (var i = 0; i < result.Length; i++)
            result[i] = shortAverage[i] > longAverage[i];

        return result;
    }
}

/// <summary>
/// Holds the coin while the MACD line is above its signal line.
/// </summary>
public sealed class MacdStrategy : IReferenceStrategy
{
    /// <summary>
    /// The period of the fast exponential average.
    /// </summary>
    private readonly int _fastPeriod;

    /// <summary>
    /// The period of the slow exponential average.
    /// </summary>
    private readonly int _slowPeriod;

    /// <summary>
    /// The period of the signal line.
    /// </summary>
    private readonly int _signalPeriod;

    /// <summary>
    /// Constructor.
    /// </summary>
    /// <param name="fastPeriod">The period of the fast exponential average.</param>
    /// <param name="slowPeriod">The period of the slow exponential average.</param>
    /// <param name="signalPeriod">The period of the signal line.</param>
    public MacdStrategy(int fastPeriod = 12, int slowPeriod = 26, int signalPeriod = 9)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(fastPeriod, 1);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(slowPeriod, fastPeriod);
        ArgumentOutOfRangeException.ThrowIfLessThan(signalPeriod, 1);

        _fastPeriod = fastPeriod;
        _slowPeriod = slowPeriod;
        _signalPeriod = signalPeriod;
    }

    /// <inheritdoc/>
    public string Name => $"MACD({_fastPeriod},{_slowPeriod},{_signalPeriod})";

    /// <inheritdoc/>
    public string Rule => "Holds the coin while the MACD line is above its signal line.";

    /// <summary>
    /// How many times the periods of the averages the history has to be for the averages
    /// to have forgotten the value they started from.
    /// </summary>
    private const int SettlingFactor = 5;

    /// <inheritdoc/>
    /// <remarks>
    /// An exponential average starts from a simple one and approaches the value it would have had
    /// with an endless history; after a few periods the difference no longer matters.
    /// </remarks>
    public int WarmUp => SettlingFactor * (_slowPeriod + _signalPeriod);

    /// <inheritdoc/>
    public DateTime? AvailableFrom => null;

    /// <inheritdoc/>
    public bool[] Decide(IReadOnlyList<double> closes)
    {
        ArgumentNullException.ThrowIfNull(closes);

        var macd = TechnicalIndicators.Macd(closes, _fastPeriod, _slowPeriod, _signalPeriod);
        var result = new bool[closes.Count];

        for (var i = 0; i < result.Length; i++)
            result[i] = macd.Line[i] > macd.Signal[i];

        return result;
    }
}

/// <summary>
/// Buys when the price falls below the lower Bollinger band and sells when it rises above the upper one.
/// </summary>
/// <remarks>
/// Between the bands it keeps what it has, so what it holds depends on what happened before; at the
/// beginning of the candles it is given it holds USDT. In a backtest those begin <see cref="WarmUp"/> + 1
/// candles before the tested period, which is exactly what the first bands need: the strategy starts
/// without the coin, and the first thing it decides on is the last candle before the period.
/// </remarks>
public sealed class BollingerStrategy : IReferenceStrategy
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
    /// <param name="period">The period of the moving average in the middle of the band.</param>
    /// <param name="width">The half-width of the band in standard deviations.</param>
    public BollingerStrategy(int period = 20, double width = 2)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(period, 1);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);

        _period = period;
        _width = width;
    }

    /// <inheritdoc/>
    public string Name => FormattableString.Invariant($"Bollinger({_period},{_width})");

    /// <inheritdoc/>
    public string Rule => "Buys when the price closes below the lower Bollinger band " +
                          "and sells when it closes above the upper one.";

    /// <inheritdoc/>
    /// <remarks>
    /// One candle less than the period: the candle of the first decision is the last one of the first
    /// bands. With more candles the strategy could already hold the coin when it decides first.
    /// </remarks>
    public int WarmUp => _period - 1;

    /// <inheritdoc/>
    public DateTime? AvailableFrom => null;

    /// <inheritdoc/>
    public bool[] Decide(IReadOnlyList<double> closes)
    {
        ArgumentNullException.ThrowIfNull(closes);

        var bands = TechnicalIndicators.BollingerBands(closes, _period, _width);
        var result = new bool[closes.Count];
        var holding = false;

        for (var i = 0; i < result.Length; i++)
        {
            // Between the bands (and before they exist) the position stays as it is.
            if (closes[i] < bands.Lower[i])
                holding = true;
            else if (closes[i] > bands.Upper[i])
                holding = false;

            result[i] = holding;
        }

        return result;
    }
}

/// <summary>
/// Holds the coin after each candle for which the given probability that the next one closes higher
/// exceeds a threshold. The probabilities are those of a model that was fitted to a part of the history.
/// </summary>
public sealed class ProbabilityStrategy : IReferenceStrategy
{
    /// <summary>
    /// The probability that the next candle closes higher, for each candle.
    /// </summary>
    private readonly double[] _probabilities;

    /// <summary>
    /// The probability above which the coin is held.
    /// </summary>
    private readonly double _threshold;

    /// <summary>
    /// Constructor.
    /// </summary>
    /// <param name="name">Name of the strategy.</param>
    /// <param name="probabilities">For each candle of the history the strategy is going to be replayed on,
    /// the probability that the next candle closes higher ("not a number" if there is no prediction).
    /// The strategy decides on the last candles of that history, however many it is given.</param>
    /// <param name="threshold">The probability above which the coin is held.</param>
    /// <param name="availableFrom">The open time of the first candle the model has not been fitted to.</param>
    public ProbabilityStrategy(string name, IReadOnlyList<double> probabilities, double threshold,
        DateTime? availableFrom)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(probabilities);

        if (!(threshold >= 0 && threshold < 1))
            throw new ArgumentOutOfRangeException(nameof(threshold), threshold, "The threshold must be in [0, 1).");

        Name = name;
        _probabilities = probabilities.ToArray();
        _threshold = threshold;
        AvailableFrom = availableFrom;
    }

    /// <inheritdoc/>
    public string Name { get; }

    /// <inheritdoc/>
    public string Rule => "Holds the coin after each candle for which the network gives the next one a " +
                          FormattableString.Invariant($"probability above {_threshold:0.##} of closing higher.");

    /// <inheritdoc/>
    public int WarmUp => 0;

    /// <inheritdoc/>
    public DateTime? AvailableFrom { get; }

    /// <summary>
    /// Returns "true" if there is a prediction for the candle that follows the one with the given index.
    /// </summary>
    public bool HasPrediction(int index) =>
        index >= 0 && index < _probabilities.Length && !double.IsNaN(_probabilities[index]);

    /// <inheritdoc/>
    public bool[] Decide(IReadOnlyList<double> closes)
    {
        ArgumentNullException.ThrowIfNull(closes);

        // The probabilities are those of the whole history; the candles are the last ones of it.
        if (closes.Count > _probabilities.Length)
            throw new ArgumentException("The probabilities were calculated for another history.", nameof(closes));

        // Without a prediction ("not a number") there is no reason to hold the coin.
        return _probabilities.Skip(_probabilities.Length - closes.Count).Select(x => x > _threshold).ToArray();
    }
}

/// <summary>
/// The strategies every backtest ran, and what makes them comparable with the bots.
/// </summary>
public static class ReferenceStrategies
{
    /// <summary>
    /// Returns the strategies that need nothing but the prices, with their conventional parameters.
    /// </summary>
    public static IReadOnlyList<IReferenceStrategy> CreateStandard() =>
    [
        new BuyAndHoldStrategy(), new MovingAverageStrategy(), new CrossoverStrategy(), new MacdStrategy(),
        new BollingerStrategy(),
    ];

    /// <summary>
    /// An indicator that is 1 after the candles the given strategy holds the coin after, and 0 otherwise.
    /// </summary>
    private sealed class DecisionIndicator(IReferenceStrategy strategy) : IBotIndicator
    {
        public string Description => strategy.Name;
        public int WarmUp => strategy.WarmUp;
        public DateTime? AvailableFrom => strategy.AvailableFrom;
        public bool TradesAtLevel => false;

        public double[] Compute(IReadOnlyList<double> closes) =>
            strategy.Decide(closes)?.Select(x => x ? 1.0 : 0.0).ToArray();
    }

    /// <summary>
    /// Returns the bot that does what the given strategy decides: one step that holds the coin
    /// after the candles the strategy holds it after.
    /// </summary>
    public static LadderSetup ToBot(IReferenceStrategy strategy) => new(strategy.Name, strategy.Rule,
        new DecisionIndicator(strategy), LadderDirection.Trend, [new LadderStep(0.5, 0.5)]);

    /// <summary>
    /// What a strategy made, as the engine calculated it before its bots became ladders.
    /// </summary>
    /// <param name="Equity">The value of the account after each candle of the period.</param>
    /// <param name="Trades">The number of purchases and sales.</param>
    /// <param name="CandlesHeld">The number of candles of the period the coin was held during.</param>
    public sealed record Outcome(double[] Equity, int Trades, int CandlesHeld);

    /// <summary>
    /// Replays the given decisions the way the engine did before its bots became ladders: everything
    /// into the coin or out of it at the close, the fee taken from what is received.
    /// </summary>
    /// <param name="closes">The closing prices; a candle without trading repeats the price before it.</param>
    /// <param name="tradable">"True" for the candles with trading.</param>
    /// <param name="first">Index of the first candle of the period.</param>
    /// <param name="decisions">Whether the coin is held after each candle.</param>
    /// <param name="feeRate">The fee.</param>
    public static Outcome Replay(double[] closes, bool[] tradable, int first, bool[] decisions, double feeRate)
    {
        var last = closes.Length - 1;
        var afterFee = 1 - feeRate;
        var equity = new double[closes.Length - first];
        var holding = tradable[first - 1] && decisions[first - 1];
        var value = holding ? afterFee : 1.0;
        var trades = holding ? 1 : 0;
        var candlesHeld = 0;

        for (var i = first; i <= last; i++)
        {
            if (holding)
            {
                value *= closes[i] / closes[i - 1];
                candlesHeld++;
            }

            if (i < last && tradable[i] && decisions[i] != holding)
            {
                holding = decisions[i];
                value *= afterFee;
                trades++;
            }

            equity[i - first] = value;
        }

        return new Outcome(equity, trades, candlesHeld);
    }
}
