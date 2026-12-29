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

namespace BAnalyzerCore.Bots;

/// <summary>
/// The market a bot is tested on, and where the things it may need are found.
/// </summary>
/// <param name="Exchange">Name of the exchange, e.g. "Binance".</param>
/// <param name="Symbol">The symbol, e.g. "BTCUSDT".</param>
/// <param name="Granularity">The size of the candles.</param>
/// <param name="ModelsFolder">The folder the networks of RnnPredictor are stored in, or "null".</param>
public sealed record BotContext(string Exchange, string Symbol, TimeGranularity Granularity, string ModelsFolder)
    : IDisposable
{
    /// <summary>
    /// What the bots that are prepared for this market share, by key.
    /// </summary>
    private readonly Dictionary<string, IDisposable> _shared = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Copy constructor: the copy describes the same market and shares nothing yet,
    /// so that what one context releases is never used by another.
    /// </summary>
    private BotContext(BotContext other)
    {
        ArgumentNullException.ThrowIfNull(other);

        (Exchange, Symbol, Granularity, ModelsFolder) =
            (other.Exchange, other.Symbol, other.Granularity, other.ModelsFolder);
        _shared = new Dictionary<string, IDisposable>(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Returns the thing with the given key that the bots of this market share; it is created on the first
    /// request and released with the context. So two bots that follow the same network load it once.
    /// </summary>
    /// <param name="key">The key of the thing.</param>
    /// <param name="create">Creates the thing.</param>
    public T Share<T>(string key, Func<T> create) where T : class, IDisposable
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(create);

        if (_shared.TryGetValue(key, out var existing))
            return existing as T ?? throw new InvalidOperationException($"\"{key}\" is shared as another type.");

        var result = create() ?? throw new InvalidOperationException($"\"{key}\" could not be created.");
        _shared[key] = result;
        return result;
    }

    /// <summary>
    /// Releases what the bots share.
    /// </summary>
    public void Dispose()
    {
        foreach (var shared in _shared.Values)
            shared.Dispose();

        _shared.Clear();
    }
}

/// <summary>
/// Explanation of a kind of bot, shown by its "?" button.
/// </summary>
/// <param name="Meaning">What the bot does.</param>
/// <param name="WorksWhen">The markets the rule suits.</param>
/// <param name="FailsWhen">The markets the rule does badly in, and what to watch.</param>
public sealed record BotPresetHelp(string Meaning, string WorksWhen, string FailsWhen);

/// <summary>
/// A bot that is ready to be tested on a market: what a preset makes of a definition.
/// </summary>
public abstract class PreparedBot : IDisposable
{
    /// <summary>
    /// Why the bot can't be tested on the market, or "null" if it can.
    /// </summary>
    public string Problem { get; protected init; }

    /// <summary>
    /// The number of candles the bot needs before the candle of its first decision
    /// (see <see cref="IBotIndicator.WarmUp"/>).
    /// </summary>
    public virtual int WarmUp => 0;

    /// <summary>
    /// "True" if the bot has orders waiting at levels of the price (see <see cref="IBotIndicator.TradesAtLevel"/>).
    /// </summary>
    public virtual bool TradesAtLevel => false;

    /// <summary>
    /// The symbol of a second coin whose candles the bot needs, or "null" if it needs none.
    /// </summary>
    public virtual string AuxiliarySymbol => null;

    /// <summary>
    /// Returns the bot for the given candles: its indicator, its direction and its steps.
    /// </summary>
    /// <param name="candles">The candles the bot is going to be replayed on, the oldest first.</param>
    /// <param name="auxiliaryCandles">The candles of <see cref="AuxiliarySymbol"/>, or "null" if there is none.</param>
    public abstract LadderSetup CreateSetup(IReadOnlyList<KLine> candles, IReadOnlyList<KLine> auxiliaryCandles);

    /// <summary>
    /// Checks that the given bot is able to decide on the given candles. Returns the reason
    /// the bot can't be tested, or "null" if it can; a lesser problem is told in <paramref name="warning"/>.
    /// </summary>
    /// <param name="setup">The bot returned by <see cref="CreateSetup"/>.</param>
    /// <param name="candles">The candles the bot is replayed on.</param>
    /// <param name="first">Index of the first candle of the tested period.</param>
    /// <param name="warning">What to keep in mind about the result of the bot, or "null".</param>
    public virtual string Check(LadderSetup setup, IReadOnlyList<KLine> candles, int first,
        out string warning)
    {
        warning = null;
        return null;
    }

    /// <summary>
    /// Releases what the bot holds for itself. What it shares with others belongs to the <see cref="BotContext"/>.
    /// </summary>
    public virtual void Dispose() {}
}

/// <summary>
/// A bot that needs nothing but the prices.
/// </summary>
public sealed class PreparedLadder(LadderSetup setup) : PreparedBot
{
    /// <inheritdoc/>
    public override int WarmUp => setup.WarmUp;

    /// <inheritdoc/>
    public override bool TradesAtLevel => setup.Indicator.TradesAtLevel;

    /// <inheritdoc/>
    public override LadderSetup CreateSetup(IReadOnlyList<KLine> candles,
        IReadOnlyList<KLine> auxiliaryCandles) => setup;
}

/// <summary>
/// A bot that can't be tested, and the reason.
/// </summary>
public sealed class UnusableBot : PreparedBot
{
    /// <summary>
    /// Constructor.
    /// </summary>
    public UnusableBot(string problem) => Problem = problem ?? throw new ArgumentNullException(nameof(problem));

    /// <inheritdoc/>
    public override LadderSetup CreateSetup(IReadOnlyList<KLine> candles,
        IReadOnlyList<KLine> auxiliaryCandles) => throw new InvalidOperationException(Problem);
}

/// <summary>
/// A kind of bot: a named way to fill in the general bot (<see cref="LadderSetup"/>), with a short list
/// of parameters that describe themselves.
/// </summary>
/// <remarks>
/// A preset is all the user interface knows of a bot: it builds the inputs from <see cref="Parameters"/>,
/// shows <see cref="Describe"/> in its lists and hands the definition back for testing. What a preset makes
/// of a definition is its own business: an indicator, a direction and steps.
/// </remarks>
public abstract class BotPreset
{
    /// <summary>
    /// Identifier of the preset; it is stored with the definitions and must never change.
    /// </summary>
    public abstract string Id { get; }

    /// <summary>
    /// Name of the preset, e.g. "SMA".
    /// </summary>
    public abstract string Name { get; }

    /// <summary>
    /// The explanation of the preset.
    /// </summary>
    public abstract BotPresetHelp Help { get; }

    /// <summary>
    /// The parameters of the preset, in the order they are shown in.
    /// </summary>
    public virtual IReadOnlyList<BotParameter> Parameters => [];

    /// <summary>
    /// Returns a definition of this preset with the default values of its parameters.
    /// </summary>
    public BotDefinition CreateDefinition()
    {
        var result = new BotDefinition { PresetId = Id };

        foreach (var parameter in Parameters)
            result.SetValue(parameter.Key, parameter.Default);

        return result;
    }

    /// <summary>
    /// Returns what is wrong with the values of the given definition, or "null" if they are valid.
    /// </summary>
    public string GetProblem(BotDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);

        if (definition.PresetId != Id)
            return $"The bot is not a \"{Name}\" bot.";

        // A parameter the bot does not have is not checked: what it holds does not matter.
        foreach (var parameter in Parameters)
            if (parameter.AppliesTo(definition) && parameter.GetProblem(GetValue(definition, parameter)) is { } problem)
                return problem;

        return GetCombinationProblem(definition);
    }

    /// <summary>
    /// Returns the value the given definition has for the given parameter of this preset, written the way
    /// the values are stored: the stored one, or the one that stands for a missing one.
    /// </summary>
    public virtual string GetValue(BotDefinition definition, BotParameter parameter)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(parameter);

        return definition.GetValue(parameter.Key) ?? parameter.Default;
    }

    /// <summary>
    /// Returns what is wrong with the valid values of the given definition taken together, or "null".
    /// </summary>
    protected virtual string GetCombinationProblem(BotDefinition definition) => null;

    /// <summary>
    /// Returns the name of the bot with the given definition, e.g. "SMA(20)";
    /// the name of the preset if the definition is not valid.
    /// </summary>
    public string Describe(BotDefinition definition)
    {
        try
        {
            return definition != null && GetProblem(definition) == null ? DescribeValid(definition) : Name;
        }
        catch (Exception)
        {
            // A bot that can't be made of its values, whatever the check said, has no name of its own.
            return Name;
        }
    }

    /// <summary>
    /// Returns what is wrong with the given steps of a bot of the given direction, or "null" if they can be
    /// told apart: levels that were entered as different numbers may be the same number once they are
    /// calculated with.
    /// </summary>
    protected static string GetStepsProblem(IReadOnlyList<LadderStep> steps, LadderDirection direction)
    {
        var isValid = steps.All(x => double.IsFinite(x.BuyLevel) && !double.IsNaN(x.SellLevel) &&
                                     (direction == LadderDirection.Trend
                                         ? x.SellLevel <= x.BuyLevel
                                         : x.BuyLevel < x.SellLevel && double.IsFinite(x.SellLevel)));

        return isValid ? null : LevelsTooClose;
    }

    /// <summary>
    /// What is said of levels that can't be told apart.
    /// </summary>
    protected const string LevelsTooClose =
        "The levels are too close to each other to be told apart: widen the range or use fewer steps.";

    /// <summary>
    /// Returns the name of the bot with the given valid definition.
    /// </summary>
    protected abstract string DescribeValid(BotDefinition definition);

    /// <summary>
    /// Makes the bot with the given definition ready to be tested on the given market. Never throws for
    /// a definition of this preset: a bot that can't be tested says why (<see cref="PreparedBot.Problem"/>).
    /// </summary>
    public PreparedBot Prepare(BotDefinition definition, BotContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (GetProblem(definition) is { } problem)
            return new UnusableBot(problem);

        try
        {
            return PrepareValid(definition, context);
        }
        catch (Exception e)
        {
            return new UnusableBot(e.Message);
        }
    }

    /// <summary>
    /// Makes the bot with the given valid definition ready to be tested on the given market.
    /// </summary>
    protected abstract PreparedBot PrepareValid(BotDefinition definition, BotContext context);

    /// <summary>
    /// Returns the value of the given whole-number parameter of the given valid definition.
    /// </summary>
    protected int GetInteger(BotDefinition definition, BotParameter parameter) =>
        (int)GetNumber(definition, parameter);

    /// <summary>
    /// Returns the value of the given numeric parameter of the given valid definition.
    /// </summary>
    protected decimal GetNumber(BotDefinition definition, BotParameter parameter) =>
        parameter.TryGetNumber(GetValue(definition, parameter), out var result)
            ? result
            : throw new ArgumentException($"The value of \"{parameter.Label}\" is not a number.", nameof(definition));
}
