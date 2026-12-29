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

using BAnalyzerCore.Backtest;
using BAnalyzerCore.DataStructures;
using BAnalyzerCore.Prediction;

namespace BAnalyzerCore.Bots;

/// <summary>
/// Buys at the start and never sells.
/// </summary>
public sealed class BuyAndHoldPreset : BotPreset
{
    /// <inheritdoc/>
    public override string Id => "hold";

    /// <inheritdoc/>
    public override string Name => "Buy and hold";

    /// <inheritdoc/>
    public override BotPresetHelp Help { get; } = new(
        "Buys the coin with everything at the start of the period and never sells. Its result is the change " +
        "of the price itself, less one fee.",
        "It is not meant to win: it is the yardstick. A bot that trades is worth its fees only if it does " +
        "better than this one, or loses clearly less when the price falls.",
        "It follows the price all the way down. In a falling market every bot that is out of the coin " +
        "part of the time looks good next to it, without having any skill.");

    /// <inheritdoc/>
    protected override string DescribeValid(BotDefinition definition) => Name;

    /// <inheritdoc/>
    protected override PreparedBot PrepareValid(BotDefinition definition, BotContext context) =>
        new PreparedStrategy(new BuyAndHoldStrategy());
}

/// <summary>
/// Holds the coin while its price is above its simple moving average.
/// </summary>
public sealed class MovingAveragePreset : BotPreset
{
    /// <summary>
    /// The period of the average.
    /// </summary>
    public static BotParameter Period { get; } = BotParameter.Integer("period", "Period", 20, 2, 500, new(
        "The number of candles the average is taken over. After every candle the bot compares the closing " +
        "price with the average of the last closing prices, this many of them. It holds the coin while " +
        "the price is above the average and USDT while it is not.",
        "A short average stays close to the price: the bot reacts fast, trades often and pays many fees, " +
        "and a market that moves sideways makes it buy high and sell low again and again.\n" +
        "A long average reacts slowly: few trades and fewer false alarms, but the bot enters a rise late and " +
        "leaves a fall late.\n" +
        "The period counts candles, not days: 20 means 20 hours on one-hour candles and 20 days on daily ones.",
        "10 and 20 for a fast bot, 50 for a medium one, 100 and 200 for a slow one."));

    /// <inheritdoc/>
    public override string Id => "sma";

    /// <inheritdoc/>
    public override string Name => "SMA";

    /// <inheritdoc/>
    public override BotPresetHelp Help { get; } = new(
        "A trend follower. It holds the coin while the closing price is above its simple moving average " +
        "(the plain mean of the last closing prices) and holds USDT otherwise.",
        "Long moves in one direction: it is in the coin for most of a rise and out of it for most of a fall.",
        "A market that moves sideways: the price crosses the average again and again, and every crossing " +
        "is a trade at a slightly worse price plus a fee. Watch the number of trades.");

    /// <inheritdoc/>
    public override IReadOnlyList<BotParameter> Parameters { get; } = [Period];

    /// <inheritdoc/>
    protected override string DescribeValid(BotDefinition definition) =>
        new MovingAverageStrategy(GetInteger(definition, Period)).Name;

    /// <inheritdoc/>
    protected override PreparedBot PrepareValid(BotDefinition definition, BotContext context) =>
        new PreparedStrategy(new MovingAverageStrategy(GetInteger(definition, Period)));
}

/// <summary>
/// Holds the coin while its short moving average is above the long one.
/// </summary>
public sealed class CrossoverPreset : BotPreset
{
    /// <summary>
    /// The period of the short average.
    /// </summary>
    public static BotParameter ShortPeriod { get; } = BotParameter.Integer("short", "Short period", 20, 1, 499,
        new(
            "The number of candles of the short (fast) average. The bot holds the coin while the average of " +
            "this many last closing prices is above the average of the long period, and USDT while it is not. " +
            "The short average stands for where the price is now, with the noise of single candles smoothed out.",
            "A shorter one follows the price more closely, so the two averages cross earlier and more often: " +
            "earlier entries and exits, more trades, more false signals.\n" +
            "A longer one, close to the long period, makes the averages cross rarely and late.\n" +
            "It must be smaller than the long period. With 1 the short average is the price itself, and the " +
            "bot is the \"SMA\" bot of the long period.",
            "5, 10 or 20, with a long period two to five times as long."));

    /// <summary>
    /// The period of the long average.
    /// </summary>
    public static BotParameter LongPeriod { get; } = BotParameter.Integer("long", "Long period", 50, 2, 1000,
        new(
            "The number of candles of the long (slow) average. It stands for the trend: the bot holds the coin " +
            "only while the short average is above this one.",
            "A longer one describes a slower trend: fewer trades and fewer false signals, but the bot needs " +
            "longer to notice that the trend has turned, and gives back more of a gain before it sells.\n" +
            "A shorter one, close to the short period, makes the bot notice a turn sooner, but the two averages " +
            "are then nearly the same and cross on small moves: more trades and more false signals.\n" +
            "It must be larger than the short period. The further apart the two are, the later the signals.",
            "50, 100 or 200. The pair 50 and 200 on daily candles is the classic \"golden cross\"."));

    /// <inheritdoc/>
    public override string Id => "crossover";

    /// <inheritdoc/>
    public override string Name => "SMA crossover";

    /// <inheritdoc/>
    public override BotPresetHelp Help { get; } = new(
        "A trend follower with two simple moving averages. It holds the coin while the short average is " +
        "above the long one, and USDT otherwise.",
        "Long moves in one direction. It trades less than the \"SMA\" bot, because two averages cross less " +
        "often than a price crosses one average.",
        "It is late by construction: the averages cross well after the price has turned, so it misses the " +
        "beginning of a rise and the beginning of a fall. Short moves are over before it reacts, and a " +
        "sideways market still makes it trade at a loss.");

    /// <inheritdoc/>
    public override IReadOnlyList<BotParameter> Parameters { get; } = [ShortPeriod, LongPeriod];

    /// <inheritdoc/>
    protected override string GetCombinationProblem(BotDefinition definition) =>
        GetInteger(definition, ShortPeriod) < GetInteger(definition, LongPeriod)
            ? null : "The short period must be smaller than the long period.";

    /// <summary>
    /// Returns the strategy of the given valid definition.
    /// </summary>
    private static CrossoverStrategy Create(BotDefinition definition) =>
        new(GetInteger(definition, ShortPeriod), GetInteger(definition, LongPeriod));

    /// <inheritdoc/>
    protected override string DescribeValid(BotDefinition definition) => Create(definition).Name;

    /// <inheritdoc/>
    protected override PreparedBot PrepareValid(BotDefinition definition, BotContext context) =>
        new PreparedStrategy(Create(definition));
}

/// <summary>
/// Holds the coin while the MACD line is above its signal line.
/// </summary>
public sealed class MacdPreset : BotPreset
{
    /// <summary>
    /// The period of the fast average.
    /// </summary>
    public static BotParameter FastPeriod { get; } = BotParameter.Integer("fast", "Fast period", 12, 2, 100, new(
        "The number of candles of the fast exponential average. The MACD line is the fast average minus the " +
        "slow one: it is positive while the price has lately been above its longer-term level, and it grows " +
        "while the rise is speeding up. An exponential average counts the latest candles more than the older ones.",
        "A shorter one makes the MACD line react to fresh moves sooner: earlier signals and more of them.\n" +
        "A longer one, close to the slow period, leaves little difference between the two averages: the MACD " +
        "line stays near zero and reacts late, and what makes it cross its signal line is mostly noise.\n" +
        "It must be smaller than the slow period.",
        "12, with a slow period of 26 and a signal period of 9: the settings of the author of the indicator."));

    /// <summary>
    /// The period of the slow average.
    /// </summary>
    public static BotParameter SlowPeriod { get; } = BotParameter.Integer("slow", "Slow period", 26, 3, 200, new(
        "The number of candles of the slow exponential average: the longer-term level the fast average is " +
        "compared with. The MACD line is the fast average minus this one, so it shows how far the recent " +
        "prices have moved away from where the price has been over this longer stretch.",
        "A longer one compares the price with a slower trend: the MACD line swings more widely and changes " +
        "its direction less often, so the bot trades less and reacts later.\n" +
        "A shorter one, close to the fast period, compares the price with a level that is almost as fresh: " +
        "the MACD line is small and turns at every little move, so the bot trades more, and more on noise.\n" +
        "It must be larger than the fast period. The bot needs five times the slow and the signal period " +
        "together in candles before the period to test, so a long one needs a long history.",
        "26, about twice the fast period."));

    /// <summary>
    /// The period of the signal line.
    /// </summary>
    public static BotParameter SignalPeriod { get; } = BotParameter.Integer("signal", "Signal period", 9, 2, 100,
        new(
            "The number of candles of the signal line, which is an exponential average of the MACD line itself. " +
            "The bot holds the coin while the MACD line is above its signal line, that is, while the MACD line " +
            "is above its own recent average.",
            "A shorter one keeps the signal line close to the MACD line: they cross at every small turn, which " +
            "means early signals and many trades.\n" +
            "A longer one waits for a clearer turn: fewer trades, later signals.\n" +
            "It is at least 2: with 1 the signal line would be the MACD line itself, and the bot would never " +
            "hold the coin.",
            "9."));

    /// <inheritdoc/>
    public override string Id => "macd";

    /// <inheritdoc/>
    public override string Name => "MACD";

    /// <inheritdoc/>
    public override BotPresetHelp Help { get; } = new(
        "A momentum follower. The MACD line is the difference of a fast and a slow exponential average of " +
        "the price; the signal line is an average of the MACD line. The bot holds the coin while the MACD " +
        "line is above the signal line, that is, while the move upwards is gaining strength.",
        "Moves that build up and fade gradually. It often enters earlier than a crossover of moving averages, " +
        "because it reacts to the change of the trend and not to the trend itself.",
        "It sells when a rise merely slows down, even if the price keeps rising, and it buys in a fall as " +
        "soon as the fall slows down. In a sideways market it trades often. Watch the number of trades.");

    /// <inheritdoc/>
    public override IReadOnlyList<BotParameter> Parameters { get; } = [FastPeriod, SlowPeriod, SignalPeriod];

    /// <inheritdoc/>
    protected override string GetCombinationProblem(BotDefinition definition) =>
        GetInteger(definition, FastPeriod) < GetInteger(definition, SlowPeriod)
            ? null : "The fast period must be smaller than the slow period.";

    /// <summary>
    /// Returns the strategy of the given valid definition.
    /// </summary>
    private static MacdStrategy Create(BotDefinition definition) => new(GetInteger(definition, FastPeriod),
        GetInteger(definition, SlowPeriod), GetInteger(definition, SignalPeriod));

    /// <inheritdoc/>
    protected override string DescribeValid(BotDefinition definition) => Create(definition).Name;

    /// <inheritdoc/>
    protected override PreparedBot PrepareValid(BotDefinition definition, BotContext context) =>
        new PreparedStrategy(Create(definition));
}

/// <summary>
/// Buys when the price falls below the lower Bollinger band and sells when it rises above the upper one.
/// </summary>
public sealed class BollingerPreset : BotPreset
{
    /// <summary>
    /// The period of the bands.
    /// </summary>
    public static BotParameter Period { get; } = BotParameter.Integer("period", "Period", 20, 2, 500, new(
        "The number of candles the bands are calculated from. The middle of the band is the average of this " +
        "many last closing prices; the band reaches a number of standard deviations of the same prices " +
        "(the width) above and below it. So the band is wide when the price has been moving a lot and " +
        "narrow when it has been quiet.",
        "A shorter period makes the bands follow the price closely and change their width quickly: the price " +
        "leaves them more often, so the bot trades more.\n" +
        "A longer period gives steadier bands that describe a longer stretch of the market; the bot trades " +
        "less and holds longer.",
        "20, the setting of the author of the indicator; 10 for a faster bot, 50 for a slower one."));

    /// <summary>
    /// The half-width of the bands.
    /// </summary>
    public static BotParameter Width { get; } = BotParameter.Number("width", "Width", 2m, 0.1m, 10m, 1, new(
        "How far the bands are from the average, in standard deviations of the price. The bot buys after a " +
        "candle that closes below the lower band, that is, after a fall that is unusual for the recent market, " +
        "and sells after a candle that closes above the upper band. Between the bands it keeps what it has.",
        "A smaller width puts the bands closer to the average: the price leaves them often, so the bot buys " +
        "after small dips and sells after small rises, with many trades and small gains each.\n" +
        "A larger width waits for rarer, bigger moves: few trades, and the bot can sit in the coin or in USDT " +
        "for a long time. With a width of 3 or more it may not trade at all.\n" +
        "The width has a limit that depends on the period: a price is never further from the average of the " +
        "last N prices than the square root of N - 1 standard deviations (4.36 for a period of 20). A width " +
        "at or above that could never trade and is not accepted.",
        "2, which a price leaves only now and then; 1.5 for more trades, 2.5 for fewer."));

    /// <inheritdoc/>
    public override string Id => "bollinger";

    /// <inheritdoc/>
    public override string Name => "Bollinger";

    /// <inheritdoc/>
    public override BotPresetHelp Help { get; } = new(
        "A bet on the price coming back. The Bollinger bands are a moving average with a band of a few " +
        "standard deviations around it. The bot buys after a close below the lower band, holds, and sells " +
        "after a close above the upper band. It starts without the coin, whatever the price did earlier: " +
        "the first candle it decides on is the last one before the period.",
        "A market that swings around a level: it buys the dips and sells the peaks.",
        "A lasting fall: the price closes below the lower band, the bot buys, and the price goes on falling " +
        "with the bot holding the coin all the way, since nothing but a close above the upper band makes it " +
        "sell. In a strong rise it sells early and stays out.");

    /// <inheritdoc/>
    public override IReadOnlyList<BotParameter> Parameters { get; } = [Period, Width];

    /// <summary>
    /// Returns the width the bands of the given period can't reach: one of N prices is never further
    /// from their mean than the square root of N - 1 of their (population) standard deviations.
    /// </summary>
    public static double GetWidthLimit(int period) => Math.Sqrt(Math.Max(0, period - 1));

    /// <inheritdoc/>
    protected override string GetCombinationProblem(BotDefinition definition)
    {
        var period = GetInteger(definition, Period);
        var limit = GetWidthLimit(period);

        return (double)GetNumber(definition, Width) < limit
            ? null
            : FormattableString.Invariant($"With a period of {period} the price is never {limit:0.##} or more ") +
              "standard deviations away from its average, so the bot could never trade: " +
              "enter a smaller width or a longer period.";
    }

    /// <summary>
    /// Returns the strategy of the given valid definition.
    /// </summary>
    private static BollingerStrategy Create(BotDefinition definition) =>
        new(GetInteger(definition, Period), (double)GetNumber(definition, Width));

    /// <inheritdoc/>
    protected override string DescribeValid(BotDefinition definition) => Create(definition).Name;

    /// <inheritdoc/>
    protected override PreparedBot PrepareValid(BotDefinition definition, BotContext context) =>
        new PreparedStrategy(Create(definition));
}

/// <summary>
/// Follows the predictions of a neural network trained with RnnPredictor.
/// </summary>
public sealed class NetworkPreset : BotPreset
{
    /// <summary>
    /// The network.
    /// </summary>
    public static BotParameter Network { get; } = BotParameter.Network("network", "Network", new(
        "A neural network trained with RnnPredictor. After every candle it gives the probability that the " +
        "next candle closes higher. The list shows the networks that were trained for the exchange, the coin " +
        "and the candle size selected in the Backtester; they are read from the folder RnnPredictorData\\Models " +
        "next to the program. An entry begins with the moment the network was saved at (in UTC, as in the " +
        "name of its file), and so does the name of the bot, so that bots that follow different networks " +
        "can be told apart.",
        "A network knows the part of the history it was trained on and would look better on it than it is. " +
        "So it is tested only on the candles after its training and validation data: each entry of the list " +
        "shows the day from which that is the case, and the period has to start on that day or later. " +
        "Otherwise the bot is marked with ⚠ and not tested.\n" +
        "A network needs an unbroken stretch of candles before each prediction, of its auxiliary coin too. " +
        "After a candle it has no prediction for, the bot holds USDT.\n" +
        "The settings a network is trained with were themselves chosen on past data, so even this test is " +
        "slightly optimistic."));

    /// <summary>
    /// The probability above which the coin is held.
    /// </summary>
    public static BotParameter Threshold { get; } = BotParameter.Number("threshold", "Hold above P(up)",
        (decimal)BacktestRunner.DefaultModelThreshold, 0.5m, 0.99m, 2, new(
            "The bot holds the coin after a candle only if the network gives the next candle a probability of " +
            "closing higher that is above this value. Otherwise it holds USDT.",
            "0.5 follows every prediction of \"up\", however weak: many trades and many fees.\n" +
            "A higher value keeps only the predictions the network is more confident about: fewer trades and " +
            "less time in the market. Too high a value leaves no trades at all.\n" +
            "Do not pick the value that gives the best result for the tested period: that result would be too " +
            "good to be true. Pick it beforehand, or judge it by the check part of the period.",
            "0.55, the value RnnPredictor uses in its own backtest, so that the two agree."));

    /// <inheritdoc/>
    public override string Id => "rnn";

    /// <inheritdoc/>
    public override string Name => "RNN";

    /// <inheritdoc/>
    public override BotPresetHelp Help { get; } = new(
        "Follows a neural network trained with RnnPredictor. After each candle the network gives the " +
        "probability that the next candle closes higher; the bot holds the coin while that probability is " +
        "above a threshold.",
        "Only as far as the network really predicts better than chance, and by enough to pay for the trades. " +
        "RnnPredictor shows how good the predictions are; the Backtester shows what is left after fees.",
        "Fees decide. A network that changes its mind every few candles pays the fee every time, and an edge " +
        "of a percent or two over chance does not cover that. Watch the number of trades, and compare with " +
        "\"Buy and hold\" over the same period.");

    /// <inheritdoc/>
    public override IReadOnlyList<BotParameter> Parameters { get; } = [Network, Threshold];

    /// <summary>
    /// The largest number of characters of the name of a file that are shown in the name of a bot.
    /// </summary>
    private const int MaxTagLength = 24;

    /// <summary>
    /// Returns what tells the network stored in the given file from the others in the name of a bot: the
    /// last part of the name of the file, which RnnPredictor makes of the moment the network was saved at
    /// (e.g. "20261227-095029").
    /// </summary>
    public static string GetTag(string fileName)
    {
        var name = Path.GetFileNameWithoutExtension(fileName ?? string.Empty).Trim();
        var tag = name[(name.LastIndexOf('_') + 1)..];

        if (tag.Length == 0)
            tag = name;

        return tag.Length > MaxTagLength ? tag[..MaxTagLength] + "…" : tag;
    }

    /// <summary>
    /// Returns the name of the bot that follows the network stored in the given file
    /// and holds the coin above the given probability.
    /// </summary>
    public static string GetName(string fileName, double threshold) =>
        FormattableString.Invariant($"RNN {GetTag(fileName)} (P(up) > {threshold:0.00})");

    /// <summary>
    /// Returns a definition of a bot that follows the network stored in the given file.
    /// </summary>
    /// <param name="fileName">The name of the file of the network (a path is reduced to the name).</param>
    /// <param name="threshold">The probability above which the coin is held.</param>
    public static BotDefinition CreateDefinition(string fileName, double threshold)
    {
        var result = new BotDefinition { PresetId = "rnn" };
        result.SetValue(Network.Key, Path.GetFileName(fileName));
        result.SetValue(Threshold.Key, BotParameter.Format((decimal)threshold, Threshold.Decimals));
        return result;
    }

    /// <inheritdoc/>
    protected override string DescribeValid(BotDefinition definition) =>
        GetName(definition.GetValue(Network.Key), (double)GetNumber(definition, Threshold));

    /// <inheritdoc/>
    protected override PreparedBot PrepareValid(BotDefinition definition, BotContext context)
    {
        var threshold = (double)GetNumber(definition, Threshold);

        if (string.IsNullOrWhiteSpace(context.ModelsFolder))
            return new UnusableBot("The folder of the networks is not known.");

        // Only the name of the file is stored: the networks are always looked for in their folder.
        var fileName = Path.GetFileName(definition.GetValue(Network.Key));
        var path = Path.Combine(context.ModelsFolder, fileName);
        LoadedNetwork network;

        try
        {
            // Bots that follow the same network with different thresholds load it once.
            network = context.Share(path, () => new LoadedNetwork(PredictorModelStore.Load(path)));
        }
        catch (Exception e)
        {
            return new UnusableBot($"The network could not be loaded: {e.Message}");
        }

        var info = network.Model.Info;

        if (BacktestRunner.Matches(info, context.Exchange, context.Symbol, context.Granularity))
            return new PreparedNetwork(network, GetName(fileName, threshold), threshold);

        return new UnusableBot(info.Test is { Count: > 0 }
            ? $"The network predicts {info.Symbol} at {info.Granularity.Name} on {info.Exchange}, " +
              "not the market to test."
            : "The network has no test period, so there are no candles it can be tested on.");
    }

    /// <summary>
    /// A loaded network that the bots following it share, with its last predictions.
    /// </summary>
    private sealed class LoadedNetwork(PredictorModel model) : IDisposable
    {
        /// <summary>
        /// The candles the last predictions were made for.
        /// </summary>
        private IReadOnlyList<KLine> _candles;

        /// <summary>
        /// The candles of the second coin the last predictions were made for.
        /// </summary>
        private IReadOnlyList<KLine> _auxiliaryCandles;

        /// <summary>
        /// The last predictions.
        /// </summary>
        private double[] _probabilities;

        /// <summary>
        /// The network.
        /// </summary>
        public PredictorModel Model => model;

        /// <summary>
        /// Returns, for each of the given candles, the probability that the next one closes higher.
        /// The predictions for the same lists of candles are made once.
        /// </summary>
        public double[] Predict(IReadOnlyList<KLine> candles, IReadOnlyList<KLine> auxiliaryCandles)
        {
            if (_probabilities == null || !ReferenceEquals(candles, _candles) ||
                !ReferenceEquals(auxiliaryCandles, _auxiliaryCandles))
            {
                _probabilities = model.PredictSeries(candles, auxiliaryCandles);
                (_candles, _auxiliaryCandles) = (candles, auxiliaryCandles);
            }

            return _probabilities;
        }

        /// <inheritdoc/>
        public void Dispose() => model.Dispose();
    }

    /// <summary>
    /// A bot that follows a loaded network and is ready to be tested.
    /// </summary>
    private sealed class PreparedNetwork(LoadedNetwork network, string name, double threshold) : PreparedBot
    {
        /// <summary>
        /// What is known about the network.
        /// </summary>
        private readonly PredictorModelInfo _info = network.Model.Info;

        /// <inheritdoc/>
        public override int WarmUp => _info.RequiredCandles + 1;

        /// <inheritdoc/>
        public override string AuxiliarySymbol => _info.HasAuxiliary ? _info.AuxiliarySymbol : null;

        /// <inheritdoc/>
        public override IBacktestStrategy CreateStrategy(IReadOnlyList<KLine> candles,
            IReadOnlyList<KLine> auxiliaryCandles)
        {
            // The prediction made after a candle is that of the next one, which is what a strategy decides on.
            var probabilities = network.Predict(candles, auxiliaryCandles);

            return new ProbabilityStrategy(name, probabilities, threshold, BacktestRunner.GetFirstUnseenTime(_info));
        }

        /// <inheritdoc/>
        public override string Check(IBacktestStrategy strategy, IReadOnlyList<KLine> candles, int first,
            out string warning)
        {
            warning = null;

            if (strategy is not ProbabilityStrategy predictions)
                return null;

            // The decisions that count are those made after the candles from the one before the period
            // to the last but one; at a candle without trading nothing can be decided anyway.
            var deciding = Enumerable.Range(first - 1, candles.Count - first)
                .Where(x => candles[x] != null && !candles[x].IsInvalid()).ToArray();
            var missing = deciding.Count(x => !predictions.HasPrediction(x));

            if (missing == 0)
                return null;

            var needs = $"It needs the {_info.RequiredCandles} candles before each prediction without gaps" +
                        (_info.HasAuxiliary ? $", those of {_info.AuxiliarySymbol} included." : ".");

            if (missing == deciding.Length)
                return $"The network could not predict any candle of the period. {needs}";

            warning = FormattableString.Invariant(
                $"The network had no prediction after {missing:N0} of {deciding.Length:N0} candles ") +
                      $"and holds USDT then. {needs}";
            return null;
        }
    }
}

/// <summary>
/// The kinds of bots there are. A new kind is registered here and nowhere else.
/// </summary>
public static class BotCatalog
{
    /// <summary>
    /// The largest number of bots one backtest replays: more of them can't be told apart in a chart.
    /// </summary>
    public const int MaxBots = 12;

    /// <summary>
    /// All the presets, in the order they are offered in.
    /// </summary>
    public static IReadOnlyList<BotPreset> Presets { get; } =
    [
        new BuyAndHoldPreset(), new MovingAveragePreset(), new CrossoverPreset(), new MacdPreset(),
        new BollingerPreset(), new NetworkPreset(),
    ];

    /// <summary>
    /// Returns the preset with the given identifier, or "null" if there is none.
    /// </summary>
    public static BotPreset Find(string id) => Presets.FirstOrDefault(x => x.Id == id);

    /// <summary>
    /// Returns the preset of the given definition, or "null" if it is not known (any more).
    /// </summary>
    public static BotPreset Find(BotDefinition definition) => Find(definition?.PresetId);

    /// <summary>
    /// Returns the name of the bot with the given definition.
    /// </summary>
    public static string Describe(BotDefinition definition) =>
        Find(definition)?.Describe(definition) ?? $"Unknown kind of bot \"{definition?.PresetId}\"";

    /// <summary>
    /// Returns the bots a backtest starts with: the ones that need nothing but the prices,
    /// each with the default values of its parameters.
    /// </summary>
    public static IReadOnlyList<BotDefinition> CreateDefaultDefinitions() => Presets
        .Where(x => x.Parameters.All(y => y.Kind != BotParameterKind.Network))
        .Select(x => x.CreateDefinition()).ToArray();
}
