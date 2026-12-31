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

using BAnalyzerCore.Optimization;

namespace BAnalyzerCore.Bots;

/// <summary>
/// The general bot with everything open: any indicator, either direction, any number of steps.
/// </summary>
/// <remarks>
/// Every other preset is a way to fill in this one. It is for trying what the others do not offer:
/// a trend follower that does not flip at every crossing, a rule that buys in several portions,
/// a ladder of orders on the price.
/// </remarks>
public sealed class CustomPreset : BotPreset
{
    /// <summary>
    /// The keys of the indicators.
    /// </summary>
    private const string Price = "price", Average = "sma", Averages = "crossover", Macd = "macd", Band = "band",
        Rsi = "rsi", Network = "network";

    /// <summary>
    /// The keys of the directions.
    /// </summary>
    private const string Trend = "trend", Reversion = "reversion";

    /// <summary>
    /// The largest number of steps.
    /// </summary>
    public const int MaxSteps = 50;

    /// <summary>
    /// Returns "true" if the bot with the given values watches one of the given indicators.
    /// </summary>
    private static bool Watches(BotDefinition definition, params string[] indicators) =>
        indicators.Contains(definition?.GetValue("indicator") ?? Average);

    /// <summary>
    /// Returns "true" if the bot with the given values has more than one step.
    /// </summary>
    private static bool HasSeveralSteps(BotDefinition definition) =>
        Steps.TryGetNumber(definition?.GetValue(Steps.Key), out var count) && count > 1;

    /// <summary>
    /// The indicator.
    /// </summary>
    public static BotParameter Indicator { get; } = BotParameter.Choice("indicator", "Indicator", Average,
    [
        new(Price, "Price"), new(Average, "Price against its average"), new(Averages, "Short average against long"),
        new(Macd, "MACD line against signal line"), new(Band, "Place in the Bollinger band"), new(Rsi, "RSI"),
        new(Network, "P(up) of a network"),
    ], new(
        "The number the bot watches. It is calculated for every candle from that candle and the earlier " +
        "ones, and the steps of the bot buy and sell when it passes their levels. The levels are given in " +
        "the units of the indicator.",
        "Price: the price of the coin itself. The levels are prices, or changes of the price at the start " +
        "in percent. The orders wait at the levels and are filled when a candle touches them.\n" +
        "Price against its average: how far the price is above its simple moving average, in percent of " +
        "the average. 0 is \"at the average\", 2 is \"2 % above it\".\n" +
        "Short average against long: how far the short moving average is above the long one, in percent.\n" +
        "MACD line against signal line: the MACD line minus its signal line, in percent of the price. " +
        "Positive while the move upwards gains strength.\n" +
        "Place in the Bollinger band: 0 at the lower band, 1 at the upper one, 0.5 in the middle; below 0 " +
        "and above 1 outside the band.\n" +
        "RSI: from 0 (the price only fell lately) to 100 (it only rose).\n" +
        "P(up) of a network: the probability, from 0 to 1, that a network trained with RnnPredictor gives " +
        "the next candle of closing higher.\n" +
        "All but the price are known at the close of a candle, so the bot trades at that closing price."));

    /// <summary>
    /// The period of the average, of the band or of the RSI.
    /// </summary>
    public static BotParameter Period { get; } = BotParameter.Integer("period", "Period", 20, 2, 500, new(
        "The number of candles the indicator is calculated from: the candles of the moving average, of the " +
        "Bollinger band or of the RSI.",
        "A shorter period makes the indicator follow the latest candles closely: it passes the levels " +
        "often, so the bot trades more, and more on noise.\n" +
        "A longer period makes it steadier and slower: fewer trades, later ones.\n" +
        "The period counts candles, not days. The bot needs that many candles before the period to test, " +
        "and ten times as many for the RSI.",
        "20 for an average or a band, 14 for the RSI."))
        .When(x => Watches(x, Average, Band, Rsi)).AsPeriod();

    /// <summary>
    /// The period of the short average.
    /// </summary>
    public static BotParameter ShortPeriod { get; } = BotParameter.Integer("short", "Short period", 20, 1, 499, new(
        "The number of candles of the short (fast) moving average, which stands for where the price is now. " +
        "The indicator says how far this average is above the long one, in percent of the long one: " +
        "positive while the price has lately been above its longer-term level.",
        "A shorter one follows the price more closely: the indicator moves faster and passes the levels " +
        "earlier and more often.\n" +
        "A longer one, close to the long period, keeps the indicator near zero and makes it slow.\n" +
        "It must be smaller than the long period. With 1 the short average is the price itself.",
        "5, 10 or 20.")).When(x => Watches(x, Averages)).AsPeriod();

    /// <summary>
    /// The period of the long average.
    /// </summary>
    public static BotParameter LongPeriod { get; } = BotParameter.Integer("long", "Long period", 50, 2, 1000, new(
        "The number of candles of the long (slow) moving average, which stands for the trend: the " +
        "longer-term level the short average is compared with. The indicator is 0 where the two cross.",
        "A longer one describes a slower trend: the indicator changes its sign rarely and late.\n" +
        "A shorter one, close to the short period, makes the two averages nearly the same, so the " +
        "indicator stays near zero and passes it on small moves.\n" +
        "It must be larger than the short period. The bot needs that many candles before the period to test.",
        "50, 100 or 200.")).When(x => Watches(x, Averages)).AsPeriod();

    /// <summary>
    /// The period of the fast average of the MACD.
    /// </summary>
    public static BotParameter FastPeriod { get; } = BotParameter.Integer("fast", "Fast period", 12, 2, 100, new(
        "The number of candles of the fast exponential average. The MACD line is the fast average minus " +
        "the slow one: it is positive while the price has lately been above its longer-term level. An " +
        "exponential average counts the latest candles more than the older ones.",
        "A shorter one makes the MACD line react to fresh moves sooner.\n" +
        "A longer one, close to the slow period, leaves a MACD line near zero that reacts late.\n" +
        "It must be smaller than the slow period.",
        "12.")).When(x => Watches(x, Macd)).AsPeriod();

    /// <summary>
    /// The period of the slow average of the MACD.
    /// </summary>
    public static BotParameter SlowPeriod { get; } = BotParameter.Integer("slow", "Slow period", 26, 3, 200, new(
        "The number of candles of the slow exponential average: the longer-term level the fast average is " +
        "compared with. The MACD line is the fast average minus this one.",
        "A longer one makes the MACD line swing more widely and turn less often.\n" +
        "A shorter one, close to the fast period, makes it small and quick to turn.\n" +
        "It must be larger than the fast period. The bot needs five times the slow and the signal period " +
        "together in candles before the period to test.",
        "26.")).When(x => Watches(x, Macd)).AsPeriod();

    /// <summary>
    /// The period of the signal line of the MACD.
    /// </summary>
    public static BotParameter SignalPeriod { get; } = BotParameter.Integer("signal", "Signal period", 9, 2, 100, new(
        "The number of candles of the signal line, which is an exponential average of the MACD line. The " +
        "indicator is the MACD line minus this average.",
        "A shorter one keeps the signal line close to the MACD line: the indicator is small and changes " +
        "its sign at every small turn.\n" +
        "A longer one makes the indicator larger and its changes of sign rarer and later.",
        "9.")).When(x => Watches(x, Macd)).AsPeriod();

    /// <summary>
    /// The half-width of the Bollinger band.
    /// </summary>
    public static BotParameter Width { get; } = BotParameter.Number("width", "Width", 2m, 0.1m, 10m, 1, new(
        "How far the Bollinger bands are from the average, in standard deviations of the price. The " +
        "indicator is 0 at the lower band and 1 at the upper one.",
        "A smaller width makes a narrow band: the price leaves it often, so the indicator goes below 0 " +
        "and above 1 often.\n" +
        "A larger width makes a wide band that the price rarely leaves.\n" +
        "With a width at or above the square root of the period less one (4.36 for a period of 20) the " +
        "price can never leave the band, so the indicator stays between 0 and 1: only levels inside the " +
        "band are then ever passed.",
        "2.")).When(x => Watches(x, Band));

    /// <summary>
    /// The network.
    /// </summary>
    public static BotParameter NetworkFile { get; } = BotParameter.Network("network", "Network", new(
        "A neural network trained with RnnPredictor. After every candle it gives the probability that the " +
        "next candle closes higher; that probability is the indicator. The list shows the networks that " +
        "were trained for the exchange, the coin and the candle size selected in the Backtester.",
        "A network is tested only on the candles after its training and validation data: each entry of the " +
        "list shows the day from which that is the case, and the period has to start on that day or later. " +
        "Otherwise the bot is marked with ⚠ and not tested.\n" +
        "After a candle the network has no prediction for, every step of the bot is in USDT."))
        .When(x => Watches(x, Network));

    /// <summary>
    /// The direction.
    /// </summary>
    public static BotParameter Direction { get; } = BotParameter.Choice("direction", "Direction", Trend,
        [new(Trend, "buy what rises"), new(Reversion, "buy what fell")], new(
            "Which way the steps work. \"Buy what rises\" (a trend follower): a step buys when the indicator " +
            "is above its buy level and sells when the indicator is at or below its sell level, which lies " +
            "at or below the buy level. \"Buy what fell\" (a bet on a return): a step buys when the indicator " +
            "is below its buy level and sells when it is above its sell level, which lies above the buy level.",
            "Buy what rises earns in long moves in one direction and loses in a market that moves sideways, " +
            "where every signal comes too late.\n" +
            "Buy what fell earns in a market that swings around a level and loses in a lasting fall, where " +
            "it buys early and holds all the way down.\n" +
            "For a ladder on the price, \"buy what fell\" with several steps is a grid; \"buy what rises\" " +
            "buys a breakout above a price and sells when the price falls back."));

    /// <summary>
    /// The number of steps.
    /// </summary>
    public static BotParameter Steps { get; } = BotParameter.Integer("steps", "Steps", 1, 1, MaxSteps, new(
        "The number of steps, and the number of equal parts the money is divided into. Each step has one " +
        "part and its own buy level; it moves its whole part into the coin and back.",
        "One step: the bot is either all in the coin or all in USDT.\n" +
        "Several steps: the bot buys in portions, the further the indicator goes the more. A rule that " +
        "buys a quarter at an RSI of 35, 30, 25 and 20 is in the market earlier than one that waits for " +
        "20, without having put everything in at 35.\n" +
        "More steps mean more trades with smaller parts. The buy levels are spread between the first and " +
        "the last buy level.",
        "1; 3 to 10 for a bot that buys in portions.")).NotSearched();

    /// <summary>
    /// The buy level of the first step.
    /// </summary>
    public static BotParameter FirstLevel { get; } = BotParameter.Number("first", "First buy level", 0m,
        -1_000_000_000m, 1_000_000_000m, 8, new(
            "The level on the indicator at which the first step buys. With one step it is the only buy level " +
            "of the bot; with several, the other steps buy at levels between this one and the last buy level.",
            "The level is in the units of the indicator:\n" +
            "Price, in percent: the change from the price at the start, e.g. -5 for 5 % below it.\n" +
            "Price, as prices: a price of the coin.\n" +
            "Price against its average, short average against long, MACD: percent; 0 is the crossing.\n" +
            "Place in the Bollinger band: 0 is the lower band, 1 the upper one.\n" +
            "RSI: 0 to 100; 30 and 70 are the usual levels.\n" +
            "P(up): 0 to 1; 0.5 is \"as likely up as down\".\n" +
            "A level the indicator passes often means many trades; a level it rarely reaches means few.",
            "0 for the averages and the MACD, 30 for the RSI, 0.55 for a network."))
        .WithAllowedNote("any number that makes sense for the indicator; levels on the price must be positive " +
                         "prices (above -100 in percent).");

    /// <summary>
    /// The buy level of the last step.
    /// </summary>
    public static BotParameter LastLevel { get; } = BotParameter.Number("last", "Last buy level", 0m,
        -1_000_000_000m, 1_000_000_000m, 8, new(
            "The level at which the last step buys. The buy levels of the steps in between are spread evenly " +
            "between the first and the last buy level. With one step it is not used.",
            "The further the last level is from the first, the wider the range over which the bot buys in " +
            "portions.\n" +
            "For \"buy what fell\" the last level is usually the lower one: first 35, last 20 on the RSI.\n" +
            "For \"buy what rises\" it is usually the higher one: the bot adds to its position as the " +
            "signal gets stronger.\n" +
            "With several steps it must differ from the first buy level.",
            "As far from the first level as the indicator usually goes."))
        .WithAllowedNote("as for the first buy level.").When(HasSeveralSteps);

    /// <summary>
    /// The distance between the level a step buys at and the level it sells at.
    /// </summary>
    public static BotParameter SellDistance { get; } = BotParameter.Number("distance", "Sell distance", 0m, 0m,
        1_000_000_000m, 8, new(
            "How far the sell level of a step is from its buy level, in the units of the indicator. For " +
            "\"buy what rises\" the sell level lies this far below the buy level, for \"buy what fell\" " +
            "this far above it.",
            "For \"buy what rises\", 0 means the step holds the coin exactly while the indicator is above " +
            "the level, and trades at every crossing. A distance above 0 makes it wait until the indicator " +
            "has fallen clearly below the level before it sells: fewer trades and fewer fees in a market " +
            "that wobbles around the level, at the price of selling later.\n" +
            "For \"buy what fell\" it is the rise the step waits for before it sells, and must be above 0: " +
            "40 on the RSI with a buy level of 30 sells above 70. A small distance takes small gains often, " +
            "a large one waits for a full swing.",
            "0 for a plain trend follower; for a network 0.05."))
        .WithAllowedNote("0 or more; above 0 for \"buy what fell\".");

    /// <summary>
    /// What the levels on the price are given in.
    /// </summary>
    public static BotParameter Units { get; } = BotParameter.Choice("units", "Levels are", PriceUnits.Percent,
        PriceUnits.Choices, new(
            "How the levels on the price are read. \"Percent from the price at the start\": the levels and " +
            "the sell distance are changes of the price from the last close before the tested period, in " +
            "percent of that price. \"Prices\": they are prices of the coin.",
            "Percent places the levels by a rule that could have been followed when the test began, and " +
            "the same bot can be tested on another period or coin.\n" +
            "Prices read off the chart of the tested period are hindsight and make a bot look better " +
            "than it is.")).When(x => Watches(x, Price));

    /// <summary>
    /// How the buy levels on the price are spread.
    /// </summary>
    public static BotParameter Spacing { get; } = BotParameter.Choice("spacing", "Levels at",
        LevelSpacing.Arithmetic, LevelSpacing.Choices, new(
            "How the buy levels of several steps are spread between the first and the last one. \"Equal " +
            "steps\": the same amount of price between neighbours. \"Equal percentages\": the same " +
            "percentage between neighbours.",
            "For a narrow range the two are nearly the same. For a wide range equal percentages put the " +
            "levels closer together at low prices and further apart at high ones."))
        .When(x => Watches(x, Price) && HasSeveralSteps(x));

    /// <inheritdoc/>
    public override string Id => "custom";

    /// <inheritdoc/>
    public override string Name => "Custom";

    /// <inheritdoc/>
    public override BotPresetHelp Help { get; } = new(
        "The general bot, with everything open. It watches one indicator and owns a number of steps. Each " +
        "step has an equal part of the money and two levels on the indicator: it buys at the one and sells " +
        "at the other. Every other kind of bot is this one with some of the settings fixed.",
        "For what the other kinds do not offer: a trend follower that does not trade at every crossing " +
        "(a sell distance above 0), a rule that buys in several portions (several steps), a ladder of " +
        "orders on the price.",
        "Every setting that can be changed is one more way to fit the past by luck. With this many " +
        "settings it is easy to find a bot that would have been right: judge it by the check part of " +
        "the period, and try it on another period and another coin.");

    /// <inheritdoc/>
    public override IReadOnlyList<BotParameter> Parameters { get; } =
    [
        Indicator, Period, ShortPeriod, LongPeriod, FastPeriod, SlowPeriod, SignalPeriod, Width, NetworkFile,
        Direction, Steps, FirstLevel, LastLevel, SellDistance, Units, Spacing,
    ];

    /// <summary>
    /// The largest number of decimals levels in percent are tried with.
    /// </summary>
    private const int PercentDecimals = 2;

    /// <summary>
    /// The levels are tried within the range of what the bot watches: the prices, or the values its indicator
    /// took with the parameters the bot has now. The distance to the sell level is tried up to the width of
    /// that range.
    /// </summary>
    protected override SearchDimension GetSearchDimension(BotDefinition definition, BotParameter parameter,
        BotSearchMarket market)
    {
        if (parameter.Key != FirstLevel.Key && parameter.Key != LastLevel.Key && parameter.Key != SellDistance.Key)
            return base.GetSearchDimension(definition, parameter, market);

        var isPrice = Watches(definition, Price);
        var isPercent = isPrice && GetValue(definition, Units) == PriceUnits.Percent;
        var (lowest, highest) = isPrice ? market.GetPriceRange(isPercent) : market.GetValueRange();
        var maxDecimals = isPercent ? PercentDecimals : parameter.Decimals;

        if (parameter.Key != SellDistance.Key)
            return CreateDimension(parameter, lowest, highest, maxDecimals);

        // A bot that buys what fell must sell above the level it buys at: its smallest distance is one step.
        var distance = CreateDimension(parameter, 0, highest - lowest, maxDecimals);
        return distance == null || GetValue(definition, Direction) == Trend
            ? distance
            : distance.Step < distance.Max
                ? new SearchDimension(distance.Key, distance.Step, distance.Max, distance.Decimals)
                : null;
    }

    /// <summary>
    /// The levels and the direction of a bot with a valid definition.
    /// </summary>
    /// <param name="IsTrend">"True" for "buy what rises".</param>
    /// <param name="IsPercent">"True" if the levels are changes of the price at the start in percent.</param>
    /// <param name="Spacing">The key of the spacing of the buy levels.</param>
    /// <param name="Count">The number of steps.</param>
    /// <param name="First">The first buy level, as entered.</param>
    /// <param name="Last">The last buy level, as entered (the first one for a single step).</param>
    /// <param name="Distance">The sell distance, as entered.</param>
    private sealed record Levels(bool IsTrend, bool IsPercent, string Spacing, int Count, double First, double Last,
        double Distance)
    {
        /// <summary>
        /// Returns the steps: levels in percent become factors of the price at the start.
        /// </summary>
        public LadderStep[] CreateSteps()
        {
            double ToLevel(double entered) => IsPercent ? 1 + entered / 100 : entered;

            var distance = (IsPercent ? Distance / 100 : Distance) * (IsTrend ? -1 : 1);

            return LevelSpacing.Spread(ToLevel(First), ToLevel(Last), Count, Spacing)
                .Select(x => new LadderStep(x, x + distance)).ToArray();
        }
    }

    /// <summary>
    /// Reads the levels and the direction of the given definition, whose single values are valid.
    /// </summary>
    private Levels ReadLevels(BotDefinition definition)
    {
        var isPrice = Watches(definition, Price);
        var count = GetInteger(definition, Steps);
        var first = (double)GetNumber(definition, FirstLevel);

        return new Levels(GetValue(definition, Direction) == Trend,
            isPrice && GetValue(definition, Units) == PriceUnits.Percent,
            isPrice && count > 1 ? GetValue(definition, Spacing) : LevelSpacing.Arithmetic, count, first,
            count > 1 ? (double)GetNumber(definition, LastLevel) : first, (double)GetNumber(definition, SellDistance));
    }

    /// <inheritdoc/>
    protected override string GetCombinationProblem(BotDefinition definition)
    {
        var indicator = GetValue(definition, Indicator);

        if (indicator == Averages && GetInteger(definition, ShortPeriod) >= GetInteger(definition, LongPeriod))
            return "The short period must be smaller than the long period.";

        if (indicator == Macd && GetInteger(definition, FastPeriod) >= GetInteger(definition, SlowPeriod))
            return "The fast period must be smaller than the slow period.";

        var levels = ReadLevels(definition);

        if (levels.Count > 1 && levels.First == levels.Last)
            return "With several steps the first and the last buy level must differ: " +
                   "the steps are spread between them.";

        if (!levels.IsTrend && !(levels.Distance > 0))
            return "A bot that buys what fell must sell above the level it buys at: " +
                   "enter a sell distance above 0.";

        // Every level on the price must be a price: above zero, or above -100 % of the price at the start.
        var lowest = Math.Min(levels.First, levels.Last) - (levels.IsTrend ? levels.Distance : 0);

        if (indicator == Price && !(lowest > (levels.IsPercent ? -100 : 0)))
            return levels.IsPercent
                ? "Levels on the price in percent must stay above -100, the sell levels too."
                : "Levels on the price must be above 0, the sell levels too.";

        // The levels are calculated with less precision than they are entered with.
        return GetStepsProblem(levels.CreateSteps(),
            levels.IsTrend ? LadderDirection.Trend : LadderDirection.Reversion);
    }

    /// <summary>
    /// Returns the name of the indicator of the given valid definition, as it stands in the name of the bot.
    /// </summary>
    private string DescribeIndicator(BotDefinition definition) => GetValue(definition, Indicator) switch
    {
        Price => "price",
        Average => $"price / SMA({GetInteger(definition, Period)})",
        Averages => $"SMA({GetInteger(definition, ShortPeriod)}/{GetInteger(definition, LongPeriod)})",
        Macd => $"MACD({GetInteger(definition, FastPeriod)},{GetInteger(definition, SlowPeriod)}," +
                $"{GetInteger(definition, SignalPeriod)})",
        Band => FormattableString.Invariant(
            $"band({GetInteger(definition, Period)},{GetNumber(definition, Width)})"),
        Rsi => $"RSI({GetInteger(definition, Period)})",
        _ => $"RNN {NetworkPreset.GetTag(definition.GetValue(NetworkFile.Key))}",
    };

    /// <inheritdoc/>
    protected override string DescribeValid(BotDefinition definition)
    {
        var levels = ReadLevels(definition);
        var unit = levels.IsPercent ? " %" : string.Empty;

        string Write(double value) => FormattableString.Invariant($"{value:0.########}{unit}");

        return $"Custom: {DescribeIndicator(definition)}, buy {(levels.IsTrend ? "above" : "below")} " +
               Write(levels.First) + (levels.Count > 1 ? $" … {Write(levels.Last)}" : string.Empty) +
               (levels.Distance > 0
                   ? $", sell {Write(levels.Distance)} {(levels.IsTrend ? "lower" : "higher")}" : string.Empty) +
               (levels.Count > 1 ? $", {levels.Count} steps" : string.Empty);
    }

    /// <summary>
    /// Returns the bot of the given valid definition on the given indicator.
    /// </summary>
    private LadderSetup CreateSetup(BotDefinition definition, IBotIndicator indicator)
    {
        var levels = ReadLevels(definition);
        var rule = $"Watches {indicator.Description}. " +
                   (levels.Count == 1 ? "It buys" : $"Each of its {levels.Count} steps buys a part") +
                   (levels.IsTrend
                       ? " when that is above the buy level and sells when it is at or below the sell level."
                       : " when that is below the buy level and sells when it is above the sell level.") +
                   (indicator.TradesAtLevel
                       ? " The orders wait at the levels and are filled when a candle touches them, " +
                         "once per step and candle at most."
                       : string.Empty);

        return new LadderSetup(DescribeValid(definition), rule, indicator,
            levels.IsTrend ? LadderDirection.Trend : LadderDirection.Reversion, levels.CreateSteps(),
            levels.IsPercent);
    }

    /// <inheritdoc/>
    protected override PreparedBot PrepareValid(BotDefinition definition, BotContext context)
    {
        // A parameter is read only for the indicator that has it: what the others hold does not matter.
        IBotIndicator indicator = GetValue(definition, Indicator) switch
        {
            Price => new PriceIndicator(),
            Average => new PriceAgainstAverageIndicator(GetInteger(definition, Period)),
            Averages => new AveragesIndicator(GetInteger(definition, ShortPeriod), GetInteger(definition, LongPeriod)),
            Macd => new MacdIndicator(GetInteger(definition, FastPeriod), GetInteger(definition, SlowPeriod),
                GetInteger(definition, SignalPeriod)),
            Band => new BandPositionIndicator(GetInteger(definition, Period), (double)GetNumber(definition, Width)),
            Rsi => new RsiIndicator(GetInteger(definition, Period)),
            _ => null,
        };

        return indicator != null
            ? new PreparedLadder(CreateSetup(definition, indicator))
            : NetworkPreset.Prepare(context, definition.GetValue(NetworkFile.Key), x => CreateSetup(definition, x));
    }
}
