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

using System.Globalization;
using BAnalyzerCore.DataStructures;
using BAnalyzerCore.TradeSim;
using BAnalyzerCore.Utils;

namespace BAnalyzerCore.Bots;

/// <summary>
/// A bot in the Trade Simulator: a ladder that trades in a simulated account of its own.
/// </summary>
/// <remarks>
/// <para>
/// It knows what a decision of the bot does to its steps and to its account, and keeps the journal. When
/// a decision is due, and on what, is the business of the <see cref="BotRunner"/>. The rules are those of the
/// backtest: both drive the same <see cref="LadderBot"/>.
/// </para>
/// <para>
/// A step only changes when the account has made its trade. So an order that was refused is tried again
/// with the next decision, if the rule still asks for it.
/// </para>
/// </remarks>
public sealed class RunningBot
{
    /// <summary>
    /// The largest number of records of the journal; the oldest ones are dropped. The trades stay
    /// in the account.
    /// </summary>
    public const int MaxJournalLength = 2000;

    /// <summary>
    /// The state, except for the account, which is taken from <see cref="Simulator"/> when it is needed.
    /// </summary>
    private readonly RunningBotState _state;

    /// <summary>
    /// The last refusals that were recorded, by step: the same one is not recorded over and over.
    /// </summary>
    private readonly Dictionary<int, string> _refusals = new();

    /// <summary>
    /// The account of the bot.
    /// </summary>
    public TradeSimulator Simulator { get; }

    /// <summary>
    /// The coin the bot trades.
    /// </summary>
    public string Asset { get; }

    /// <summary>
    /// The name of the bot, e.g. "SMA(20)".
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// Raised after something about the bot has changed.
    /// </summary>
    public event EventHandler Changed;

    /// <summary>
    /// Constructor.
    /// </summary>
    /// <param name="state">The state of the bot, which now belongs to it.</param>
    /// <exception cref="ArgumentException">If the state is not valid.</exception>
    public RunningBot(RunningBotState state)
    {
        if (RunningBotState.Validate(state) is { } problem)
            throw new ArgumentException(problem, nameof(state));

        _state = state;
        Simulator = new TradeSimulator(state.Account);
        TradeSimulator.TryGetAsset(state.Symbol, out var asset);
        Asset = asset;
        Name = BotCatalog.Describe(state.Definition);
    }

    /// <summary>
    /// Returns a new bot that has its money and has not decided anything yet.
    /// </summary>
    /// <param name="definition">What the bot is (it is copied).</param>
    /// <param name="exchange">The name of the exchange.</param>
    /// <param name="symbol">The symbol.</param>
    /// <param name="granularity">The size of the candles.</param>
    /// <param name="capital">The money the bot gets.</param>
    /// <param name="feeRate">The fee of its trades (a fraction).</param>
    /// <param name="price">The current price.</param>
    /// <param name="utcNow">The current time (UTC).</param>
    public static RunningBot Create(BotDefinition definition, string exchange, string symbol,
        TimeGranularity granularity, decimal capital, decimal feeRate, decimal price, DateTime utcNow)
    {
        ArgumentNullException.ThrowIfNull(definition);

        var account = new TradeSimulator();

        if (!account.SetFeeRate(feeRate, out var error) || !account.Deposit(capital, utcNow, out error))
            throw new ArgumentException(error);

        var result = new RunningBot(new RunningBotState
        {
            Id = Guid.NewGuid().ToString("N"),
            Definition = definition.Clone(),
            Exchange = exchange,
            Symbol = symbol,
            Granularity = granularity,
            Capital = capital,
            CreatedUtc = utcNow,
            CreatedPrice = price,
            LastCandleUtc = GetLastClosedCandle(granularity, utcNow),
            LastSeenUtc = utcNow,
            Account = account.Snapshot(),
        });

        result.AddToJournal(utcNow, BotJournalKind.Started,
            $"Started with {Format(capital)} {TradeSimulator.QuoteAsset} at a price of {Format(price)}.");
        return result;
    }

    /// <summary>
    /// The identifier of the bot.
    /// </summary>
    public string Id => _state.Id;

    /// <summary>
    /// What the bot is.
    /// </summary>
    public BotDefinition Definition => _state.Definition;

    /// <summary>
    /// The name of the exchange.
    /// </summary>
    public string Exchange => _state.Exchange;

    /// <summary>
    /// The symbol.
    /// </summary>
    public string Symbol => _state.Symbol;

    /// <summary>
    /// The size of the candles.
    /// </summary>
    public TimeGranularity Granularity => _state.Granularity;

    /// <summary>
    /// The money the bot was given.
    /// </summary>
    public decimal Capital => _state.Capital;

    /// <summary>
    /// The moment (UTC) the bot was started at.
    /// </summary>
    public DateTime CreatedUtc => _state.CreatedUtc;

    /// <summary>
    /// Whether the bot trades.
    /// </summary>
    public BotRunStatus Status => _state.Status;

    /// <summary>
    /// "True" once the bot has made its first decision.
    /// </summary>
    public bool HasDecided => _state.StartPrice != null;

    /// <summary>
    /// The open time (UTC) of the last candle the bot is done with.
    /// </summary>
    public DateTime LastCandleUtc => _state.LastCandleUtc;

    /// <summary>
    /// The moment (UTC) a bot on the price has last seen a price at.
    /// </summary>
    public DateTime LastSeenUtc => _state.LastSeenUtc;

    /// <summary>
    /// The money of the steps; empty until the first decision.
    /// </summary>
    public IReadOnlyList<BotSlot> Slots => _state.Slots;

    /// <summary>
    /// What the bot has done, the oldest first.
    /// </summary>
    public IReadOnlyList<BotJournalEntry> Journal => _state.Journal;

    /// <summary>
    /// The last known price ("null" until there is one).
    /// </summary>
    public decimal? LastPrice { get; private set; }

    /// <summary>
    /// "True" if the bot has orders waiting at levels of the price, "false" if it decides on closed candles,
    /// "null" until it is known.
    /// </summary>
    public bool? TradesAtLevel { get; internal set; }

    /// <summary>
    /// What keeps the bot from deciding at the moment, or "null".
    /// </summary>
    public string Problem { get; private set; }

    /// <summary>
    /// Why the bot could not be saved the last time, or "null" if it was.
    /// </summary>
    public string SaveError { get; internal set; }

    /// <summary>
    /// The value of the account at the last known price ("null" if the bot holds the coin and there is no price).
    /// </summary>
    public decimal? Value
    {
        get
        {
            var coins = Simulator.GetBalance(Asset);
            var money = Simulator.GetBalance(TradeSimulator.QuoteAsset);
            return coins == 0 ? money : LastPrice is { } price ? money + coins * price : null;
        }
    }

    /// <summary>
    /// The return of the bot since its start (a fraction), or "null" if it is not known. Nothing is paid into
    /// the account of a bot or out of it after the start, so it is the change of the value.
    /// </summary>
    public decimal? Return => Value / Capital - 1;

    /// <summary>
    /// What buying the coin at the start of the bot and holding it would have made (a fraction, after the fee
    /// of the purchase), or "null" if there is no price. It ends when the result of the bot is final.
    /// </summary>
    public decimal? HoldingReturn =>
        (_state.EndPrice ?? LastPrice) / _state.CreatedPrice * (1 - Simulator.FeeRate) - 1;

    /// <summary>
    /// Returns the open time of the last candle of the given size that has closed by the given time.
    /// </summary>
    public static DateTime GetLastClosedCandle(TimeGranularity granularity, DateTime utcNow)
    {
        var span = granularity.Span.Ticks;
        return new DateTime(utcNow.Ticks - utcNow.Ticks % span - span, DateTimeKind.Utc);
    }

    /// <summary>
    /// Returns a copy of the state suitable for persisting.
    /// </summary>
    public RunningBotState Snapshot() => new()
    {
        Id = _state.Id,
        Definition = _state.Definition.Clone(),
        Exchange = _state.Exchange,
        Symbol = _state.Symbol,
        Granularity = _state.Granularity,
        Capital = _state.Capital,
        CreatedUtc = _state.CreatedUtc,
        CreatedPrice = _state.CreatedPrice,
        EndPrice = _state.EndPrice,
        Status = _state.Status,
        StartPrice = _state.StartPrice,
        LastCandleUtc = _state.LastCandleUtc,
        LastSeenUtc = _state.LastSeenUtc,
        Slots = _state.Slots.Select(x => new BotSlot { InCoin = x.InCoin, Money = x.Money, Coins = x.Coins }).ToList(),
        Journal = _state.Journal.ToList(),
        Account = Simulator.Snapshot(),
    };

    /// <summary>
    /// Tells the bot the current price, which its value is calculated from.
    /// </summary>
    internal void SetPrice(decimal price) => LastPrice = price;

    /// <summary>
    /// Sets what keeps the bot from deciding ("null" if nothing does).
    /// </summary>
    internal void SetProblem(string problem) => Problem = problem;

    /// <summary>
    /// Raises <see cref="Changed"/>.
    /// </summary>
    internal void OnChanged() => Changed?.Invoke(this, EventArgs.Empty);

    /// <summary>
    /// Remembers that the bot is done with the candle that opened at the given time.
    /// </summary>
    internal void FinishCandle(DateTime openTimeUtc) => _state.LastCandleUtc = openTimeUtc;

    /// <summary>
    /// Remembers that the bot has seen a price at the given time.
    /// </summary>
    internal void MarkSeen(DateTime utcNow) => _state.LastSeenUtc = utcNow;

    /// <summary>
    /// Pauses the bot.
    /// </summary>
    internal void Pause(DateTime utcNow)
    {
        Require(BotRunStatus.Running);
        _state.Status = BotRunStatus.Paused;
        Problem = null;
        AddToJournal(utcNow, BotJournalKind.Paused, "Paused: the steps stay as they are.");
    }

    /// <summary>
    /// Resumes the bot.
    /// </summary>
    internal void Resume(DateTime utcNow)
    {
        Require(BotRunStatus.Paused);
        _state.Status = BotRunStatus.Running;
        AddToJournal(utcNow, BotJournalKind.Resumed, "Resumed.");
    }

    /// <summary>
    /// Ends the bot for good.
    /// </summary>
    /// <param name="sellPrice">The price to sell at what the bot holds; "null" to keep it.</param>
    /// <param name="utcNow">The current time (UTC).</param>
    internal void Stop(decimal? sellPrice, DateTime utcNow)
    {
        if (Status == BotRunStatus.Stopped)
            throw new InvalidOperationException("The bot is stopped already.");

        if (sellPrice is { } price)
        {
            LastPrice = price;

            for (var i = 0; i < _state.Slots.Count; i++)
                if (_state.Slots[i].InCoin)
                    Trade(i, false, price, "the bot is being stopped", utcNow);
        }

        _state.Status = BotRunStatus.Stopped;
        Problem = null;
        var coins = Simulator.GetBalance(Asset);

        // Without coins the value of the bot does not change any more.
        if (coins == 0)
            _state.EndPrice = LastPrice;

        AddToJournal(utcNow, BotJournalKind.Stopped, coins > 0
            ? $"Stopped, still holding {Format(coins)} {Asset}." : "Stopped, holding no coins.");
    }

    /// <summary>
    /// Records that the bot has not followed the market for a while.
    /// </summary>
    internal void RecordGap(string text, DateTime utcNow) => AddToJournal(utcNow, BotJournalKind.Gap, text);

    /// <summary>
    /// Makes a decision of the bot: applies its rule to the given value of the indicator and trades at the
    /// given price. The first decision places the levels and divides the money.
    /// </summary>
    /// <param name="setup">The bot as its preset has made it.</param>
    /// <param name="value">The value of the indicator ("not a number" if it has none).</param>
    /// <param name="price">The current price, which is what the steps that change trade at.</param>
    /// <param name="utcNow">The current time (UTC).</param>
    /// <returns>"True" if a step has changed or an order was refused for a new reason.</returns>
    internal bool Decide(LadderSetup setup, double value, decimal price, DateTime utcNow)
    {
        Require(BotRunStatus.Running);
        LastPrice = price;
        var fills = new List<LadderFill>();
        var marketPrice = (double)price;
        LadderBot bot;

        if (_state.StartPrice is { } startPrice)
        {
            bot = new LadderBot(setup, startPrice, _state.Slots.Select(x => x.InCoin).ToArray());
            // The orders of a bot on the price are compared with the price of this moment only: what
            // happened since the last time the bot looked is not known.
            bot.Step(value, marketPrice, marketPrice, marketPrice, marketPrice, fills);
        }
        else
        {
            bot = new LadderBot(setup);
            bot.Start(value, marketPrice, fills);
            _state.StartPrice = marketPrice;
            DivideMoney(bot.StepCount);
        }

        var isChanged = false;

        foreach (var fill in fills)
        {
            var level = fill.IsPurchase ? bot.GetBuyLevel(fill.Step) : bot.GetSellLevel(fill.Step);
            isChanged |= Trade(fill.Step, fill.IsPurchase, price,
                DescribeReason(setup, value, level, fill.IsPurchase), utcNow);
        }

        // What was refused before and is not asked for any more would be news if it came again.
        foreach (var step in _refusals.Keys.Where(x => fills.All(y => y.Step != x)).ToArray())
            _refusals.Remove(step);

        return isChanged;
    }

    /// <summary>
    /// Divides the money of the account into the given number of equal slots.
    /// What can't be divided goes to the last one.
    /// </summary>
    private void DivideMoney(int count)
    {
        var money = Simulator.GetBalance(TradeSimulator.QuoteAsset);
        var part = TradeSimulator.RoundDown(money / count);

        for (var i = 0; i < count; i++)
            _state.Slots.Add(new BotSlot { Money = i < count - 1 ? part : money - part * (count - 1) });
    }

    /// <summary>
    /// Trades the whole slot of the given step at the given price.
    /// </summary>
    /// <returns>"True" if the trade was made, or refused for a new reason.</returns>
    private bool Trade(int step, bool isPurchase, decimal price, string reason, DateTime utcNow)
    {
        var slot = _state.Slots[step];
        var order = isPurchase
            ? new TradeOrder(Exchange, Symbol, TradeSide.Buy, slot.Money, AmountUnit.Quote)
            : new TradeOrder(Exchange, Symbol, TradeSide.Sell, slot.Coins, AmountUnit.Coin);
        var result = Simulator.Execute(order, price, price, 0, utcNow);
        var label = _state.Slots.Count > 1 ? $"Step {step + 1}: " : string.Empty;

        if (!result.Success)
        {
            var refusal = $"{label}the {(isPurchase ? "purchase" : "sale")} was refused. {result.Message}";

            if (_refusals.GetValueOrDefault(step) == refusal)
                return false;

            _refusals[step] = refusal;
            AddToJournal(utcNow, BotJournalKind.Refused, $"{refusal} The reason of the order: {reason}.");
            return true;
        }

        var trade = result.Trade;
        slot.InCoin = isPurchase;
        slot.Coins = isPurchase ? trade.CoinAmount - trade.Fee : 0;
        slot.Money = isPurchase ? 0 : trade.QuoteAmount - trade.Fee;
        _refusals.Remove(step);

        AddToJournal(utcNow, isPurchase ? BotJournalKind.Bought : BotJournalKind.Sold, isPurchase
            ? $"{label}bought {Format(slot.Coins)} {Asset} for {Format(trade.QuoteAmount)} " +
              $"{TradeSimulator.QuoteAsset} at {Format(price)}; {reason}."
            : $"{label}sold {Format(trade.CoinAmount)} {Asset} for {Format(slot.Money)} " +
              $"{TradeSimulator.QuoteAsset} at {Format(price)}; {reason}.");
        return true;
    }

    /// <summary>
    /// Describes why a step changes.
    /// </summary>
    private static string DescribeReason(LadderSetup setup, double value, double level, bool isPurchase)
    {
        if (double.IsNaN(value))
            return $"there is no value of {setup.Indicator.Description}";

        // A price needs more digits than an indicator to tell on which side of the level it is.
        var (what, digits) = setup.Indicator.TradesAtLevel ? ("the price", 8) : (setup.Indicator.Description, 6);
        return $"{what} is {NumberFormatter.FormatSignificant(value, digits)}, the " +
               $"{(isPurchase ? "buy" : "sell")} level {NumberFormatter.FormatSignificant(level, digits)}";
    }

    /// <summary>
    /// Adds a record to the journal.
    /// </summary>
    private void AddToJournal(DateTime utcNow, BotJournalKind kind, string text)
    {
        _state.Journal.Add(new BotJournalEntry { TimeUtc = utcNow, Kind = kind, Text = text });

        if (_state.Journal.Count > MaxJournalLength)
            _state.Journal.RemoveRange(0, _state.Journal.Count - MaxJournalLength);
    }

    /// <summary>
    /// Throws if the bot has another status than the given one.
    /// </summary>
    private void Require(BotRunStatus status)
    {
        if (Status != status)
            throw new InvalidOperationException($"The bot is {Status.ToString().ToLowerInvariant()}, " +
                                                $"not {status.ToString().ToLowerInvariant()}.");
    }

    /// <summary>
    /// Formats the given amount or price for the journal.
    /// </summary>
    private static string Format(decimal value) => value.ToString("#,0.########", CultureInfo.InvariantCulture);
}
