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
/// Buys when the relative strength index falls below a level and sells when it rises above another.
/// </summary>
public sealed class RsiPreset : BotPreset
{
    /// <summary>
    /// The period of the index.
    /// </summary>
    public static BotParameter Period { get; } = BotParameter.Integer("period", "Period", 14, 2, 200, new(
        "The number of candles of the relative strength index (RSI). The RSI compares the rises of the price " +
        "with its falls over about this many last candles: it is 100 if the price only rose, 0 if it only " +
        "fell and 50 if the rises and the falls were equally large. The latest candles count most.",
        "A shorter period makes the RSI jump with every candle: it reaches its extremes often, so the bot " +
        "trades more and on smaller moves.\n" +
        "A longer period makes it move slowly around 50: it reaches the levels rarely, so the bot trades " +
        "less, and with the usual levels of 30 and 70 it may not trade at all.\n" +
        "The bot needs ten times the period in candles before the period to test, since the averages of " +
        "the RSI settle slowly.",
        "14, the setting of the author of the indicator; 7 for a faster bot, 21 for a slower one.")).AsPeriod();

    /// <summary>
    /// The level below which the coin is bought.
    /// </summary>
    public static BotParameter BuyBelow { get; } = BotParameter.Number("buy", "Buy below", 30m, 1m, 99m, 1, new(
        "The bot buys after a candle that leaves the RSI below this level, that is, after the price has " +
        "fallen a lot lately (\"oversold\"). It then holds the coin until the RSI is above \"Sell above\".",
        "A lower level waits for a deeper fall: fewer purchases, each after a bigger drop, and long times " +
        "without the coin.\n" +
        "A higher level buys after smaller dips: more trades and less gain from each.\n" +
        "It must be below \"Sell above\". The further apart the two are, the longer the bot holds.",
        "30; 20 for a bot that only buys deep falls.")).WithAllowedNote("1 to 99, and below \"Sell above\".");

    /// <summary>
    /// The level above which the coin is sold.
    /// </summary>
    public static BotParameter SellAbove { get; } = BotParameter.Number("sell", "Sell above", 70m, 1m, 99m, 1, new(
        "The bot sells after a candle that leaves the RSI above this level, that is, after the price has " +
        "risen a lot lately (\"overbought\"). Between the two levels it keeps what it has.",
        "A higher level waits for a stronger rise before it sells: the bot holds longer, and if the rise " +
        "does not come it holds through a fall, since nothing else makes it sell.\n" +
        "A lower level takes the gain earlier and is back in USDT sooner.\n" +
        "It must be above \"Buy below\".",
        "70; 50 to 60 for a bot that only wants the rebound after a fall."))
        .WithAllowedNote("1 to 99, and above \"Buy below\".");

    /// <inheritdoc/>
    public override string Id => "rsi";

    /// <inheritdoc/>
    public override string Name => "RSI";

    /// <inheritdoc/>
    public override BotPresetHelp Help { get; } = new(
        "A bet on the price coming back. The relative strength index (RSI) says how much of the recent " +
        "movement of the price was upwards, from 0 to 100. The bot buys when the RSI falls below one level " +
        "and sells when it rises above another.",
        "A market that swings around a level: a fall that goes too far is followed by a rebound, which the " +
        "bot catches.",
        "A lasting fall: the RSI stays low while the price goes on falling, and the bot holds the coin all " +
        "the way, since only a high RSI makes it sell. In a strong rise it sells early and stays out. " +
        "Compare with \"Buy and hold\" in the falling months.");

    /// <inheritdoc/>
    public override IReadOnlyList<BotParameter> Parameters { get; } = [Period, BuyBelow, SellAbove];

    /// <inheritdoc/>
    protected override string GetCombinationProblem(BotDefinition definition) =>
        GetNumber(definition, BuyBelow) < GetNumber(definition, SellAbove)
            ? null : "\"Buy below\" must be smaller than \"Sell above\".";

    /// <summary>
    /// Returns the bot of the given valid definition.
    /// </summary>
    private LadderSetup Create(BotDefinition definition) => CreateSetup(GetInteger(definition, Period),
        (double)GetNumber(definition, BuyBelow), (double)GetNumber(definition, SellAbove));

    /// <inheritdoc/>
    protected override string DescribeValid(BotDefinition definition) => Create(definition).Name;

    /// <inheritdoc/>
    protected override PreparedBot PrepareValid(BotDefinition definition, BotContext context) =>
        new PreparedLadder(Create(definition));

    /// <summary>
    /// Returns the bot with the given period and levels: one step that buys below the one level
    /// and sells above the other.
    /// </summary>
    public static LadderSetup CreateSetup(int period, double buyBelow, double sellAbove) => new(
        FormattableString.Invariant($"RSI({period}, {buyBelow}/{sellAbove})"),
        FormattableString.Invariant($"Buys when the RSI of {period} candles closes below {buyBelow} ") +
        FormattableString.Invariant($"and sells when it closes above {sellAbove}."),
        new RsiIndicator(period), LadderDirection.Reversion, [new LadderStep(buyBelow, sellAbove)]);
}

/// <summary>
/// What the levels of a ladder on the price are given in.
/// </summary>
public static class PriceUnits
{
    /// <summary>
    /// The key of "percent of the price at the start".
    /// </summary>
    public const string Percent = "percent";

    /// <summary>
    /// The key of "prices".
    /// </summary>
    public const string Price = "price";

    /// <summary>
    /// The choices.
    /// </summary>
    public static IReadOnlyList<BotChoice> Choices { get; } =
        [new(Percent, "percent from the price at the start"), new(Price, "prices")];
}

/// <summary>
/// How the levels of a ladder are spread.
/// </summary>
public static class LevelSpacing
{
    /// <summary>
    /// The key of "equal differences".
    /// </summary>
    public const string Arithmetic = "arithmetic";

    /// <summary>
    /// The key of "equal ratios".
    /// </summary>
    public const string Geometric = "geometric";

    /// <summary>
    /// The choices.
    /// </summary>
    public static IReadOnlyList<BotChoice> Choices { get; } =
        [new(Arithmetic, "equal steps"), new(Geometric, "equal percentages")];

    /// <summary>
    /// Returns the given number of values from the one given value to the other, spread as the spacing
    /// with the given key says. A single value is the first one.
    /// </summary>
    public static double[] Spread(double first, double last, int count, string spacing)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);

        if (spacing == Geometric && !(first > 0 && last > 0))
            throw new ArgumentException("Equal percentages need positive values.", nameof(spacing));

        var result = new double[count];

        for (var i = 0; i < count; i++)
        {
            var share = count == 1 ? 0 : (double)i / (count - 1);

            // The ends are what was given, not what a rounded calculation makes of it.
            result[i] = i == 0 ? first : i == count - 1 ? last : spacing == Geometric
                ? first * Math.Pow(last / first, share)
                : first + (last - first) * share;
        }

        return result;
    }
}

/// <summary>
/// A grid: buys a part of the money at each of several price levels and sells it one level higher.
/// </summary>
public sealed class GridPreset : BotPreset
{
    /// <summary>
    /// The largest number of grids.
    /// </summary>
    public const int MaxGrids = 100;

    /// <summary>
    /// What is said about the allowed values of the bounds.
    /// </summary>
    private const string BoundsNote =
        "in percent, above -100 and with no more than 2 decimals; as prices, above 0. " +
        "The lower bound must be below the upper one.";

    /// <summary>
    /// The lower bound of the grid.
    /// </summary>
    public static BotParameter Lower { get; } = BotParameter.Number("lower", "Lower bound", -20m, -99.99m,
        1_000_000_000m, 8, new(
            "The lowest level of the grid. The levels of the grid are spread between the lower and the upper " +
            "bound, and the bot buys a part of its money at each of them when the price comes down to it. " +
            "Below the lower bound everything is in the coin already, so nothing more is bought: the bot " +
            "just holds, whatever the price does.",
            "With \"percent from the price at the start\" it is the fall of the price, from where the test " +
            "begins, down to which the bot goes on buying: -20 means 20 % below the start.\n" +
            "A lower bound further down makes the grid cover a deeper fall, but with the same number of grids " +
            "the levels are further apart, so there are fewer trades.\n" +
            "A bound close to the start is left sooner: once the price is below it, the bot is a holder of " +
            "a coin that is falling.",
            "-10 to -30 percent.")).WithAllowedNote(BoundsNote);

    /// <summary>
    /// The upper bound of the grid.
    /// </summary>
    public static BotParameter Upper { get; } = BotParameter.Number("upper", "Upper bound", 20m, -99.99m,
        1_000_000_000m, 8, new(
            "The highest level of the grid: where the last part of the coin is sold. Above the upper bound " +
            "everything is in USDT, so the bot no longer takes part in a rise.",
            "With \"percent from the price at the start\" it is the rise of the price, from where the test " +
            "begins, up to which the bot holds something: 20 means 20 % above the start.\n" +
            "A higher bound keeps a part of the money in the coin for longer in a rise, and widens the levels.\n" +
            "A bound close to the start sells everything soon; in a rising market the bot then watches " +
            "from outside. Compare with \"Buy and hold\" in the rising months.",
            "10 to 30 percent.")).WithAllowedNote(BoundsNote);

    /// <summary>
    /// What the bounds are given in.
    /// </summary>
    public static BotParameter Units { get; } = BotParameter.Choice("units", "Bounds are", PriceUnits.Percent,
        PriceUnits.Choices, new(
            "How the two bounds are read. \"Percent from the price at the start\": the bounds are changes of " +
            "the price from the last close before the tested period, so -20 and 20 put the grid around " +
            "wherever the price is when the test begins. \"Prices\": the bounds are prices of the coin, " +
            "e.g. 90 and 110.",
            "Percent is the honest choice for a test: the grid is placed by a rule that could have been " +
            "followed at that moment, and the same bot can be tested on another period or another coin.\n" +
            "Prices that were read off the chart of the tested period are hindsight: a range that is known " +
            "to have held makes almost any grid look good. Use prices for a range that was chosen before " +
            "the period, or to try a range for the days to come."));

    /// <summary>
    /// The number of grids.
    /// </summary>
    public static BotParameter Grids { get; } = BotParameter.Integer("grids", "Grids", 10, 1, MaxGrids, new(
        "The number of parts the range is divided into, and the number of parts the money is divided into. " +
        "Each part of the money belongs to one grid: it buys at the lower level of its grid and sells at " +
        "the upper one, again and again.",
        "More grids: the levels are closer, so the price crosses them more often. More trades, each with " +
        "a smaller part of the money and a smaller gain, and the fee takes a larger share of each gain. " +
        "A round trip pays the fee twice, so a grid whose levels are closer than about twice the fee " +
        "(0.2 % with a fee of 0.1 %) can't earn anything.\n" +
        "Fewer grids: rarer trades with a bigger gain each; with one grid the bot buys at the lower bound " +
        "and sells at the upper one.\n" +
        "The test counts one change per grid and candle. With levels closer than the usual size of a candle " +
        "it misses round trips, so use small candles for a fine grid.",
        "5 to 20."));

    /// <summary>
    /// How the levels are spread.
    /// </summary>
    public static BotParameter Spacing { get; } = BotParameter.Choice("spacing", "Levels at", LevelSpacing.Arithmetic,
        LevelSpacing.Choices, new(
            "How the levels are spread between the bounds. \"Equal steps\": every level is the same amount " +
            "of price above the one below it (90, 95, 100, 105, 110). \"Equal percentages\": every level is " +
            "the same percentage above the one below it (90, 94.6, 99.5, 104.6, 110).",
            "For a narrow range the two are nearly the same.\n" +
            "For a wide range equal percentages give every grid the same gain in percent, whereas equal " +
            "steps make the grids at the bottom earn more per trade than those at the top."));

    /// <inheritdoc/>
    public override string Id => "grid";

    /// <inheritdoc/>
    public override string Name => "Grid";

    /// <inheritdoc/>
    public override BotPresetHelp Help { get; } = new(
        "Grid trading. The range between two prices is divided by levels, and the money into as many parts " +
        "as there are grids. Each part buys when the price comes down to the lower level of its grid and " +
        "sells when it comes up to the upper one. At the start the parts whose grid lies above the price " +
        "buy at once. The orders wait at the levels: they are filled when a candle touches them, not at " +
        "its close, at the price of the level, or at the opening price of a candle that opens beyond it.",
        "A market that moves sideways within the range: every swing between two levels is a small gain, " +
        "and the bot needs no forecast of the direction.",
        "A strong rise: it sells on the way up and is out above the range, behind \"Buy and hold\". A fall " +
        "below the range: it has bought all the way down and holds the coin with a loss. The test is also " +
        "kinder to a grid than the market: every touch of a level counts as a fill, and one change per " +
        "grid and candle is counted, so the result depends on the candle size and is the more accurate " +
        "the smaller the candles.");

    /// <inheritdoc/>
    public override IReadOnlyList<BotParameter> Parameters { get; } = [Lower, Upper, Units, Grids, Spacing];

    /// <summary>
    /// The largest number of decimals of bounds in percent.
    /// </summary>
    private const int PercentDecimals = 2;

    /// <summary>
    /// The bounds are tried within the range of the prices, not within all the numbers that are allowed.
    /// </summary>
    protected override SearchDimension GetSearchDimension(BotDefinition definition, BotParameter parameter,
        BotSearchMarket market)
    {
        if (parameter.Key != Lower.Key && parameter.Key != Upper.Key)
            return base.GetSearchDimension(definition, parameter, market);

        var isPercent = definition.GetValue(Units.Key) is null or PriceUnits.Percent;
        var (lowest, highest) = market.GetPriceRange(isPercent);
        return CreateDimension(parameter, lowest, highest, isPercent ? PercentDecimals : parameter.Decimals);
    }

    /// <inheritdoc/>
    protected override string GetCombinationProblem(BotDefinition definition)
    {
        var (lower, upper) = (GetNumber(definition, Lower), GetNumber(definition, Upper));
        var isPercent = definition.GetValue(Units.Key) is null or PriceUnits.Percent;

        if (lower >= upper)
            return "The lower bound must be below the upper bound.";

        if (isPercent && !(lower > -100 && decimal.Round(lower, PercentDecimals) == lower &&
                           decimal.Round(upper, PercentDecimals) == upper))
            return "Bounds in percent must be above -100 and have no more than 2 decimals.";

        if (!isPercent && lower <= 0)
            return "Bounds that are prices must be above 0.";

        // The levels are calculated with less precision than the bounds are entered with.
        return (double)lower < (double)upper
            ? GetStepsProblem(CreateSteps((double)lower, (double)upper, GetInteger(definition, Grids), isPercent,
                definition.GetValue(Spacing.Key) == LevelSpacing.Geometric), LadderDirection.Reversion)
            : LevelsTooClose;
    }

    /// <summary>
    /// Returns the steps of the grid with the given bounds: step k buys at level k and sells at level k + 1.
    /// Levels in percent become factors of the price at the start.
    /// </summary>
    private static LadderStep[] CreateSteps(double lower, double upper, int grids, bool isPercent, bool isGeometric)
    {
        var (bottom, top) = isPercent ? (1 + lower / 100, 1 + upper / 100) : (lower, upper);

        if (!(bottom > 0 && top > bottom && double.IsFinite(top)))
            throw new ArgumentException("The bounds must be positive prices, the lower below the upper.");

        var levels = LevelSpacing.Spread(bottom, top, grids + 1,
            isGeometric ? LevelSpacing.Geometric : LevelSpacing.Arithmetic);

        return Enumerable.Range(0, grids).Select(x => new LadderStep(levels[x], levels[x + 1])).ToArray();
    }

    /// <summary>
    /// Returns the bot of the given valid definition.
    /// </summary>
    private LadderSetup Create(BotDefinition definition) => CreateSetup((double)GetNumber(definition, Lower),
        (double)GetNumber(definition, Upper), GetInteger(definition, Grids),
        definition.GetValue(Units.Key) is null or PriceUnits.Percent,
        definition.GetValue(Spacing.Key) == LevelSpacing.Geometric);

    /// <inheritdoc/>
    protected override string DescribeValid(BotDefinition definition) => Create(definition).Name;

    /// <inheritdoc/>
    protected override PreparedBot PrepareValid(BotDefinition definition, BotContext context) =>
        new PreparedLadder(Create(definition));

    /// <summary>
    /// Returns the grid with the given bounds: step k buys at level k and sells at level k + 1.
    /// </summary>
    /// <param name="lower">The lower bound: a price, or a change of the price at the start in percent.</param>
    /// <param name="upper">The upper bound: a price, or a change of the price at the start in percent.</param>
    /// <param name="grids">The number of grids.</param>
    /// <param name="isPercent">"True" if the bounds are changes of the price at the start in percent.</param>
    /// <param name="isGeometric">"True" for levels with equal ratios, "false" for equal differences.</param>
    public static LadderSetup CreateSetup(double lower, double upper, int grids, bool isPercent, bool isGeometric)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(grids, 1);

        var steps = CreateSteps(lower, upper, grids, isPercent, isGeometric);
        var range = isPercent
            ? FormattableString.Invariant($"{lower:+0.##;-0.##;0} % … {upper:+0.##;-0.##;0} %")
            : FormattableString.Invariant($"{lower:0.########} … {upper:0.########}");
        var count = grids == 1 ? "1 grid" : $"{grids} grids";

        return new LadderSetup($"Grid {range}, {count}" + (isGeometric ? ", equal percentages" : string.Empty),
            $"Buys a part of the money at each of the {grids} lower levels of the grids between {range}" +
            (isPercent ? " of the price at the start" : string.Empty) + " when the price comes down to it, and " +
            "sells that part one level higher. An order is filled when a candle touches its level, " +
            "once per grid and candle at most.",
            new PriceIndicator(), LadderDirection.Reversion, steps, isPercent);
    }
}
