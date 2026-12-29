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

namespace BAnalyzerCore.Bots;

/// <summary>
/// The direction the steps of a ladder work in.
/// </summary>
public enum LadderDirection
{
    /// <summary>
    /// Buy what rises: a step buys when the indicator is above its buy level
    /// and sells when the indicator is at or below its sell level.
    /// </summary>
    Trend = 0,

    /// <summary>
    /// Buy what fell: a step buys when the indicator is below its buy level
    /// and sells when the indicator is above its sell level.
    /// </summary>
    Reversion = 1,
}

/// <summary>
/// A step of a ladder: the two levels on the indicator at which a slot of the money of the bot goes into
/// the coin and back into USDT.
/// </summary>
/// <param name="BuyLevel">The level at which the step buys.</param>
/// <param name="SellLevel">The level at which the step sells.</param>
public readonly record struct LadderStep(double BuyLevel, double SellLevel);

/// <summary>
/// A change of a step of a ladder: a purchase or a sale with the whole slot of the step.
/// </summary>
/// <param name="Step">Index of the step.</param>
/// <param name="IsPurchase">"True" if the step buys the coin, "false" if it sells it.</param>
/// <param name="Price">The price the step trades at.</param>
public readonly record struct LadderFill(int Step, bool IsPurchase, double Price);

/// <summary>
/// The general bot as a preset describes it: an indicator, a direction and steps.
/// </summary>
/// <remarks>
/// <para>
/// The bot watches one indicator and owns a number of steps. Each step has a slot of the money of the bot,
/// which is either in USDT or in the coin, and two levels on the indicator: it buys at the one and sells
/// at the other (see <see cref="LadderDirection"/>). Between its levels a step keeps what it has, and while
/// the indicator has no value every step is in USDT.
/// </para>
/// <para>
/// One step with both levels at zero is "hold the coin while the indicator is positive", which is what
/// the trend followers do; a step with the sell level away from the buy level does not flip at every small
/// crossing; many steps on the price itself are a grid.
/// </para>
/// </remarks>
public sealed class LadderSetup
{
    /// <summary>
    /// Constructor.
    /// </summary>
    /// <param name="name">Name of the bot, e.g. "SMA(20)".</param>
    /// <param name="rule">The rule of the bot in words.</param>
    /// <param name="indicator">The indicator the bot watches.</param>
    /// <param name="direction">The direction the steps work in.</param>
    /// <param name="steps">The steps; a trend step sells at or below its buy level, a reversion step above it.
    /// The sell level of a trend step may be minus infinity: such a step never sells.</param>
    /// <param name="relativeToStartPrice">"True" if the levels are factors of the price the bot starts at
    /// (1.05 = 5 % above it) instead of values of the indicator; only for an indicator that is the price.</param>
    public LadderSetup(string name, string rule, IBotIndicator indicator, LadderDirection direction,
        IReadOnlyList<LadderStep> steps, bool relativeToStartPrice = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(rule);
        ArgumentNullException.ThrowIfNull(indicator);
        ArgumentNullException.ThrowIfNull(steps);

        if (steps.Count == 0)
            throw new ArgumentException("A bot needs at least one step.", nameof(steps));

        if (relativeToStartPrice && !indicator.TradesAtLevel)
            throw new ArgumentException("Only levels on the price can be relative to the price at the start.",
                nameof(relativeToStartPrice));

        foreach (var step in steps)
        {
            var isValid = direction == LadderDirection.Trend
                ? double.IsFinite(step.BuyLevel) && step.SellLevel <= step.BuyLevel
                : double.IsFinite(step.BuyLevel) && double.IsFinite(step.SellLevel) && step.BuyLevel < step.SellLevel;

            if (!isValid)
                throw new ArgumentException(direction == LadderDirection.Trend
                    ? "A trend step must sell at or below the level it buys at."
                    : "A reversion step must sell above the level it buys at.", nameof(steps));
        }

        Name = name;
        Rule = rule;
        Indicator = indicator;
        Direction = direction;
        Steps = steps.ToArray();
        RelativeToStartPrice = relativeToStartPrice;
    }

    /// <summary>
    /// Name of the bot, e.g. "SMA(20)".
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// The rule of the bot in words.
    /// </summary>
    public string Rule { get; }

    /// <summary>
    /// The indicator the bot watches.
    /// </summary>
    public IBotIndicator Indicator { get; }

    /// <summary>
    /// The direction the steps work in.
    /// </summary>
    public LadderDirection Direction { get; }

    /// <summary>
    /// The steps.
    /// </summary>
    public IReadOnlyList<LadderStep> Steps { get; }

    /// <summary>
    /// "True" if the levels are factors of the price the bot starts at.
    /// </summary>
    public bool RelativeToStartPrice { get; }

    /// <summary>
    /// The number of candles the bot needs before the candle of its first decision
    /// (see <see cref="IBotIndicator.WarmUp"/>).
    /// </summary>
    public int WarmUp => Indicator.WarmUp;

    /// <summary>
    /// The open time (UTC) of the first candle the bot may be tested on, or "null" if it may be tested on any.
    /// </summary>
    public DateTime? AvailableFrom => Indicator.AvailableFrom;
}

/// <summary>
/// The state machine of a ladder: which of its steps are in the coin, and how they change.
/// It knows nothing about money (see <see cref="SlotAccount"/>).
/// </summary>
/// <remarks>
/// <para>
/// A bot whose indicator is calculated from closing prices decides at the close of a candle and trades at
/// that closing price. A bot on the price itself has orders waiting at its levels, so it trades when a
/// candle reaches a level, at the level, or at the opening price if the candle opened beyond it. Touching
/// a level is enough there, and a step changes at most once per candle: a candle that touches both levels
/// of a step does not tell which came first.
/// </para>
/// </remarks>
public sealed class LadderBot
{
    /// <summary>
    /// What the bot is.
    /// </summary>
    private readonly LadderSetup _setup;

    /// <summary>
    /// "True" for the steps whose slot is in the coin.
    /// </summary>
    private readonly bool[] _inCoin;

    /// <summary>
    /// The levels the steps buy at, on the indicator.
    /// </summary>
    private readonly double[] _buyLevels;

    /// <summary>
    /// The levels the steps sell at, on the indicator.
    /// </summary>
    private readonly double[] _sellLevels;

    /// <summary>
    /// Constructor.
    /// </summary>
    public LadderBot(LadderSetup setup)
    {
        _setup = setup ?? throw new ArgumentNullException(nameof(setup));
        _inCoin = new bool[setup.Steps.Count];
        _buyLevels = setup.Steps.Select(x => x.BuyLevel).ToArray();
        _sellLevels = setup.Steps.Select(x => x.SellLevel).ToArray();
    }

    /// <summary>
    /// Constructor: a bot that has started before and goes on from where it was.
    /// </summary>
    /// <param name="setup">What the bot is.</param>
    /// <param name="startPrice">The price the bot has started at.</param>
    /// <param name="inCoin">For each step, whether its slot is in the coin.</param>
    public LadderBot(LadderSetup setup, double startPrice, IReadOnlyList<bool> inCoin) : this(setup)
    {
        ArgumentNullException.ThrowIfNull(inCoin);

        if (inCoin.Count != _inCoin.Length)
            throw new ArgumentException($"The bot has {_inCoin.Length} steps, not {inCoin.Count}.", nameof(inCoin));

        Begin(startPrice);

        for (var i = 0; i < _inCoin.Length; i++)
            _inCoin[i] = inCoin[i];
    }

    /// <summary>
    /// Marks the bot as started at the given price, which places the levels that are relative to it.
    /// </summary>
    private void Begin(double price)
    {
        if (!(double.IsFinite(price) && price > 0))
            throw new ArgumentOutOfRangeException(nameof(price), price, "The price must be positive.");

        IsStarted = true;
        StartPrice = price;

        if (!_setup.RelativeToStartPrice)
            return;

        for (var i = 0; i < _inCoin.Length; i++)
        {
            _buyLevels[i] = price * _setup.Steps[i].BuyLevel;
            _sellLevels[i] = price * _setup.Steps[i].SellLevel;
        }
    }

    /// <summary>
    /// The number of steps.
    /// </summary>
    public int StepCount => _inCoin.Length;

    /// <summary>
    /// "True" once the bot has made its first decision.
    /// </summary>
    public bool IsStarted { get; private set; }

    /// <summary>
    /// The price the bot has started at ("not a number" before the start).
    /// </summary>
    public double StartPrice { get; private set; } = double.NaN;

    /// <summary>
    /// Returns "true" if the slot of the step with the given index is in the coin.
    /// </summary>
    public bool IsInCoin(int step) => _inCoin[step];

    /// <summary>
    /// Returns the level the step with the given index buys at (a price, for levels relative to the start).
    /// </summary>
    public double GetBuyLevel(int step) => _buyLevels[step];

    /// <summary>
    /// Returns the level the step with the given index sells at (a price, for levels relative to the start).
    /// </summary>
    public double GetSellLevel(int step) => _sellLevels[step];

    /// <summary>
    /// Returns "true" if a step in USDT with the given buy level buys at the given value of the indicator.
    /// </summary>
    private bool IsToBuy(double value, double level) =>
        _setup.Direction == LadderDirection.Trend ? value > level : value < level;

    /// <summary>
    /// Returns "true" if a step in the coin with the given sell level sells at the given value of the
    /// indicator. Without a value there is no reason to hold the coin.
    /// </summary>
    private bool IsToSell(double value, double level) => double.IsNaN(value) ||
        (_setup.Direction == LadderDirection.Trend ? value <= level : value > level);

    /// <summary>
    /// Makes the first decision of the bot: every step applies its rule to the given value of the indicator.
    /// A step whose condition to buy holds buys at once, the others start in USDT.
    /// </summary>
    /// <param name="value">The value of the indicator ("not a number" if it has none).</param>
    /// <param name="price">The price at the moment of the decision; the steps that buy pay it.</param>
    /// <param name="fills">Gets the steps that buy.</param>
    public void Start(double value, double price, ICollection<LadderFill> fills)
    {
        ArgumentNullException.ThrowIfNull(fills);

        if (IsStarted)
            throw new InvalidOperationException("The bot has already started.");

        Begin(price);

        for (var i = 0; i < _inCoin.Length; i++)
        {
            if (!IsToBuy(value, _buyLevels[i]))
                continue;

            _inCoin[i] = true;
            fills.Add(new LadderFill(i, true, price));
        }
    }

    /// <summary>
    /// Takes the bot through a candle.
    /// </summary>
    /// <param name="value">The value of the indicator at the close of the candle ("not a number"
    /// if it has none).</param>
    /// <param name="open">The opening price of the candle.</param>
    /// <param name="low">The lowest price of the candle.</param>
    /// <param name="high">The highest price of the candle.</param>
    /// <param name="close">The closing price of the candle.</param>
    /// <param name="fills">Gets the steps that change, with the prices they trade at.</param>
    public void Step(double value, double open, double low, double high, double close,
        ICollection<LadderFill> fills)
    {
        ArgumentNullException.ThrowIfNull(fills);

        if (!IsStarted)
            throw new InvalidOperationException("The bot has not started yet.");

        if (!(double.IsFinite(close) && close > 0))
            throw new ArgumentOutOfRangeException(nameof(close), close, "The closing price must be positive.");

        if (!_setup.Indicator.TradesAtLevel)
        {
            for (var i = 0; i < _inCoin.Length; i++)
                if (_inCoin[i] ? IsToSell(value, _sellLevels[i]) : IsToBuy(value, _buyLevels[i]))
                {
                    _inCoin[i] = !_inCoin[i];
                    fills.Add(new LadderFill(i, _inCoin[i], close));
                }

            return;
        }

        // A candle whose other prices are missing or contradict its close is taken for its close alone.
        if (!(double.IsFinite(open) && open > 0))
            open = close;

        low = double.IsFinite(low) && low > 0 ? Math.Min(low, Math.Min(open, close)) : Math.Min(open, close);
        high = double.IsFinite(high) ? Math.Max(high, Math.Max(open, close)) : Math.Max(open, close);
        var isTrend = _setup.Direction == LadderDirection.Trend;

        for (var i = 0; i < _inCoin.Length; i++)
        {
            // An order to buy what rises, or to sell what rises, waits above the price and is filled
            // when the price comes up to it; the other two wait below.
            var level = _inCoin[i] ? _sellLevels[i] : _buyLevels[i];
            var waitsAbove = _inCoin[i] != isTrend;

            if (waitsAbove ? high < level : low > level)
                continue;

            // A candle that opens beyond the level fills the order at its opening price.
            var price = waitsAbove ? Math.Max(level, open) : Math.Min(level, open);
            _inCoin[i] = !_inCoin[i];
            fills.Add(new LadderFill(i, _inCoin[i], price));
        }
    }
}

/// <summary>
/// The money of a ladder: the capital is split into as many equal slots as the ladder has steps,
/// and a step trades its whole slot.
/// </summary>
/// <remarks>
/// A step that buys turns the USDT of its slot into coins, a step that sells turns the coins back into USDT;
/// the fee is taken from what is received. The gain or the loss of a round trip stays in its slot. The
/// slots do not depend on each other, so the order of the changes within a candle does not matter.
/// </remarks>
public sealed class SlotAccount
{
    /// <summary>
    /// The USDT of each slot.
    /// </summary>
    private readonly double[] _money;

    /// <summary>
    /// The coins of each slot.
    /// </summary>
    private readonly double[] _coins;

    /// <summary>
    /// "True" for the slots that are in the coin.
    /// </summary>
    private readonly bool[] _inCoin;

    /// <summary>
    /// What is left of what is received, after the fee.
    /// </summary>
    private readonly double _afterFee;

    /// <summary>
    /// Constructor.
    /// </summary>
    /// <param name="slotCount">The number of slots.</param>
    /// <param name="feeRate">The fee charged on every purchase and sale (a fraction).</param>
    /// <param name="capital">The money the slots share at the start.</param>
    public SlotAccount(int slotCount, double feeRate, double capital = 1)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(slotCount, 1);

        if (!(feeRate >= 0 && feeRate < 1))
            throw new ArgumentOutOfRangeException(nameof(feeRate), feeRate, "The fee must be in [0, 1).");

        if (!(double.IsFinite(capital) && capital > 0))
            throw new ArgumentOutOfRangeException(nameof(capital), capital, "The capital must be positive.");

        _afterFee = 1 - feeRate;
        _money = new double[slotCount];
        _coins = new double[slotCount];
        _inCoin = new bool[slotCount];
        Array.Fill(_money, capital / slotCount);
    }

    /// <summary>
    /// The number of slots.
    /// </summary>
    public int SlotCount => _money.Length;

    /// <summary>
    /// The number of slots that are in the coin.
    /// </summary>
    public int SlotsInCoin { get; private set; }

    /// <summary>
    /// The number of purchases and sales made so far.
    /// </summary>
    public int TradeCount { get; private set; }

    /// <summary>
    /// Returns the USDT of the slot with the given index.
    /// </summary>
    public double GetMoney(int slot) => _money[slot];

    /// <summary>
    /// Returns the coins of the slot with the given index.
    /// </summary>
    public double GetCoins(int slot) => _coins[slot];

    /// <summary>
    /// Makes the given change of a step with the slot of that step.
    /// </summary>
    public void Apply(LadderFill fill)
    {
        if (!(double.IsFinite(fill.Price) && fill.Price > 0))
            throw new ArgumentOutOfRangeException(nameof(fill), fill.Price, "The price must be positive.");

        if (fill.IsPurchase == _inCoin[fill.Step])
            throw new InvalidOperationException(fill.IsPurchase
                ? "The slot is in the coin already." : "The slot holds no coins to sell.");

        if (fill.IsPurchase)
        {
            _coins[fill.Step] = _money[fill.Step] / fill.Price * _afterFee;
            _money[fill.Step] = 0;
            SlotsInCoin++;
        }
        else
        {
            _money[fill.Step] = _coins[fill.Step] * fill.Price * _afterFee;
            _coins[fill.Step] = 0;
            SlotsInCoin--;
        }

        _inCoin[fill.Step] = fill.IsPurchase;
        TradeCount++;
    }

    /// <summary>
    /// Returns the value of all the slots, the coins valued at the given price without a fee.
    /// </summary>
    public double GetValue(double price)
    {
        var result = 0.0;

        for (var i = 0; i < _money.Length; i++)
            result += _money[i] + _coins[i] * price;

        return result;
    }
}
