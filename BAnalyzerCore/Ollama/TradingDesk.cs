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
using BAnalyzerCore.Clients;
using BAnalyzerCore.TradeSim;

namespace BAnalyzerCore.Ollama;

/// <summary>
/// Whether a model can trade in its simulated account.
/// </summary>
public enum TradingMode
{
    /// <summary>
    /// The model is not offered the tools and does not know of the account.
    /// </summary>
    Off = 0,

    /// <summary>
    /// The user confirms every order.
    /// </summary>
    AskUser = 1,

    /// <summary>
    /// Orders within the rules are executed at once.
    /// </summary>
    ByItself = 2,
}

/// <summary>
/// An order that waits for the user.
/// </summary>
/// <param name="Model">The model that wants it.</param>
/// <param name="Percent">The share of the free USDT or of the held coins it asked for.</param>
/// <param name="Quote">The order at the current price.</param>
/// <param name="Reason">Why, in the words of the model.</param>
public sealed record OrderProposal(string Model, int Percent, TradeQuote Quote, string Reason)
{
    /// <summary>
    /// Returns the order in words, for the user who is asked to confirm it.
    /// </summary>
    public string Describe()
    {
        var quote = Quote;
        var money = quote.QuoteAmount.ToString("N2", CultureInfo.InvariantCulture) + " " + TradeSimulator.QuoteAsset;
        var price = quote.Price.ToString("#,0.########", CultureInfo.InvariantCulture);

        return quote.Order.Side == TradeSide.Buy
            ? $"Buy {quote.Asset} for {money} ({Percent} % of its free {TradeSimulator.QuoteAsset}), at about {price}"
            : $"Sell {TradeSimulator.Format(quote.CoinAmount)} {quote.Asset} ({Percent} % of what it holds) for " +
              $"about {money}, at about {price}";
    }
}

/// <summary>
/// A coin in the account of a model.
/// </summary>
/// <param name="Asset">The coin.</param>
/// <param name="Amount">The held quantity.</param>
/// <param name="Price">The current price, or "null" if it is not known.</param>
/// <param name="Value">The value in USDT, or "null" if the price is not known.</param>
/// <param name="AveragePrice">What a coin has cost on average, with the fees.</param>
public sealed record ModelHolding(string Asset, decimal Amount, decimal? Price, decimal? Value, decimal? AveragePrice);

/// <summary>
/// The account of a model at one moment. It does not change, so it can be read from any thread.
/// </summary>
/// <param name="Valuation">The value of the account.</param>
/// <param name="Holdings">The coins, the most valuable first.</param>
/// <param name="Trades">The latest trades, the newest first.</param>
/// <param name="TradeCount">The number of all the trades.</param>
/// <param name="Capital">The money the account was opened with.</param>
/// <param name="CreatedUtc">When it was opened (UTC).</param>
public sealed record ModelAccountView(PortfolioValuation Valuation, IReadOnlyList<ModelHolding> Holdings,
    IReadOnlyList<TradeRecord> Trades, int TradeCount, decimal Capital, DateTime CreatedUtc)
{
    /// <summary>
    /// The return since the start (a fraction), or "null" if not every coin has a price.
    /// </summary>
    public decimal? Return => Valuation.IsComplete ? Valuation.Total / Capital - 1 : null;
}

/// <summary>
/// What has become of an order.
/// </summary>
/// <param name="Trade">The trade, or "null" if there was none.</param>
/// <param name="Problem">Why there was none, in sentences for the model; "null" if there was one.</param>
/// <param name="Account">The account after the trade, valued at the prices of then; "null" if there was none.</param>
public sealed record OrderOutcome(TradeRecord Trade, string Problem, ModelAccountView Account);

/// <summary>
/// Gives the tools of a model access to its simulated account.
/// </summary>
public interface ITradingDesk
{
    /// <summary>
    /// Whether the model can trade at the moment.
    /// </summary>
    TradingMode Mode { get; }

    /// <summary>
    /// What it is allowed to do.
    /// </summary>
    TradingRules Rules { get; }

    /// <summary>
    /// Returns the account of the model that is answering, or what keeps it from being used.
    /// </summary>
    Task<(ModelAccountView Account, string Problem)> GetAccountAsync(CancellationToken ct);

    /// <summary>
    /// Executes an order of the model that is answering, if the rules allow it and, unless the model trades by
    /// itself, the user confirms it.
    /// </summary>
    /// <param name="symbol">The trading pair.</param>
    /// <param name="side">Buy or sell.</param>
    /// <param name="percent">How much of the free USDT to spend, or of the held coins to sell (1 to 100).</param>
    /// <param name="reason">Why, in the words of the model.</param>
    /// <param name="ct">Gives the order up as long as it has not been executed.</param>
    Task<OrderOutcome> PlaceOrderAsync(string symbol, TradeSide side, int percent, string reason,
        CancellationToken ct);
}

/// <summary>
/// Lets the models of the AI Helper trade, each in a simulated account of its own. No real order is ever placed.
/// </summary>
/// <remarks>
/// <para>
/// A model says what it wants: a coin, a side and a percentage. The price, the amounts and the rules are the business
/// of this class. An order against the rules is refused with the reason, not cut down, so that every trade is what
/// the model has decided.
/// </para>
/// <para>
/// Not thread-safe: all the calls are expected to be made from one thread with a synchronization context, or one
/// after the other. The tools of a model run on other threads, so an application with a user interface has to
/// take their calls to its own.
/// </para>
/// </remarks>
/// <param name="store">Keeps the accounts.</param>
/// <param name="client">The exchange the prices are from.</param>
/// <param name="exchange">The name of that exchange.</param>
/// <param name="confirm">Asks the user; the token is canceled when the answer is not waited for any more.</param>
/// <param name="time">The clock.</param>
public sealed class TradingDesk(IModelAccountStore store, IClientCached client, string exchange,
    Func<OrderProposal, CancellationToken, Task<bool>> confirm, TimeProvider time) : ITradingDesk
{
    /// <summary>
    /// The number of trades a model is shown.
    /// </summary>
    public const int MaxListedTrades = 10;

    /// <summary>
    /// The age (in milliseconds) up to which a price is taken from the cache.
    /// </summary>
    private const int PriceStalenessMs = 1000;

    /// <summary>
    /// The accounts that have been used, by model.
    /// </summary>
    private readonly Dictionary<string, ModelAccount> _accounts = new();

    /// <summary>
    /// The models whose account is stored. The others have only looked at theirs.
    /// </summary>
    private readonly HashSet<string> _stored = new();

    /// <summary>
    /// The number of orders that are being dealt with.
    /// </summary>
    private int _openOrders;

    /// <summary>
    /// Whether an order is being dealt with, for example because it waits for the user.
    /// </summary>
    public bool HasOpenOrder => _openOrders > 0;

    /// <summary>
    /// An answer of a model.
    /// </summary>
    /// <param name="Model">The model.</param>
    /// <param name="Question">The question of the user.</param>
    /// <param name="Mode">Whether the model can trade.</param>
    private sealed record Answer(string Model, string Question, TradingMode Mode)
    {
        /// <summary>
        /// The coins with an order that is being dealt with, was executed or was declined by the user.
        /// </summary>
        public HashSet<string> Ordered { get; } = new();
    }

    private Answer _answer = new(null, null, TradingMode.Off);

    /// <summary>
    /// How long the user has to confirm an order.
    /// </summary>
    public static readonly TimeSpan DefaultConfirmationTimeout = TimeSpan.FromMinutes(5);

    /// <summary>
    /// How long the user has to confirm an order; the tests shorten it.
    /// </summary>
    public TimeSpan ConfirmationTimeout { get; init; } = DefaultConfirmationTimeout;

    /// <summary>
    /// How long the exchange has to tell a price.
    /// </summary>
    public TimeSpan PriceTimeout { get; init; } = TimeSpan.FromSeconds(30);

    /// <inheritdoc/>
    public TradingMode Mode => _answer.Mode;

    /// <inheritdoc/>
    public TradingRules Rules { get; set; } = new();

    /// <summary>
    /// The stored accounts, by the names of the models.
    /// </summary>
    public IReadOnlyList<ModelAccount> Accounts => _accounts.Values.Where(x => _stored.Contains(x.Model))
        .OrderBy(x => x.Model, StringComparer.OrdinalIgnoreCase).ToArray();

    /// <summary>
    /// Raised after <see cref="Accounts"/> has changed: there is a new account, or another one for the same model.
    /// </summary>
    public event EventHandler AccountsChanged;

    /// <summary>
    /// Raised after an order of the model that is answering has been dealt with, whatever has become of it.
    /// </summary>
    public event EventHandler<ModelAccountEvent> OrderRecorded;

    /// <summary>
    /// Loads the stored accounts, in place of those that were used until now. An account that has not changed
    /// stays the same object. Returns what is wrong with the files that can't be read.
    /// </summary>
    public IReadOnlyList<string> LoadAccounts()
    {
        if (HasOpenOrder)
            throw new InvalidOperationException("The accounts can't be loaded while there is an open order.");

        var (states, problems) = store.LoadAll();
        var previous = Accounts;
        _accounts.Clear();
        _stored.Clear();

        foreach (var state in states)
        {
            _accounts[state.Model] = previous.FirstOrDefault(x => x.IsSameAs(state)) ?? new ModelAccount(state);
            _stored.Add(state.Model);
        }

        if (!previous.SequenceEqual(Accounts))
            AccountsChanged?.Invoke(this, EventArgs.Empty);

        return problems;
    }

    /// <summary>
    /// Gives the model of the given account a new one. The old one is put aside.
    /// </summary>
    /// <returns>Why that is not possible, or "null" if it was done.</returns>
    public string StartOver(ModelAccount account)
    {
        ArgumentNullException.ThrowIfNull(account);

        if (_accounts.GetValueOrDefault(account.Model) != account)
            return "The account is not in use any more.";

        if (HasOpenOrder || Mode != TradingMode.Off && _answer.Model == account.Model)
            return "The model is answering at the moment. Try it again when the answer is complete.";

        try
        {
            store.Archive(account.Snapshot());
        }
        catch (Exception e)
        {
            return $"The old account could not be put aside, so nothing was changed: {e.Message}";
        }

        var fresh = ModelAccount.Open(account.Model, Rules.Capital, time.GetUtcNow().UtcDateTime,
            account.Restarts + 1);

        try
        {
            store.Save(fresh.Snapshot());
        }
        catch (Exception e)
        {
            return $"The new account could not be saved, so the old one stays: {e.Message}";
        }

        _accounts[account.Model] = fresh;
        _stored.Add(account.Model);
        AccountsChanged?.Invoke(this, EventArgs.Empty);
        return null;
    }

    /// <summary>
    /// Saves the given account if the last attempt to do so has failed.
    /// </summary>
    public void Flush(ModelAccount account)
    {
        ArgumentNullException.ThrowIfNull(account);

        if (account.SaveError != null && _accounts.GetValueOrDefault(account.Model) == account)
            Save(account);
    }

    /// <summary>
    /// Saves all the accounts whose last attempt to do so has failed. Returns what is still wrong, or "null".
    /// </summary>
    public string FlushAll()
    {
        foreach (var account in Accounts)
            Flush(account);

        return Accounts.FirstOrDefault(x => x.SaveError != null) is { } failed
            ? $"The simulated account of {failed.Model} could not be saved: {failed.SaveError}" : null;
    }

    /// <summary>
    /// Must be called before a model is asked: says whose account is used, and lets the count of the orders
    /// start anew.
    /// </summary>
    /// <param name="model">The model.</param>
    /// <param name="question">The question of the user, which is noted in the journal.</param>
    /// <param name="mode">Whether the model can trade while it answers.</param>
    public void BeginAnswer(string model, string question, TradingMode mode)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(model);

        // An account that was only looked at is opened anew, with the capital that is chosen now.
        if (!HasOpenOrder)
            foreach (var unused in _accounts.Keys.Where(x => !_stored.Contains(x)).ToArray())
                _accounts.Remove(unused);

        _answer = new Answer(model, question, mode);
    }

    /// <summary>
    /// Must be called when the answer is over: nothing can be ordered until the next one.
    /// </summary>
    public void EndAnswer() => _answer = new Answer(_answer.Model, null, TradingMode.Off);

    /// <summary>
    /// Returns the account of the given model. It is opened if there is none, and stored with its first order.
    /// </summary>
    /// <param name="model">The model.</param>
    /// <param name="problem">Why there is none, or "null".</param>
    public ModelAccount GetAccount(string model, out string problem)
    {
        problem = null;

        if (_accounts.TryGetValue(model, out var account))
            return account;

        bool isStored;

        try
        {
            var state = store.Load(model);
            isStored = state != null;
            account = isStored ? new ModelAccount(state)
                : ModelAccount.Open(model, Rules.Capital, time.GetUtcNow().UtcDateTime);
        }
        catch (Exception e)
        {
            problem = $"The simulated account can't be read: {e.Message}";
            return null;
        }

        _accounts[model] = account;

        if (isStored && _stored.Add(model))
            AccountsChanged?.Invoke(this, EventArgs.Empty);

        return account;
    }

    /// <inheritdoc/>
    public async Task<(ModelAccountView Account, string Problem)> GetAccountAsync(CancellationToken ct)
    {
        if (GetCurrentAccount(out var problem) is not { } account)
            return (null, problem);

        var prices = await GetPricesAsync(account, null, ct);
        return (CreateView(account, prices), null);
    }

    /// <inheritdoc/>
    public async Task<OrderOutcome> PlaceOrderAsync(string symbol, TradeSide side, int percent, string reason,
        CancellationToken ct)
    {
        _openOrders++;

        try
        {
            return await DealWithAsync(symbol, side, percent, reason, ct);
        }
        finally
        {
            _openOrders--;
        }
    }

    /// <summary>
    /// Does what <see cref="PlaceOrderAsync"/> says.
    /// </summary>
    private async Task<OrderOutcome> DealWithAsync(string symbol, TradeSide side, int percent, string reason,
        CancellationToken ct)
    {
        if (GetCurrentAccount(out var problem) is not { } account)
            return new OrderOutcome(null, problem, null);

        // An order belongs to the answer it was placed in, also if the next one begins while the user is asked.
        var answer = _answer;
        var (isPlaced, isConfirmed, isDecided) = (false, false, false);
        var wanted = $"{(side == TradeSide.Buy ? "Buy" : "Sell")} {symbol}, {percent} %";

        if (!TradeSimulator.TryGetAsset(symbol, out var asset))
            return Refuse($"\"{symbol}\" is not a trading pair with {TradeSimulator.QuoteAsset}, such as BTCUSDT.");

        if (answer.Ordered.Contains(asset))
            return Refuse($"There has been an order for {asset} in this answer already, and only one per coin is " +
                          "allowed. It is not repeated.");

        if (answer.Ordered.Count >= Rules.MaxOrdersPerAnswer)
            return Refuse($"There have been {Rules.MaxOrdersPerAnswer} orders in this answer already, which is the " +
                          "largest number allowed.");

        // From here on the order counts, so that another one can't pass it by, also if the user declines it: a model
        // is not meant to ask again. One that is refused can be corrected.
        answer.Ordered.Add(asset);
        isPlaced = true;

        try
        {
            if (side == TradeSide.Buy && !await IsOfferedAsync(symbol, ct))
                return Refuse($"{symbol} can't be bought now: {exchange} does not trade it at the moment, or does " +
                              "not answer.");

            var prices = await GetPricesAsync(account, asset, ct);

            if (!prices.TryGetValue(asset, out var price))
                return Refuse($"There is no price of {symbol} at the moment, or {exchange} does not trade it.");

            if (account.CreateOrder(exchange, symbol, side, percent, account.Simulator.Valuate(prices), price, Rules,
                    out problem) is not { } order)
                return Refuse(problem);

            var executionPrice = price;

            if (answer.Mode != TradingMode.ByItself)
            {
                var proposal = new OrderProposal(account.Model, percent, account.Simulator.Quote(order, price),
                    reason);

                if (await AskUserAsync(proposal, ct) is { } refusal)
                {
                    Note(ModelAccountEventKind.Declined, $"{wanted}: {refusal.Note}");
                    return new OrderOutcome(null, refusal.Text, null);
                }

                isConfirmed = true;

                // The user can have taken minutes, in which the other coins have moved as well.
                prices = await GetPricesAsync(account, asset, ct);

                if (!prices.TryGetValue(asset, out executionPrice))
                    return Refuse($"There is no price of {symbol} at the moment.");
            }

            // Nothing is waited for between this check and the execution, so that nothing can come between them.
            ct.ThrowIfCancellationRequested();
            isDecided = true;

            if (ModelAccount.CheckAgain(order, account.Simulator.Valuate(prices), Rules) is { } change)
                return Refuse(change);

            var result = account.Simulator.Execute(order, executionPrice, price, TradeSimulator.DefaultPriceTolerance,
                time.GetUtcNow().UtcDateTime);

            if (!result.Success)
                return Refuse(result.Message);

            var trade = result.Trade;
            Note(side == TradeSide.Buy ? ModelAccountEventKind.Bought : ModelAccountEventKind.Sold,
                $"{(side == TradeSide.Buy ? "Bought" : "Sold")} {TradeSimulator.Format(trade.CoinAmount)} {asset} " +
                $"for {trade.QuoteAmount.ToString("N2", CultureInfo.InvariantCulture)} {TradeSimulator.QuoteAsset} " +
                $"at {TradeSimulator.Format(trade.Price)} ({percent} % of the " +
                $"{(side == TradeSide.Buy ? "free " + TradeSimulator.QuoteAsset : "held coins")}).", trade.Id);

            return new OrderOutcome(trade, null, CreateView(account, prices));
        }
        catch (Exception) when (ct.IsCancellationRequested && !isDecided)
        {
            Note(ModelAccountEventKind.Declined, $"{wanted}: the answer was stopped.");
            throw;
        }

        OrderOutcome Refuse(string text)
        {
            if (isPlaced)
                answer.Ordered.Remove(asset);

            Note(ModelAccountEventKind.Refused, $"{wanted}: {text}");
            return new OrderOutcome(null, text, null);
        }

        void Note(ModelAccountEventKind kind, string text, long? tradeId = null)
        {
            var record = account.AddToJournal(new ModelAccountEvent
            {
                TimeUtc = time.GetUtcNow().UtcDateTime, Kind = kind, Text = text, Reason = reason,
                Question = answer.Question, TradeId = tradeId, IsConfirmed = tradeId != null && isConfirmed,
            });
            Save(account);
            OrderRecorded?.Invoke(this, record);
        }
    }

    /// <summary>
    /// Returns the account of the model that is answering, or "null" and what keeps it from being used.
    /// </summary>
    private ModelAccount GetCurrentAccount(out string problem)
    {
        if (Mode != TradingMode.Off)
            return GetAccount(_answer.Model, out problem);

        problem = "Trading in the simulated account is switched off.";
        return null;
    }

    /// <summary>
    /// Asks the user to confirm the given order. Returns "null" if that is done; otherwise what the model is told
    /// and what is noted in the journal. Throws if the answer is stopped meanwhile.
    /// </summary>
    private async Task<(string Text, string Note)?> AskUserAsync(OrderProposal proposal, CancellationToken ct)
    {
        using var timeout = new CancellationTokenSource(ConfirmationTimeout, time);
        using var either = CancellationTokenSource.CreateLinkedTokenSource(ct, timeout.Token);

        try
        {
            return await confirm(proposal, either.Token).WaitAsync(either.Token) ? null
                : ("The user has declined it. Do not place it again.",
                    "declined by the user.");
        }
        catch (OperationCanceledException) when (either.IsCancellationRequested)
        {
            ct.ThrowIfCancellationRequested();

            return ("The user has not confirmed it in time. Do not place it again.",
                "not confirmed in time.");
        }
        catch (Exception e)
        {
            return ("The user could not be asked to confirm it. Do not place it again.",
                $"the user could not be asked: {e.Message}");
        }
    }

    /// <summary>
    /// Saves the given account. A trade stands also if that fails: it is saved with the next record.
    /// </summary>
    private void Save(ModelAccount account)
    {
        try
        {
            store.Save(account.Snapshot());
            account.SaveError = null;
        }
        catch (Exception e)
        {
            account.SaveError = e.Message;
        }

        account.OnChanged();

        if (_stored.Add(account.Model))
            AccountsChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Returns the given account as it is now.
    /// </summary>
    private static ModelAccountView CreateView(ModelAccount account, IReadOnlyDictionary<string, decimal> prices)
    {
        var valuation = account.Simulator.Valuate(prices);
        var trades = account.Simulator.Trades;

        return new ModelAccountView(valuation,
            valuation.Holdings.Select(x => new ModelHolding(x.Asset, x.Amount, x.Price, x.Value,
                account.GetAveragePrice(x.Asset))).ToArray(),
            trades.TakeLast(MaxListedTrades).Reverse().ToArray(), trades.Count, account.Capital, account.CreatedUtc);
    }

    /// <summary>
    /// Returns the current prices of the coins of the given account and of another one (can be "null"), by coin.
    /// Those without a price are missing.
    /// </summary>
    private async Task<Dictionary<string, decimal>> GetPricesAsync(ModelAccount account, string asset,
        CancellationToken ct)
    {
        var assets = account.Simulator.Balances.Keys.Append(asset)
            .Where(x => x != null && x != TradeSimulator.QuoteAsset).Distinct().ToArray();
        var prices = await Task.WhenAll(assets.Select(x => GetPriceAsync(x + TradeSimulator.QuoteAsset, ct)));

        return assets.Zip(prices).Where(x => x.Second != null).ToDictionary(x => x.First, x => x.Second.Value);
    }

    /// <summary>
    /// Returns whether somebody sells the coin of the given trading pair. An exchange still tells the last price of
    /// the pairs it has stopped trading, which would not be a price to buy at.
    /// </summary>
    private async Task<bool> IsOfferedAsync(string symbol, CancellationToken ct)
    {
        try
        {
            var stats = await Task.Run(() => client.GetMarketStatsAsync(symbol), ct).WaitAsync(PriceTimeout, ct);
            return stats?.BestAskPrice > 0;
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            return false;
        }
    }

    /// <summary>
    /// Returns the current price of the given trading pair, or "null" if there is none.
    /// </summary>
    private async Task<decimal?> GetPriceAsync(string symbol, CancellationToken ct)
    {
        try
        {
            var data = await Task.Run(() => client.GetPriceAsync(symbol, PriceStalenessMs), ct)
                .WaitAsync(PriceTimeout, ct);
            return data != null && TradeSimulator.TryToDecimalPrice(data.Price, out var price) ? price : null;
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            // A failed request means just that there is no price at the moment.
            return null;
        }
    }
}
