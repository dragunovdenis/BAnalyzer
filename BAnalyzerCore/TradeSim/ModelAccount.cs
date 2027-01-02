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

namespace BAnalyzerCore.TradeSim;

/// <summary>
/// The simulated account of a model of the AI Helper: the model alone trades in it, within <see cref="TradingRules"/>.
/// </summary>
/// <remarks>
/// Not thread-safe, like the <see cref="TradeSimulator"/>: all the calls are expected to be made from one thread.
/// </remarks>
public sealed class ModelAccount
{
    /// <summary>
    /// The largest number of records of the journal; the oldest ones are dropped. The trades stay in the account.
    /// </summary>
    public const int MaxJournalLength = 2000;

    /// <summary>
    /// The largest number of characters that are kept of each text of a record.
    /// </summary>
    public const int MaxTextLength = 500;

    private readonly List<ModelAccountEvent> _journal;

    /// <summary>
    /// Constructor.
    /// </summary>
    /// <param name="state">The state of the account (it is copied).</param>
    /// <exception cref="ArgumentException">If the state is not valid.</exception>
    public ModelAccount(ModelAccountState state)
    {
        if (ModelAccountState.Validate(state) is { } problem)
            throw new ArgumentException(problem, nameof(state));

        Model = state.Model;
        CreatedUtc = state.CreatedUtc;
        Capital = state.Capital;
        Restarts = state.Restarts;
        Simulator = new TradeSimulator(state.Account);
        _journal = state.Journal.ToList();
    }

    /// <summary>
    /// Opens an account for the given model.
    /// </summary>
    /// <param name="model">The model.</param>
    /// <param name="capital">The money (USDT) it gets.</param>
    /// <param name="utcNow">The current time (UTC).</param>
    /// <param name="restarts">How many accounts the model had before.</param>
    public static ModelAccount Open(string model, decimal capital, DateTime utcNow, int restarts = 0)
    {
        var account = new TradeSimulator();

        if (!account.Deposit(capital, utcNow, out var error))
            throw new ArgumentException(error, nameof(capital));

        var result = new ModelAccount(new ModelAccountState
        {
            Model = model, CreatedUtc = utcNow, Capital = capital, Account = account.Snapshot(),
            Restarts = restarts,
        });

        result.AddToJournal(new ModelAccountEvent
        {
            TimeUtc = utcNow, Kind = ModelAccountEventKind.Opened,
            Text = $"Opened with {TradeSimulator.Format(capital)} {TradeSimulator.QuoteAsset}." + restarts switch
            {
                0 => string.Empty,
                1 => " The model was started over once.",
                _ => $" The model was started over {restarts} times.",
            },
        });

        return result;
    }

    /// <summary>
    /// The model the account belongs to.
    /// </summary>
    public string Model { get; }

    /// <summary>
    /// The moment (UTC) the account was opened at.
    /// </summary>
    public DateTime CreatedUtc { get; }

    /// <summary>
    /// The money (USDT) the account was opened with.
    /// </summary>
    public decimal Capital { get; }

    /// <summary>
    /// How many times the model was started over, so how many accounts it had before this one.
    /// </summary>
    public int Restarts { get; }

    /// <summary>
    /// The balances and the trades.
    /// </summary>
    public TradeSimulator Simulator { get; }

    /// <summary>
    /// What has happened, the oldest first.
    /// </summary>
    public IReadOnlyList<ModelAccountEvent> Journal => _journal;

    /// <summary>
    /// Why the account could not be saved the last time, or "null" if it was.
    /// </summary>
    public string SaveError { get; internal set; }

    /// <summary>
    /// Raised after something was added to the journal and saved, or could not be saved.
    /// </summary>
    public event EventHandler Changed;

    /// <summary>
    /// Raises <see cref="Changed"/>.
    /// </summary>
    internal void OnChanged() => Changed?.Invoke(this, EventArgs.Empty);

    /// <summary>
    /// Returns a copy of the state suitable for persisting.
    /// </summary>
    public ModelAccountState Snapshot() => new()
    {
        Model = Model, CreatedUtc = CreatedUtc, Capital = Capital, Journal = _journal.ToList(),
        Account = Simulator.Snapshot(), Restarts = Restarts,
    };

    /// <summary>
    /// Returns "true" if the given state is that of the account as it is now: every change is in the journal.
    /// </summary>
    internal bool IsSameAs(ModelAccountState state) =>
        Model == state.Model && CreatedUtc == state.CreatedUtc && Restarts == state.Restarts &&
        Simulator.Trades.Count == state.Account.Trades.Count && _journal.SequenceEqual(state.Journal);

    /// <summary>
    /// Adds the given record to the journal and returns it as it was added.
    /// </summary>
    internal ModelAccountEvent AddToJournal(ModelAccountEvent record)
    {
        record = record with
        {
            Text = Shorten(record.Text), Reason = Shorten(record.Reason), Question = Shorten(record.Question),
        };
        _journal.Add(record);

        if (_journal.Count > MaxJournalLength)
            _journal.RemoveRange(0, _journal.Count - MaxJournalLength);

        return record;

        static string Shorten(string text)
        {
            text = text?.Trim();

            if (text is not { Length: > MaxTextLength })
                return text;

            // A character of two parts, such as an emoji, is not cut in half.
            return text[..(char.IsHighSurrogate(text[MaxTextLength - 1]) ? MaxTextLength - 1 : MaxTextLength)] + "…";
        }
    }

    /// <summary>
    /// Returns what a coin of the present holding has cost on average (USDT, with the fees), or "null" if
    /// the account holds none of it. A sale takes coins of the average price away.
    /// </summary>
    public decimal? GetAveragePrice(string asset)
    {
        var (coins, cost) = (0m, 0m);

        foreach (var trade in Simulator.Trades.Where(x => x.Asset == asset))
            if (trade.Side == TradeSide.Buy)
            {
                coins += trade.CoinAmount - (trade.FeeAsset == asset ? trade.Fee : 0m);
                cost += trade.QuoteAmount;
            }
            else
            {
                var left = coins - trade.CoinAmount;
                cost = left > 0 ? cost * (left / coins) : 0m;
                coins = Math.Max(left, 0m);
            }

        return coins > 0 ? cost / coins : null;
    }

    /// <summary>
    /// Returns the largest percentage of the free USDT that can be spent on the given coin now, and the rule
    /// that sets the limit. The percentage is zero if nothing can be bought.
    /// </summary>
    /// <param name="asset">The coin, or "null" for one the account does not hold.</param>
    /// <param name="valuation">The value of the account.</param>
    /// <param name="rules">The rules.</param>
    public static (int Percent, string Rule) GetMaxPurchase(string asset, PortfolioValuation valuation,
        TradingRules rules)
    {
        ArgumentNullException.ThrowIfNull(valuation);
        ArgumentNullException.ThrowIfNull(rules);

        var room = GetRoom(asset, valuation, rules, out var rule);

        if (valuation.Cash <= 0 || room <= 0)
            return (0, valuation.Cash <= 0 ? $"there is no free {TradeSimulator.QuoteAsset}" : rule);

        var percent = (int)Math.Min(100m, decimal.Floor(room / valuation.Cash * 100));

        if (TradeSimulator.RoundDown(valuation.Cash * percent / 100) >= rules.MinOrder)
            return (percent, rule);

        return (0, valuation.Cash < rules.MinOrder ? DescribeMinimum(rules)
            : room < rules.MinOrder ? $"{rule}, and {DescribeMinimum(rules)}" : rule);
    }

    /// <summary>
    /// Returns how much USDT can be spent on the given coin by the rules, and the rule that sets the limit.
    /// </summary>
    /// <param name="asset">The coin, or "null" for one the account does not hold.</param>
    /// <param name="valuation">The value of the account.</param>
    /// <param name="rules">The rules.</param>
    /// <param name="rule">The rule that sets the limit.</param>
    /// <param name="tolerance">By how much (a fraction) the limits may be exceeded.</param>
    private static decimal GetRoom(string asset, PortfolioValuation valuation, TradingRules rules, out string rule,
        decimal tolerance = 0)
    {
        var held = valuation.Holdings.FirstOrDefault(x => x.Asset == asset)?.Value ?? 0m;
        var perPurchase = valuation.Total * rules.MaxPurchaseShare * (1 + tolerance);
        var perCoin = valuation.Total * rules.MaxCoinShare * (1 + tolerance) - held;

        rule = perPurchase <= perCoin
            ? $"a purchase may be at most {FormatPercent(rules.MaxPurchaseShare)} of the value of the account"
            : $"one coin may be at most {FormatPercent(rules.MaxCoinShare)} of the value of the account";

        return Math.Min(perPurchase, perCoin);
    }

    /// <summary>
    /// Turns what a model wants into an order, or says why it is against the rules.
    /// </summary>
    /// <param name="exchange">The name of the exchange the price is from.</param>
    /// <param name="symbol">The trading pair, which must be quoted in USDT.</param>
    /// <param name="side">Buy or sell.</param>
    /// <param name="percent">How much of the free USDT to spend, or of the held coins to sell (1 to 100).</param>
    /// <param name="valuation">The value of the account at the current prices, that of the coin included.</param>
    /// <param name="price">The current price of the coin.</param>
    /// <param name="rules">The rules.</param>
    /// <param name="problem">What is wrong, in a sentence for the model, or "null".</param>
    /// <returns>The order, or "null" if there is a problem.</returns>
    public TradeOrder CreateOrder(string exchange, string symbol, TradeSide side, int percent,
        PortfolioValuation valuation, decimal price, TradingRules rules, out string problem)
    {
        ArgumentNullException.ThrowIfNull(valuation);
        ArgumentNullException.ThrowIfNull(rules);

        if (!TradeSimulator.TryGetAsset(symbol, out var asset))
        {
            problem = $"\"{symbol}\" is not a trading pair with {TradeSimulator.QuoteAsset}, such as BTCUSDT.";
            return null;
        }

        if (percent is < 1 or > 100)
        {
            problem = "The percentage must be a whole number from 1 to 100.";
            return null;
        }

        problem = side == TradeSide.Buy
            ? CheckPurchase(asset, percent, valuation, rules, out var amount)
            : CheckSale(asset, percent, price, rules, out amount);

        if (problem != null)
            return null;

        var order = new TradeOrder(exchange, symbol, side, amount,
            side == TradeSide.Buy ? AmountUnit.Quote : AmountUnit.Coin);
        var quote = Simulator.Quote(order, price);
        problem = quote.IsValid ? null : quote.Message;

        return quote.IsValid ? order : null;
    }

    /// <summary>
    /// Returns what has made the given order break the rules since it was created, or "null". The prices can have
    /// moved a little: a purchase may be larger than allowed by <see cref="TradeSimulator.DefaultPriceTolerance"/>.
    /// </summary>
    /// <param name="order">The order.</param>
    /// <param name="valuation">The value of the account at the current prices.</param>
    /// <param name="rules">The rules.</param>
    public static string CheckAgain(TradeOrder order, PortfolioValuation valuation, TradingRules rules)
    {
        ArgumentNullException.ThrowIfNull(order);
        ArgumentNullException.ThrowIfNull(valuation);
        ArgumentNullException.ThrowIfNull(rules);

        if (order.Side != TradeSide.Buy || !TradeSimulator.TryGetAsset(order.Symbol, out var asset) ||
            order.Amount <= GetRoom(asset, valuation, rules, out _, TradeSimulator.DefaultPriceTolerance))
            return null;

        var cause = valuation.IsComplete ? "The account has changed in the meantime."
            : "Not every coin of the account has a price any more.";

        return $"{cause} {DescribeLimit(asset, valuation, rules)}";
    }

    /// <summary>
    /// Returns what is wrong with a purchase for the given percentage of the free USDT, or "null"; and its amount.
    /// </summary>
    private static string CheckPurchase(string asset, int percent, PortfolioValuation valuation, TradingRules rules,
        out decimal amount)
    {
        amount = TradeSimulator.RoundDown(valuation.Cash * percent / 100);

        if (GetMaxPurchase(asset, valuation, rules).Percent == 0 || amount > GetRoom(asset, valuation, rules, out _))
            return DescribeLimit(asset, valuation, rules);

        return amount < rules.MinOrder
            ? $"{percent} % of the free {TradeSimulator.QuoteAsset} are only {TradeSimulator.Format(amount)} " +
              $"{TradeSimulator.QuoteAsset}, and {DescribeMinimum(rules)}."
            : null;
    }

    /// <summary>
    /// Returns what is wrong with a sale of the given percentage of the held coins, or "null"; and its amount.
    /// </summary>
    private string CheckSale(string asset, int percent, decimal price, TradingRules rules, out decimal amount)
    {
        var held = Simulator.GetBalance(asset);
        amount = percent == 100 ? held : TradeSimulator.RoundDown(held * percent / 100);

        if (held == 0)
            return $"The account holds no {asset}, and only what it holds can be sold.";

        return percent < 100 && amount * price < rules.MinOrder
            ? $"{percent} % of the held {asset} are worth less than {TradeSimulator.Format(rules.MinOrder)} " +
              $"{TradeSimulator.QuoteAsset}, which is too little for an order. 100 % can always be sold."
            : null;
    }

    /// <summary>
    /// Says how much can be spent on the given coin now, and why not more.
    /// </summary>
    private static string DescribeLimit(string asset, PortfolioValuation valuation, TradingRules rules)
    {
        var (max, rule) = GetMaxPurchase(asset, valuation, rules);

        return max == 0 ? $"No {asset} can be bought now, because {rule}."
            : $"At most {max} % of the free {TradeSimulator.QuoteAsset} can be spent on {asset} now, because {rule}.";
    }

    /// <summary>
    /// Names the rule about the smallest order.
    /// </summary>
    private static string DescribeMinimum(TradingRules rules) =>
        $"an order must be worth at least {TradeSimulator.Format(rules.MinOrder)} {TradeSimulator.QuoteAsset}";

    /// <summary>
    /// Formats the given fraction as a percentage.
    /// </summary>
    private static string FormatPercent(decimal fraction) =>
        (fraction * 100).ToString("0.##", CultureInfo.InvariantCulture) + " %";
}
