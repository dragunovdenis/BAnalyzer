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

using BAnalyzerCore.DataStructures;
using BAnalyzerCore.Ollama;
using BAnalyzerCore.TradeSim;
using FluentAssertions;

namespace BAnalyzerCoreTest;

/// <summary>
/// Tests of <see cref="TradingDesk"/> and of the tools that use it: <see cref="AccountTool"/> and
/// <see cref="OrderTool"/>.
/// </summary>
[TestClass]
public class TradingDeskTest
{
    private static readonly DateTime Now = new(2027, 1, 2, 12, 0, 0, DateTimeKind.Utc);

    /// <summary>
    /// Keeps the accounts in the memory.
    /// </summary>
    private sealed class StubStore : IModelAccountStore
    {
        public Dictionary<string, ModelAccountState> States { get; } = new();

        /// <summary>
        /// "True" if nothing can be read or written.
        /// </summary>
        public bool IsBroken { get; set; }

        public ModelAccountState Load(string model) =>
            IsBroken ? throw new IOException("The disk is gone.") : States.GetValueOrDefault(model);

        public void Save(ModelAccountState state)
        {
            if (IsBroken)
                throw new IOException("The disk is gone.");

            States[state.Model] = state;
            Saved?.Invoke();
        }

        public ModelAccountsLoadResult LoadAll() => new(States.Values.ToArray(), Problems);

        public void Archive(ModelAccountState state)
        {
            if (IsArchiveBroken)
                throw new IOException("The folder is gone.");

            Archived.Add(state);
        }

        /// <summary>
        /// What is wrong with the files that can't be read.
        /// </summary>
        public List<string> Problems { get; } = new();

        /// <summary>
        /// The accounts that were put aside.
        /// </summary>
        public List<ModelAccountState> Archived { get; } = new();

        /// <summary>
        /// "True" if no account can be put aside.
        /// </summary>
        public bool IsArchiveBroken { get; set; }

        /// <summary>
        /// Runs after an account was saved.
        /// </summary>
        public Action Saved { get; set; }
    }

    private readonly StubStore _store = new();
    private readonly ManualTimeProvider _time = new(Now);

    /// <summary>
    /// The prices of the test exchange; a coin that is missing has none.
    /// </summary>
    private readonly Dictionary<string, double> _prices = new() { ["BTCUSDT"] = 100, ["ETHUSDT"] = 10 };

    /// <summary>
    /// The coins that have a price, but are not traded any more.
    /// </summary>
    private readonly HashSet<string> _halted = new();

    /// <summary>
    /// The orders the user was asked about, and what the user answers.
    /// </summary>
    private readonly List<OrderProposal> _proposals = new();

    /// <summary>
    /// Runs before the test exchange tells a price.
    /// </summary>
    private Func<Task> _beforePrice = () => Task.CompletedTask;

    /// <summary>
    /// The trading pair the test exchange fails to tell the statistics of.
    /// </summary>
    private string _withoutStats;

    private Func<CancellationToken, Task<bool>> _answer = _ => Task.FromResult(true);

    /// <summary>
    /// Returns a desk at which the given model answers a question.
    /// </summary>
    private TradingDesk CreateDesk(TradingMode mode = TradingMode.ByItself, string model = "model-a",
        TimeSpan? confirmationTimeout = null, TimeSpan? priceTimeout = null)
    {
        var client = new StubToolClient([])
        {
            PriceHandler = async x =>
            {
                await _beforePrice();
                return _prices.TryGetValue(x, out var price)
                ? new PriceData(price, x, Now)
                    : throw new IOException("Unknown symbol.");
            },
            MarketStatsHandler = x => x == _withoutStats ? throw new IOException("No answer.")
                : new MarketStats(x, 0, 0, 0, 0, 0, 0, 0, 0, 0, BestAskPrice: _halted.Contains(x) ? 0 : 1,
                    BestAskQuantity: 1, null, null, Now),
        };
        var result = new TradingDesk(_store, client, "Binance", (proposal, ct) =>
        {
            _proposals.Add(proposal);
            return _answer(ct);
        }, _time)
        {
            ConfirmationTimeout = confirmationTimeout ?? TimeSpan.FromMinutes(5),
            PriceTimeout = priceTimeout ?? TimeSpan.FromSeconds(30),
        };
        result.BeginAnswer(model, "Trade!", mode);
        return result;
    }

    /// <summary>
    /// Places an order.
    /// </summary>
    private static Task<ToolCallResult> Place(TradingDesk desk, string arguments, ToolBudget budget = default,
        CancellationToken ct = default) =>
        new ToolRegistry(new AccountTool(desk), new OrderTool(desk))
            .ExecuteAsync(StubToolClient.Call(arguments, OrderTool.ToolName), budget, ct);

    /// <summary>
    /// Places an order for the given percentage.
    /// </summary>
    private static Task<ToolCallResult> Place(TradingDesk desk, string side, string symbol, int percent,
        CancellationToken ct = default) =>
        Place(desk, $$"""{"symbol":"{{symbol}}","side":"{{side}}","percent":{{percent}},"reason":"It rises."}""",
            ct: ct);

    /// <summary>
    /// Returns what the model is shown of its account.
    /// </summary>
    private static async Task<string> ShowAsync(TradingDesk desk, ToolBudget budget = default) =>
        (await GetAccountAsync(desk, budget)).Content;

    /// <summary>
    /// Returns the result of the request of the model for its account.
    /// </summary>
    private static Task<ToolCallResult> GetAccountAsync(TradingDesk desk, ToolBudget budget = default) =>
        new AccountTool(desk).ExecuteAsync(StubToolClient.Call("{}", AccountTool.ToolName), budget,
            CancellationToken.None);

    [TestMethod]
    public async Task NothingIsOfferedWhileTradingIsSwitchedOff()
    {
        var desk = CreateDesk(TradingMode.Off);
        new ToolRegistry(new AccountTool(desk), new OrderTool(desk)).GetToolDefinitions().Should().BeEmpty();

        (await Place(desk, "buy", "BTCUSDT", 10)).Success.Should().BeFalse();
        (await desk.PlaceOrderAsync("BTCUSDT", TradeSide.Buy, 10, "?", CancellationToken.None)).Problem.Should()
            .Contain("switched off");
        (await desk.GetAccountAsync(CancellationToken.None)).Problem.Should().Contain("switched off");
        _store.States.Should().BeEmpty();

        desk.BeginAnswer("model-a", "?", TradingMode.ByItself);
        new ToolRegistry(new AccountTool(desk), new OrderTool(desk)).GetToolDefinitions().Select(x => x.Name).Should()
            .Equal(AccountTool.ToolName, OrderTool.ToolName);
    }

    [TestMethod]
    public void ToolSaysWhatTheRulesAndTheModeAre()
    {
        var desk = CreateDesk(TradingMode.AskUser);
        desk.Rules = new TradingRules { MaxPurchaseShare = 0.125m, MaxCoinShare = 0.4m, MinOrder = 15 };

        var definition = new OrderTool(desk).GetDefinition();

        definition.Description.Should().Contain("at most 12.5 %").And.Contain("one coin at most 40 %")
            .And.Contain("at least 15 USDT").And.Contain("5 orders in one answer")
            .And.Contain("confirms or declines it");
        definition.Parameters.Select(x => x.Name).Should().Equal("symbol", "side", "percent", "reason");

        desk.BeginAnswer("model-a", "?", TradingMode.ByItself);
        new OrderTool(desk).GetDefinition().Description.Should().Contain("executed at once")
            .And.NotContain("confirms or declines it");
    }

    [TestMethod]
    public async Task OrderIsExecutedNotedAndStored()
    {
        var desk = CreateDesk();

        var result = await Place(desk, "buy", "btcusdt ", 20);

        result.Success.Should().BeTrue();
        result.Content.Should().Be("Executed. Bought 20 BTC for 2000.00 USDT at 100; fee: 0.02 BTC. The account now " +
                                   "has 8000.00 free USDT and 19.98 BTC; its total value is 9998.00 USDT.");
        result.Summary.Should().Be("Simulated order executed: Bought 20 BTC for 2000.00 USDT at 100");
        _proposals.Should().BeEmpty();

        var stored = _store.States["model-a"];
        stored.Account.Trades.Should().ContainSingle().Which.Exchange.Should().Be("Binance");
        stored.Journal.Should().HaveCount(2);
        stored.Journal[1].Should().Be(new ModelAccountEvent
        {
            TimeUtc = Now, Kind = ModelAccountEventKind.Bought, Reason = "It rises.", Question = "Trade!", TradeId = 1,
            Text = "Bought 20 BTC for 2,000.00 USDT at 100 (20 % of the free USDT).",
        });

        // The next answer sells half of it, from what was stored.
        desk = CreateDesk();
        _prices["BTCUSDT"] = 200;
        (await Place(desk, "sell", "BTCUSDT", 50)).Content.Should().StartWith("Executed. Sold 9.99 BTC for 1998.00 " +
            "USDT at 200; fee: 1.998 USDT. The account now has 9996.00 free USDT and 9.99 BTC;");
        _store.States["model-a"].Journal[^1].Text.Should().EndWith("(50 % of the held coins).");

        // Everything can be sold, also if it is worth little.
        desk.BeginAnswer("model-a", "?", TradingMode.ByItself);
        _prices["BTCUSDT"] = 0.5;
        (await Place(desk, "sell", "BTCUSDT", 100)).Content.Should().Contain("free USDT and 0 BTC;");
    }

    [TestMethod]
    public async Task EveryModelHasAnAccountOfItsOwn()
    {
        var desk = CreateDesk();
        await Place(desk, "buy", "BTCUSDT", 20);
        desk.BeginAnswer("model-b", "?", TradingMode.ByItself);
        await Place(desk, "buy", "ETHUSDT", 10);

        _store.States.Should().HaveCount(2);
        _store.States["model-a"].Account.Balances.Should().ContainKey("BTC").And.NotContainKey("ETH");
        _store.States["model-b"].Account.Balances.Should().ContainKey("ETH").And.NotContainKey("BTC");
        (await ShowAsync(desk)).Should().Contain("Free USDT: 9000.00").And.NotContain("BTC");
    }

    [TestMethod]
    public async Task OrderAgainstTheRulesIsRefusedWithWhatIsAllowed()
    {
        var desk = CreateDesk();

        var result = await Place(desk, "buy", "BTCUSDT", 60);

        result.Success.Should().BeFalse();
        result.Content.Should().Be("The order was not executed. At most 25 % of the free USDT can be spent on BTC " +
                                   "now, because a purchase may be at most 25 % of the value of the account.");
        var stored = _store.States["model-a"];
        stored.Account.Trades.Should().BeEmpty();
        stored.Journal[^1].Kind.Should().Be(ModelAccountEventKind.Refused);
        stored.Journal[^1].Text.Should().StartWith("Buy BTCUSDT, 60 %: At most 25 %");

        // It can be corrected in the same answer.
        (await Place(desk, "buy", "BTCUSDT", 25)).Success.Should().BeTrue();
    }

    [TestMethod]
    public async Task CoinIsOrderedOncePerAnswerAndTheNumberOfOrdersIsLimited()
    {
        for (var i = 0; i < 6; i++)
            _prices[$"C{i}USDT"] = 1;

        var desk = CreateDesk();
        await Place(desk, "buy", "BTCUSDT", 5);

        (await Place(desk, "buy", "BTCUSDT", 5)).Content.Should().Contain("only one per coin is allowed");
        (await Place(desk, "sell", "BTCUSDT", 100)).Content.Should().Contain("only one per coin is allowed");

        for (var i = 0; i < 4; i++)
            (await Place(desk, "buy", $"C{i}USDT", 5)).Success.Should().BeTrue();

        (await Place(desk, "buy", "C4USDT", 5)).Content.Should().Contain("5 orders in this answer already");
        desk.GetAccount("model-a", out _).Simulator.Trades.Should().HaveCount(5);

        desk.BeginAnswer("model-a", "?", TradingMode.ByItself);
        (await Place(desk, "buy", "BTCUSDT", 5)).Success.Should().BeTrue();
    }

    [TestMethod]
    public async Task CoinThatIsNotTradedAnyMoreCanOnlyBeSold()
    {
        var desk = CreateDesk();
        await Place(desk, "buy", "BTCUSDT", 20);
        desk.BeginAnswer("model-a", "?", TradingMode.ByItself);
        _halted.UnionWith(["BTCUSDT", "ETHUSDT"]);

        (await Place(desk, "buy", "ETHUSDT", 20)).Content.Should()
            .Be("The order was not executed. ETHUSDT can't be bought now: Binance does not " +
                "trade it at the moment, or does not answer.");
        (await Place(desk, "sell", "BTCUSDT", 50)).Success.Should().BeTrue();

        // It is not guessed either.
        _halted.Clear();
        _withoutStats = "ETHUSDT";
        (await Place(desk, "buy", "ETHUSDT", 20)).Content.Should().Contain("ETHUSDT can't be bought now");
    }

    [TestMethod]
    public async Task OrdersPlacedAtTheSameTimeKeepToTheRules()
    {
        var desk = CreateDesk();
        _beforePrice = () => Task.Delay(20);
        var context = new SingleThreadContext();

        var results = await context.Run(() => Task.WhenAll(Enumerable.Range(0, 4).Select(_ =>
            desk.PlaceOrderAsync("BTCUSDT", TradeSide.Buy, 25, "?", CancellationToken.None))));

        results.Count(x => x.Trade != null).Should().Be(1);
        desk.GetAccount("model-a", out _).Simulator.GetBalance("USDT").Should().Be(7500);
    }

    [TestMethod]
    public async Task EverythingHappensOnTheThreadOfTheCaller()
    {
        var desk = CreateDesk(TradingMode.AskUser);
        _beforePrice = () => Task.Delay(20);
        var context = new SingleThreadContext();
        var threads = new List<int>();
        _answer = async _ =>
        {
            threads.Add(Environment.CurrentManagedThreadId);
            await Task.Delay(20).ConfigureAwait(false);
            return true;
        };
        _store.Saved = () => threads.Add(Environment.CurrentManagedThreadId);

        var thread = await context.Run(async () =>
        {
            var result = Environment.CurrentManagedThreadId;
            (await desk.PlaceOrderAsync("BTCUSDT", TradeSide.Buy, 25, "?", CancellationToken.None)).Trade.Should()
                .NotBeNull();
            await desk.GetAccountAsync(CancellationToken.None);
            threads.Add(Environment.CurrentManagedThreadId);
            return result;
        });

        threads.Should().HaveCount(3).And.OnlyContain(x => x == thread);
    }

    [TestMethod]
    public async Task ConfirmedOrderIsCheckedAgainstTheAccountAsItIsThen()
    {
        // 30 % of the account are in ETH, and the order is almost a quarter of it.
        var desk = CreateDesk();
        desk.Rules = new TradingRules { MaxPurchaseShare = 0.3m };
        await Place(desk, "buy", "ETHUSDT", 30);
        desk.Rules = new TradingRules();
        desk.BeginAnswer("model-a", "?", TradingMode.AskUser);
        _answer = _ =>
        {
            _prices["ETHUSDT"] = 7;
            return Task.FromResult(true);
        };

        (await Place(desk, "buy", "BTCUSDT", 35)).Content.Should().Be("The order was not executed. The account has " +
            "changed in the meantime. At most 32 % of the free USDT can be spent on BTC now, because a purchase " +
            "may be at most 25 % of the value of the account.");

        // A small movement is no obstacle, and the total is that of the new prices.
        _prices["ETHUSDT"] = 10;
        _answer = _ =>
        {
            _prices["ETHUSDT"] = 9.95;
            return Task.FromResult(true);
        };
        (await Place(desk, "buy", "BTCUSDT", 35)).Content.Should().EndWith("its total value is 9979.57 USDT.");
    }

    [TestMethod]
    public async Task UserWhoCanNotBeAskedHasNotConfirmed()
    {
        var desk = CreateDesk(TradingMode.AskUser);

        foreach (var error in new Exception[]
                 {
                     new InvalidOperationException("Closed."), new OperationCanceledException(),
                 })
        {
            desk.BeginAnswer("model-a", "?", TradingMode.AskUser);
            _answer = _ => throw error;
            (await Place(desk, "buy", "BTCUSDT", 20)).Content.Should().Contain("could not be asked");
            _store.States["model-a"].Journal[^1].Kind.Should().Be(ModelAccountEventKind.Declined);
        }

        _store.States["model-a"].Account.Trades.Should().BeEmpty();
    }

    [TestMethod]
    public async Task ExchangeThatDoesNotAnswerIsNotWaitedForForever()
    {
        var desk = CreateDesk(priceTimeout: TimeSpan.FromMilliseconds(50));
        _beforePrice = () => new TaskCompletionSource().Task;

        (await Place(desk, "buy", "BTCUSDT", 20)).Content.Should().Contain("no price of BTCUSDT");
    }

    [TestMethod]
    public async Task OrderBelongsToTheAnswerItWasPlacedIn()
    {
        // The next answer begins while the user is asked.
        var desk = CreateDesk(TradingMode.AskUser);
        _answer = _ =>
        {
            desk.BeginAnswer("model-b", "Next!", TradingMode.ByItself);
            return Task.FromResult(true);
        };

        (await Place(desk, "buy", "BTCUSDT", 20)).Success.Should().BeTrue();

        var record = _store.States.Should().ContainSingle().Which.Value.Journal[^1];
        (record.Question, record.IsConfirmed).Should().Be(("Trade!", true));
        (await Place(desk, "buy", "BTCUSDT", 20)).Success.Should().BeTrue("it is the first one of this answer");
    }

    [TestMethod]
    public async Task UserConfirmsTheOrderAtThePriceThatWasShown()
    {
        var desk = CreateDesk(TradingMode.AskUser);
        _answer = _ =>
        {
            _prices["BTCUSDT"] = 100.4;
            return Task.FromResult(true);
        };

        var result = await Place(desk, "buy", "BTCUSDT", 25);

        var proposal = _proposals.Should().ContainSingle().Subject;
        (proposal.Model, proposal.Percent, proposal.Reason).Should().Be(("model-a", 25, "It rises."));
        (proposal.Quote.Price, proposal.Quote.QuoteAmount).Should().Be((100, 2500));
        result.Content.Should().Contain("for 2500.00 USDT at 100.4;");
        _store.States["model-a"].Journal[^1].IsConfirmed.Should().BeTrue();
    }

    [TestMethod]
    public async Task OrderIsNotExecutedIfThePriceHasMovedWhileTheUserWasThinking()
    {
        var desk = CreateDesk(TradingMode.AskUser);
        _answer = _ =>
        {
            _prices["BTCUSDT"] = 101;
            return Task.FromResult(true);
        };

        (await Place(desk, "buy", "BTCUSDT", 25)).Content.Should()
            .StartWith("The order was not executed. The price moved from 100 to 101");
        var record = _store.States["model-a"].Journal[^1];
        (record.Kind, record.IsConfirmed).Should().Be((ModelAccountEventKind.Refused, false));

        // That is no decision of the user, so the order can be placed again.
        (await Place(desk, "buy", "BTCUSDT", 25)).Success.Should().BeTrue();

        // Without a price nothing is bought either.
        _answer = _ =>
        {
            _prices.Remove("ETHUSDT");
            return Task.FromResult(true);
        };
        (await Place(desk, "buy", "ETHUSDT", 5)).Content.Should().Contain("no price of ETHUSDT");
        _store.States["model-a"].Account.Trades.Should().ContainSingle();
    }

    [TestMethod]
    public async Task DeclinedOrderIsNotExecutedAndNotAskedForAgain()
    {
        var desk = CreateDesk(TradingMode.AskUser);
        _answer = _ => Task.FromResult(false);

        (await Place(desk, "buy", "BTCUSDT", 25)).Content.Should().Be("The order was not executed. The user has " +
            "declined it. Do not place it again.");
        (await Place(desk, "buy", "BTCUSDT", 10)).Success.Should().BeFalse();

        _proposals.Should().ContainSingle();
        var journal = _store.States["model-a"].Journal;
        journal.Select(x => x.Kind).Should().Equal(ModelAccountEventKind.Opened, ModelAccountEventKind.Declined,
            ModelAccountEventKind.Refused);
        journal[1].Text.Should().Be("Buy BTCUSDT, 25 %: declined by the user.");
        _store.States["model-a"].Account.Trades.Should().BeEmpty();
    }

    [TestMethod]
    public async Task OrderTheUserDoesNotAnswerIsGivenUp()
    {
        // The window of the user is told, whether it looks at the token or not.
        var desk = CreateDesk(TradingMode.AskUser, confirmationTimeout: TimeSpan.FromMilliseconds(50));
        var token = CancellationToken.None;
        _answer = ct =>
        {
            token = ct;
            return new TaskCompletionSource<bool>().Task;
        };

        (await Place(desk, "buy", "BTCUSDT", 25)).Content.Should().Contain("has not confirmed it in time");

        token.IsCancellationRequested.Should().BeTrue();
        _store.States["model-a"].Journal[^1].Text.Should().EndWith("not confirmed in time.");
    }

    [TestMethod]
    public async Task StoppedAnswerExecutesNothing()
    {
        // While the user is asked.
        var desk = CreateDesk(TradingMode.AskUser);
        using var cancellation = new CancellationTokenSource();
        _answer = async ct =>
        {
            await cancellation.CancelAsync();
            ct.IsCancellationRequested.Should().BeTrue();
            return true;
        };
        await this.Invoking(_ => Place(desk, "buy", "BTCUSDT", 25, cancellation.Token)).Should()
            .ThrowAsync<OperationCanceledException>();
        desk.GetAccount("model-a", out _).Simulator.Trades.Should().BeEmpty();

        // After the user has confirmed, while the price is asked for.
        desk.BeginAnswer("model-a", "?", TradingMode.AskUser);
        using var late = new CancellationTokenSource();
        _answer = _ =>
        {
            _beforePrice = late.CancelAsync;
            return Task.FromResult(true);
        };
        await this.Invoking(_ => Place(desk, "buy", "BTCUSDT", 25, late.Token)).Should()
            .ThrowAsync<OperationCanceledException>();
        desk.GetAccount("model-a", out _).Simulator.Trades.Should().BeEmpty();
        _beforePrice = () => Task.CompletedTask;

        // Both are noted.
        desk.Accounts.Single().Journal.Skip(1).Select(x => (x.Kind, x.Text)).Should().Equal(Enumerable.Repeat(
            (ModelAccountEventKind.Declined, "Buy BTCUSDT, 25 %: the answer was stopped."), 2));

        // Before anything was done.
        desk.BeginAnswer("model-a", "?", TradingMode.ByItself);
        await this.Invoking(_ => Place(desk, "buy", "BTCUSDT", 25, cancellation.Token)).Should()
            .ThrowAsync<OperationCanceledException>();
        desk.GetAccount("model-a", out _).Simulator.Trades.Should().BeEmpty();
    }

    [TestMethod]
    public async Task ArgumentsThatAreNotClearAreNotGuessed()
    {
        var desk = CreateDesk();

        async Task Check(string arguments, string problem)
        {
            var result = await Place(desk, arguments);
            result.Success.Should().BeFalse();
            result.Content.Should().Contain(problem);
        }

        await Check("""{"side":"buy","percent":10,"reason":"?"}""", "symbol argument is missing");
        await Check("""{"symbol":"BTCUSDT","percent":10,"reason":"?"}""", "side argument must be");
        await Check("""{"symbol":"BTCUSDT","side":"short","percent":10,"reason":"?"}""", "side argument must be");
        await Check("""{"symbol":"BTCUSDT","side":"buy","reason":"?"}""", "percent argument must be");

        foreach (var percent in new[] { "0.25", "0", "101", "-5", "12.5", "\"a quarter\"", "null", "1e30" })
            await Check($$"""{"symbol":"BTCUSDT","side":"buy","percent":{{percent}},"reason":"?"}""",
                "percent argument must be");

        await Check("""{"symbol":"BTCUSDT","side":"buy","percent":10,"reason":" "}""", "reason argument is missing");
        await Check("""{"symbol":"BTC","side":"buy","percent":10,"reason":"?"}""", "is not a trading pair with USDT");
        await Check("""{"symbol":"NONEUSDT","side":"buy","percent":10,"reason":"?"}""", "no price of NONEUSDT");
        desk.GetAccount("model-a", out _).Simulator.Trades.Should().BeEmpty();

        // What is clear is accepted in other forms, too.
        foreach (var (symbol, percent) in new[] { ("BTCUSDT", "\"10\""), ("ETHUSDT", "\"10 %\"") })
            (await Place(desk, $$"""{"symbol":"{{symbol}}","side":"BUY","percent":{{percent}},"reason":"?"}""")).Success
                .Should().BeTrue();

        desk.BeginAnswer("model-a", "?", TradingMode.ByItself);
        (await Place(desk, """{"symbol":"BTCUSDT","side":"buy","percent":10.0,"reason":"?"}""")).Success.Should()
            .BeTrue();
    }

    [TestMethod]
    public async Task OrderIsOnlyExecutedIfItsResultHasRoom()
    {
        var desk = CreateDesk();
        const string arguments = """{"symbol":"BTCUSDT","side":"buy","percent":10,"reason":"?"}""";

        var result = await Place(desk, arguments, new ToolBudget(OrderTool.MaxAnswerTokens - 1));
        result.Content.Should().Contain("no room left");
        desk.GetAccount("model-a", out _).Simulator.Trades.Should().BeEmpty();

        result = await Place(desk, arguments, new ToolBudget(OrderTool.MaxAnswerTokens));
        result.Success.Should().BeTrue();
        OrderTool.MaxAnswerTokens.Should().BeLessThanOrEqualTo(ChatTurnRunner.MinToolTokens);

        // The longest result there can be.
        _prices["VERYLONGCOINUSDT"] = 0.000000012345678;
        desk.Rules = new TradingRules { Capital = 1_000_000_000 };
        desk.BeginAnswer("model-b", "?", TradingMode.ByItself);
        result = await Place(desk, """{"symbol":"VERYLONGCOINUSDT","side":"buy","percent":13,"reason":"?"}""");
        result.Success.Should().BeTrue();
        result.Content.Length.Should().BeLessThan(OrderTool.MaxAnswerTokens);
    }

    [TestMethod]
    public async Task ModelSeesWhatItHasAndWhatItCanDo()
    {
        var desk = CreateDesk();
        (await ShowAsync(desk)).Split(Environment.NewLine).Should().Equal(
            "Your simulated account (pretend money), opened on 2027-01-02 12:00 UTC with 10000.00 USDT.",
            "Free USDT: 10000.00", "Total value, USDT: 10000.00", "Return since it was opened: 0.00 %", "Coins: none",
            "A coin you do not hold yet can be bought for at most 25 % of the free USDT now.", "Trades: none yet");
        _store.States.Should().BeEmpty("looking at the account is no reason to store it");

        await Place(desk, "buy", "BTCUSDT", 20);
        _time.UtcNow = Now.AddDays(1);
        await Place(desk, "buy", "ETHUSDT", 10);
        _prices["BTCUSDT"] = 150;

        (await ShowAsync(desk)).Split(Environment.NewLine).Should().Equal(
            "Your simulated account (pretend money), opened on 2027-01-02 12:00 UTC with 10000.00 USDT.",
            "Free USDT: 7200.00", "Total value, USDT: 10996.20", "Return since it was opened: +9.96 %",
            "Coins (coin | amount | average purchase price | current price | value, USDT | share of the account | " +
            "most that can be added, % of the free USDT):",
            "BTC | 19.98 | 100.1001 | 150 | 2997.00 | 27.3 % | 34",
            "ETH | 79.92 | 10.01001 | 10 | 799.20 | 7.3 % | 38",
            "A coin you do not hold yet can be bought for at most 38 % of the free USDT now.",
            "Trades so far: 2. The latest 2, the newest first (time, UTC | side | coin | amount | price | USDT):",
            "2027-01-03 12:00 | buy | ETH | 80 | 10 | 800.00", "2027-01-02 12:00 | buy | BTC | 20 | 100 | 2000.00");
    }

    [TestMethod]
    public async Task CoinWithoutAPriceIsNotHidden()
    {
        var desk = CreateDesk();
        await Place(desk, "buy", "BTCUSDT", 20);
        _prices.Remove("BTCUSDT");

        var text = await ShowAsync(desk);

        text.Should().Contain("Total value, USDT: 8000.00 (without the coins that have no price at the moment)")
            .And.Contain("BTC | 19.98 | 100.1001 | unknown | unknown | unknown | unknown").And.NotContain("Return");
    }

    [TestMethod]
    public async Task TradesAreLeftOutIfThereIsNoRoomForThem()
    {
        var desk = CreateDesk();

        for (var i = 0; i < 12; i++)
        {
            desk.BeginAnswer("model-a", "?", TradingMode.ByItself);
            (await Place(desk, "buy", "BTCUSDT", 1)).Success.Should().BeTrue();
        }

        var full = await ShowAsync(desk);
        full.Should().Contain("Trades so far: 12. The latest 10,");
        var shorter = await ShowAsync(desk, new ToolBudget(full.Length - 1));
        shorter.Should().Contain("Trades so far: 12. The latest 9,");
        shorter.Length.Should().BeLessThan(full.Length);
        (await ShowAsync(desk, new ToolBudget(10))).Should().Contain("The latest 0,");
        (await GetAccountAsync(desk)).IsLimitedByContext.Should().BeFalse();
        (await GetAccountAsync(desk, new ToolBudget(full.Length - 1))).IsLimitedByContext.Should().BeTrue();
    }

    [TestMethod]
    public async Task AccountThatCanNotBeReadIsNotReplaced()
    {
        _store.IsBroken = true;
        var desk = CreateDesk();

        (await ShowAsync(desk)).Should().Be("The simulated account can't be read: The disk is gone.");
        (await Place(desk, "buy", "BTCUSDT", 20)).Content.Should().Contain("can't be read");

        // It is tried again the next time.
        _store.IsBroken = false;
        (await Place(desk, "buy", "BTCUSDT", 20)).Success.Should().BeTrue();

        // A trade that could not be saved stands, and is saved with what comes next.
        _store.IsBroken = true;
        (await Place(desk, "buy", "ETHUSDT", 10)).Success.Should().BeTrue();
        desk.GetAccount("model-a", out _).SaveError.Should().Be("The disk is gone.");
        _store.IsBroken = false;
        await Place(desk, "buy", "ETHUSDT", 10);
        desk.GetAccount("model-a", out _).SaveError.Should().BeNull();
        _store.States["model-a"].Account.Trades.Should().HaveCount(2);
    }

    [TestMethod]
    public async Task AccountsAreListedOnceTheyAreStored()
    {
        var desk = CreateDesk(model: "model-b");
        var changes = 0;
        desk.AccountsChanged += (_, _) => changes++;

        // Looking at the account does not store it.
        await ShowAsync(desk);
        (desk.Accounts.Count, changes).Should().Be((0, 0));

        await Place(desk, "buy", "BTCUSDT", 20);
        desk.BeginAnswer("Model-a", "?", TradingMode.ByItself);
        await Place(desk, "buy", "BTCUSDT", 90);
        await Place(desk, "buy", "BTCUSDT", 10);

        desk.Accounts.Select(x => x.Model).Should().Equal("Model-a", "model-b");
        changes.Should().Be(2);
    }

    [TestMethod]
    public async Task AccountThatWasOnlyLookedAtGetsTheCapitalThatIsChosenLater()
    {
        var desk = CreateDesk();
        (await ShowAsync(desk)).Should().Contain("10000.00");

        desk.Rules = new TradingRules { Capital = 500 };
        desk.BeginAnswer("model-a", "?", TradingMode.ByItself);
        (await ShowAsync(desk)).Should().Contain("500.00").And.NotContain("10000.00");

        // Once it is stored, it keeps what it was opened with.
        await Place(desk, "buy", "BTCUSDT", 20);
        desk.Rules = new TradingRules { Capital = 9000 };
        desk.BeginAnswer("model-a", "?", TradingMode.ByItself);
        desk.GetAccount("model-a", out _).Capital.Should().Be(500);
    }

    [TestMethod]
    public async Task LoadingKeepsTheAccountsThatHaveNotChanged()
    {
        var other = CreateDesk();
        await Place(other, "buy", "BTCUSDT", 20);
        other.BeginAnswer("model-b", "?", TradingMode.ByItself);
        await Place(other, "buy", "ETHUSDT", 20);
        _store.Problems.Add("One file is broken.");

        var desk = CreateDesk(TradingMode.Off);
        var changes = 0;
        desk.AccountsChanged += (_, _) => changes++;

        desk.LoadAccounts().Should().Equal("One file is broken.");
        var (a, b) = (desk.Accounts[0], desk.Accounts[1]);
        desk.LoadAccounts();
        desk.Accounts.Should().Equal([a, b], "nothing has changed");
        changes.Should().Be(1);

        // The other program goes on trading in one of them.
        other.BeginAnswer("model-b", "?", TradingMode.ByItself);
        await Place(other, "sell", "ETHUSDT", 100);
        desk.LoadAccounts();
        desk.Accounts[0].Should().BeSameAs(a);
        desk.Accounts[1].Should().NotBeSameAs(b);
        desk.Accounts[1].Simulator.Trades.Should().HaveCount(2);
        changes.Should().Be(2);
    }

    [TestMethod]
    public async Task ModelThatIsStartedOverGetsANewAccountAndTheOldOneIsKept()
    {
        var desk = CreateDesk();
        await Place(desk, "buy", "BTCUSDT", 20);
        var old = desk.Accounts.Single();
        desk.EndAnswer();
        desk.Rules = new TradingRules { Capital = 2000 };
        var changes = 0;
        desk.AccountsChanged += (_, _) => changes++;

        desk.StartOver(old).Should().BeNull();

        var fresh = desk.Accounts.Single();
        (fresh.Capital, fresh.Restarts, fresh.Simulator.Trades.Count, changes).Should().Be((2000, 1, 0, 1));
        fresh.Journal.Single().Text.Should().Be("Opened with 2000 USDT. The model was started over once.");
        _store.Archived.Single().Account.Trades.Should().ContainSingle();
        _store.States["model-a"].Restarts.Should().Be(1);

        desk.StartOver(old).Should().Be("The account is not in use any more.");
        desk.StartOver(fresh).Should().BeNull();
        desk.Accounts.Single().Journal.Single().Text.Should().EndWith("The model was started over 2 times.");
    }

    [TestMethod]
    public async Task ModelIsNotStartedOverWhileItAnswersOrWhenTheOldAccountWouldBeLost()
    {
        var desk = CreateDesk();
        await Place(desk, "buy", "BTCUSDT", 20);
        var account = desk.Accounts.Single();

        desk.StartOver(account).Should().Contain("is answering at the moment");

        desk.BeginAnswer("model-b", "?", TradingMode.ByItself);
        _store.IsArchiveBroken = true;
        desk.StartOver(account).Should().Contain("nothing was changed: The folder is gone.");
        _store.IsArchiveBroken = false;
        _store.IsBroken = true;
        desk.StartOver(account).Should().Contain("the old one stays: The disk is gone.");

        desk.Accounts.Single().Should().BeSameAs(account);
        _store.States["model-a"].Account.Trades.Should().ContainSingle();
    }

    [TestMethod]
    public async Task ModelIsNotStartedOverWhileAnOrderOfItIsOpen()
    {
        var desk = CreateDesk();
        await Place(desk, "buy", "BTCUSDT", 20);
        var account = desk.Accounts.Single();
        desk.BeginAnswer("model-a", "?", TradingMode.AskUser);
        var answer = new TaskCompletionSource<bool>();
        _answer = _ => answer.Task;
        var order = Place(desk, "sell", "BTCUSDT", 100);

        // The answer is over, but what it has started is not.
        desk.EndAnswer();
        desk.StartOver(account).Should().Contain("is answering at the moment");
        desk.Invoking(x => x.LoadAccounts()).Should().Throw<InvalidOperationException>();

        answer.SetResult(false);
        await order;
        desk.StartOver(account).Should().BeNull();
    }

    [TestMethod]
    public async Task NothingCanBeOrderedAfterTheAnswer()
    {
        var desk = CreateDesk();
        desk.EndAnswer();

        desk.Mode.Should().Be(TradingMode.Off);
        (await Place(desk, "buy", "BTCUSDT", 20)).Success.Should().BeFalse();
        _store.States.Should().BeEmpty();
    }

    [TestMethod]
    public async Task EveryOrderThatWasDealtWithIsReported()
    {
        var desk = CreateDesk(TradingMode.AskUser);
        var records = new List<ModelAccountEvent>();
        desk.OrderRecorded += (_, record) => records.Add(record);

        await Place(desk, "buy", "BTCUSDT", 90);
        await Place(desk, "buy", "BTCUSDT", 10);
        _answer = _ => Task.FromResult(false);
        await Place(desk, "buy", "ETHUSDT", 10);

        records.Select(x => (x.Kind, x.IsConfirmed)).Should().Equal((ModelAccountEventKind.Refused, false),
            (ModelAccountEventKind.Bought, true), (ModelAccountEventKind.Declined, false));
        records.Should().Equal(desk.Accounts.Single().Journal.Skip(1));
    }

    [TestMethod]
    public async Task AccountThatCouldNotBeSavedIsSavedLater()
    {
        var desk = CreateDesk();
        await Place(desk, "buy", "ETHUSDT", 10);
        _store.IsBroken = true;
        await Place(desk, "buy", "BTCUSDT", 20);
        var account = desk.Accounts.Single();
        account.SaveError.Should().Be("The disk is gone.");
        var changes = 0;
        account.Changed += (_, _) => changes++;

        _store.IsBroken = false;
        desk.Flush(account);
        desk.Flush(account);

        (account.SaveError, changes).Should().Be((null, 1));
        _store.States["model-a"].Account.Trades.Should().HaveCount(2);
    }

    [TestMethod]
    public async Task AllAccountsThatCouldNotBeSavedAreSavedLater()
    {
        var desk = CreateDesk();
        desk.FlushAll().Should().BeNull();
        await Place(desk, "buy", "ETHUSDT", 10);
        desk.BeginAnswer("model-b", "Trade!", TradingMode.ByItself);
        await Place(desk, "buy", "ETHUSDT", 10);
        _store.IsBroken = true;
        await Place(desk, "buy", "BTCUSDT", 20);
        desk.BeginAnswer("model-a", "Trade!", TradingMode.ByItself);
        await Place(desk, "buy", "BTCUSDT", 20);
        desk.EndAnswer();

        desk.FlushAll().Should().Be("The simulated account of model-a could not be saved: The disk is gone.");

        _store.IsBroken = false;
        desk.FlushAll().Should().BeNull();
        _store.States.Values.Select(x => x.Account.Trades.Count).Should().Equal(2, 2);
    }

    [TestMethod]
    public async Task OrderIsPutIntoWordsForTheUser()
    {
        _prices["BTCUSDT"] = 47_140.5;
        var desk = CreateDesk(TradingMode.AskUser);

        await Place(desk, "buy", "BTCUSDT", 15);
        desk.BeginAnswer("model-a", "?", TradingMode.AskUser);
        await Place(desk, "sell", "BTCUSDT", 100);

        _proposals[0].Describe().Should()
            .Be("Buy BTC for 1,500.00 USDT (15 % of its free USDT), at about 47,140.5");
        _proposals[1].Describe().Should().MatchRegex(
            @"^Sell 0\.0317\d+ BTC \(100 % of what it holds\) for about 1,498\.\d\d USDT, at about 47,140\.5$");
    }

    [TestMethod]
    public async Task ToolsOnOtherThreadsAreTakenToTheThreadOfTheDesk()
    {
        var context = new SingleThreadContext();
        var threads = new HashSet<int>();
        _store.Saved = () => threads.Add(Environment.CurrentManagedThreadId);

        var (own, result) = await context.Run(async () =>
        {
            var desk = new SynchronizedTradingDesk(CreateDesk(), SynchronizationContext.Current);
            desk.Mode.Should().Be(TradingMode.ByItself);
            desk.Rules.Should().Be(new TradingRules());
            var outcome = await Task.Run(() => desk.PlaceOrderAsync("BTCUSDT", TradeSide.Buy, 20, "?",
                CancellationToken.None));
            var account = await Task.Run(() => desk.GetAccountAsync(CancellationToken.None));
            account.Account.TradeCount.Should().Be(1);

            // What was given up before its turn came does not run any more.
            await FluentActions.Awaiting(() => Task.Run(() => desk.PlaceOrderAsync("ETHUSDT", TradeSide.Buy, 20, "?",
                new CancellationToken(canceled: true)))).Should().ThrowAsync<OperationCanceledException>();
            return (Environment.CurrentManagedThreadId, outcome);
        });

        result.Trade.Should().NotBeNull();
        threads.Should().Equal(own);
        _store.States["model-a"].Account.Trades.Should().ContainSingle();
    }
}
