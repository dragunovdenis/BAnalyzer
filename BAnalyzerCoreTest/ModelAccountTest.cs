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

using BAnalyzer.DataStructures;
using BAnalyzerCore.Ollama;
using BAnalyzerCore.TradeSim;
using BAnalyzerCore.Utils;
using FluentAssertions;

namespace BAnalyzerCoreTest;

/// <summary>
/// Tests of <see cref="ModelAccount"/> and <see cref="ModelAccountFileStore"/>.
/// </summary>
[TestClass]
public class ModelAccountTest
{
    private static readonly DateTime Now = new(2027, 1, 2, 12, 0, 0, DateTimeKind.Utc);

    private static readonly TradingRules Rules = new();

    private readonly string _folder =
        Path.Combine(Path.GetTempPath(), "BAnalyzerModelAccountTest-" + Guid.NewGuid().ToString("N"));

    [TestCleanup]
    public void Cleanup()
    {
        if (Directory.Exists(_folder))
            Directory.Delete(_folder, recursive: true);
    }

    /// <summary>
    /// Trades in the given account at the given price, past the rules for models.
    /// </summary>
    private static void Trade(ModelAccount account, TradeSide side, string symbol, decimal amount, decimal price) =>
        account.Simulator.Execute(new TradeOrder("Binance", symbol, side, amount,
            side == TradeSide.Buy ? AmountUnit.Quote : AmountUnit.Coin), price, price, 0, Now)
            .Success.Should().BeTrue();

    /// <summary>
    /// Creates an order at the given prices; the first one is that of the coin.
    /// </summary>
    private static TradeOrder Order(ModelAccount account, TradeSide side, string symbol, int percent,
        out string problem, params (string Asset, decimal Price)[] prices) =>
        account.CreateOrder("Binance", symbol, side, percent,
            account.Simulator.Valuate(prices.ToDictionary(x => x.Asset, x => x.Price)), prices[0].Price, Rules,
            out problem);

    [TestMethod]
    public void NewAccountHasItsMoneyAndSaysSo()
    {
        var account = ModelAccount.Open("model-a", 10_000, Now);

        account.Simulator.Balances.Should().Equal(new Dictionary<string, decimal> { ["USDT"] = 10_000 });
        account.Simulator.Transfers.Should().ContainSingle().Which.Amount.Should().Be(10_000);
        account.Journal.Should().ContainSingle().Which.Should().Be(new ModelAccountEvent
        {
            TimeUtc = Now, Kind = ModelAccountEventKind.Opened, Text = "Opened with 10000 USDT.",
        });
    }

    [TestMethod]
    public void PurchaseIsLimitedToAQuarterOfTheAccount()
    {
        var account = ModelAccount.Open("model-a", 10_000, Now);

        Order(account, TradeSide.Buy, "BTCUSDT", 25, out var problem, ("BTC", 100)).Should()
            .Be(new TradeOrder("Binance", "BTCUSDT", TradeSide.Buy, 2500, AmountUnit.Quote));
        problem.Should().BeNull();

        Order(account, TradeSide.Buy, "BTCUSDT", 26, out problem, ("BTC", 100)).Should().BeNull();
        problem.Should().Be("At most 25 % of the free USDT can be spent on BTC now, because a purchase may be at " +
                            "most 25 % of the value of the account.");

        // What is free is less after a purchase, so the same amount is a larger part of it.
        Trade(account, TradeSide.Buy, "ETHUSDT", 5000, 10);
        ModelAccount.GetMaxPurchase("BTC", account.Simulator.Valuate(new Dictionary<string, decimal> { ["ETH"] = 10 }),
            Rules).Percent.Should().Be(49);
        Order(account, TradeSide.Buy, "BTCUSDT", 49, out _, ("BTC", 100), ("ETH", 10)).Amount.Should().Be(2450);
        Order(account, TradeSide.Buy, "BTCUSDT", 50, out _, ("BTC", 100), ("ETH", 10)).Should().BeNull();
    }

    [TestMethod]
    public void OneCoinIsLimitedToHalfOfTheAccount()
    {
        var account = ModelAccount.Open("model-a", 10_000, Now);
        Trade(account, TradeSide.Buy, "BTCUSDT", 4000, 100);

        // 3996 of 9996 are held: 1002 more are allowed, which is 16.7 % of the free 6000.
        Order(account, TradeSide.Buy, "BTCUSDT", 16, out var problem, ("BTC", 100)).Amount.Should().Be(960);
        Order(account, TradeSide.Buy, "BTCUSDT", 17, out problem, ("BTC", 100)).Should().BeNull();
        problem.Should().Be("At most 16 % of the free USDT can be spent on BTC now, because one coin may be at most " +
                            "50 % of the value of the account.");

        // The coin has risen above the limit by itself: it may stay, but nothing may be added.
        Order(account, TradeSide.Buy, "BTCUSDT", 1, out problem, ("BTC", 200)).Should().BeNull();
        problem.Should().Be("No BTC can be bought now, because one coin may be at most 50 % of the value of the " +
                            "account.");
        Order(account, TradeSide.Buy, "ETHUSDT", 1, out _, ("ETH", 10), ("BTC", 200)).Should().NotBeNull();
    }

    [TestMethod]
    public void OrderHasToBeWorthSomethingUnlessEverythingIsSold()
    {
        var account = ModelAccount.Open("model-a", 900, Now);
        Order(account, TradeSide.Buy, "BTCUSDT", 1, out var problem, ("BTC", 100)).Should().BeNull();
        problem.Should().Be("1 % of the free USDT are only 9 USDT, and an order must be worth at least 10 USDT.");
        Order(account, TradeSide.Buy, "BTCUSDT", 2, out _, ("BTC", 100)).Amount.Should().Be(18);

        Trade(account, TradeSide.Buy, "BTCUSDT", 895, 100);
        Order(account, TradeSide.Buy, "ETHUSDT", 100, out problem, ("ETH", 10), ("BTC", 100)).Should().BeNull();
        problem.Should().Be("No ETH can be bought now, because an order must be worth at least 10 USDT.");

        // 8.941... coins are held. At a price of 1 they are not worth 10.
        Order(account, TradeSide.Sell, "BTCUSDT", 99, out problem, ("BTC", 1)).Should().BeNull();
        problem.Should().Be("99 % of the held BTC are worth less than 10 USDT, which is too little for an order. " +
                            "100 % can always be sold.");
        Order(account, TradeSide.Sell, "BTCUSDT", 100, out problem, ("BTC", 1)).Amount.Should()
            .Be(account.Simulator.GetBalance("BTC"));
    }

    [TestMethod]
    public void OrderAtTheLimitSurvivesASmallMovementOfThePrices()
    {
        // 4000 of 10000 are in BTC, and 1000 more are exactly what is allowed.
        var account = ModelAccount.Open("model-a", 10_000, Now);
        account.Simulator.SetFeeRate(0, out _);
        Trade(account, TradeSide.Buy, "BTCUSDT", 4000, 100);
        Trade(account, TradeSide.Buy, "ETHUSDT", 1000, 10);
        var order = Order(account, TradeSide.Buy, "BTCUSDT", 20, out _, ("BTC", 100), ("ETH", 10));
        order.Amount.Should().Be(1000);

        string Check(TradeOrder checkedOrder, decimal btc, decimal? eth)
        {
            var prices = new Dictionary<string, decimal> { ["BTC"] = btc };

            if (eth != null)
                prices["ETH"] = eth.Value;

            return ModelAccount.CheckAgain(checkedOrder, account.Simulator.Valuate(prices), Rules);
        }

        Check(order, 100.4m, 10).Should().BeNull();
        Check(order, 102, 10).Should().Be("The account has changed in the meantime. At most 19 % of the free USDT " +
            "can be spent on BTC now, because one coin may be at most 50 % of the value of the account.");
        Check(order, 100, null).Should().StartWith("Not every coin of the account has a price any more. At most 10 %");
        Check(order with { Side = TradeSide.Sell }, 200, 10).Should().BeNull("a sale is never too large by the rules");
    }

    [TestMethod]
    public void SmallAccountIsToldBothRulesThatKeepItFromBuying()
    {
        var account = ModelAccount.Open("model-a", 30, Now);

        Order(account, TradeSide.Buy, "BTCUSDT", 50, out var problem, ("BTC", 100)).Should().BeNull();
        problem.Should().Be("No BTC can be bought now, because a purchase may be at most 25 % of the value of the " +
                            "account, and an order must be worth at least 10 USDT.");
    }

    [TestMethod]
    public void OnlyWhatIsHeldCanBeSoldAndOnlyForUsdt()
    {
        var account = ModelAccount.Open("model-a", 10_000, Now);
        Trade(account, TradeSide.Buy, "BTCUSDT", 2000, 100);

        Order(account, TradeSide.Sell, "BTCUSDT", 50, out _, ("BTC", 100)).Should()
            .Be(new TradeOrder("Binance", "BTCUSDT", TradeSide.Sell, 9.99m, AmountUnit.Coin));
        Order(account, TradeSide.Sell, "ETHUSDT", 50, out var problem, ("ETH", 10)).Should().BeNull();
        problem.Should().Be("The account holds no ETH, and only what it holds can be sold.");
        Order(account, TradeSide.Buy, "ETHBTC", 10, out problem, ("ETH", 10)).Should().BeNull();
        problem.Should().Contain("is not a trading pair with USDT");

        foreach (var percent in new[] { 0, -5, 101 })
        {
            Order(account, TradeSide.Buy, "ETHUSDT", percent, out problem, ("ETH", 10)).Should().BeNull();
            problem.Should().Be("The percentage must be a whole number from 1 to 100.");
        }
    }

    [TestMethod]
    public void NothingCanBeBoughtWithoutMoney()
    {
        var account = ModelAccount.Open("model-a", 1000, Now);
        Trade(account, TradeSide.Buy, "BTCUSDT", 1000, 100);

        Order(account, TradeSide.Buy, "ETHUSDT", 50, out var problem, ("ETH", 10), ("BTC", 100)).Should().BeNull();
        problem.Should().Be("No ETH can be bought now, because there is no free USDT.");
    }

    [TestMethod]
    public void AveragePriceIsThatOfTheCoinsThatAreStillHeld()
    {
        var account = ModelAccount.Open("model-a", 10_000, Now);
        account.GetAveragePrice("BTC").Should().BeNull();

        // 1000 and 3000 USDT for 9.99 and 14.985 coins.
        Trade(account, TradeSide.Buy, "BTCUSDT", 1000, 100);
        Trade(account, TradeSide.Buy, "ETHUSDT", 500, 7);
        Trade(account, TradeSide.Buy, "BTCUSDT", 3000, 200);
        account.GetAveragePrice("BTC").Should().BeApproximately(4000 / 24.975m, 1e-9m);

        // A sale does not change the average, whatever its price; a purchase after everything was sold starts anew.
        Trade(account, TradeSide.Sell, "BTCUSDT", 10, 500);
        account.GetAveragePrice("BTC").Should().BeApproximately(4000 / 24.975m, 1e-9m);
        Trade(account, TradeSide.Sell, "BTCUSDT", account.Simulator.GetBalance("BTC"), 500);
        account.GetAveragePrice("BTC").Should().BeNull();
        Trade(account, TradeSide.Buy, "BTCUSDT", 1000, 50);
        account.GetAveragePrice("BTC").Should().BeApproximately(1000 / 19.98m, 1e-9m);
    }

    [TestMethod]
    public void JournalIsLimitedAndLongTextsAreShortened()
    {
        var account = ModelAccount.Open("model-a", 1000, Now);

        for (var i = 0; i < ModelAccount.MaxJournalLength; i++)
            account.AddToJournal(new ModelAccountEvent
            {
                TimeUtc = Now, Kind = ModelAccountEventKind.Refused, Text = $"{i}", Reason = new string('x', 600),
            });

        account.Journal.Should().HaveCount(ModelAccount.MaxJournalLength);
        account.Journal[0].Text.Should().Be("0", "the oldest record was dropped");
        account.Journal[0].Reason.Should().Be(new string('x', ModelAccount.MaxTextLength) + "…");

        // An emoji consists of two characters, which stay together.
        var cut = new string('x', ModelAccount.MaxTextLength - 1);
        account.AddToJournal(new ModelAccountEvent { Text = cut + "🚀🚀", Question = " short " });
        (account.Journal[^1].Text, account.Journal[^1].Question).Should().Be((cut + "…", "short"));
    }

    [TestMethod]
    public void AccountSurvivesSavingAndLoading()
    {
        // Arrange
        var store = new ModelAccountFileStore(_folder);
        var account = ModelAccount.Open("qwen3.6:35b", 10_000, Now);
        Trade(account, TradeSide.Buy, "BTCUSDT", 2000, 100);
        account.AddToJournal(new ModelAccountEvent
        {
            TimeUtc = Now, Kind = ModelAccountEventKind.Bought, Text = "Bought.", Reason = "It rises.",
            Question = "Trade!", TradeId = 1, IsConfirmed = true,
        });

        // Act
        store.Load("qwen3.6:35b").Should().BeNull("there is none yet");
        store.Save(account.Snapshot());
        var loaded = new ModelAccount(store.Load("qwen3.6:35b"));

        // Assert
        loaded.Snapshot().Should().BeEquivalentTo(account.Snapshot());
        loaded.Journal.Should().Equal(account.Journal);

        // The account inside can have the format of an older version.
        var old = account.Snapshot();
        old.Account.Version = 1;
        store.Save(old);
        store.Load("qwen3.6:35b").Account.Version.Should().Be(TradeSimState.CurrentVersion);

        Path.GetFileName(store.GetFilePath("qwen3.6:35b")).Should().MatchRegex("^qwen3\\.6_35b-[0-9a-f]{8}\\.xml$");
    }

    [TestMethod]
    public void NamesOfModelsDoNotLeaveTheFolderAndAreKeptApart()
    {
        var store = new ModelAccountFileStore(_folder);
        string[] models = ["a:b", "a_b", "a/b", "..", "../a", "C:\\a", "A:b", new string('m', 300), "модель"];

        models.Select(store.GetFilePath).Should().OnlyHaveUniqueItems();
        models.Select(x => Path.GetDirectoryName(Path.GetFullPath(store.GetFilePath(x)))).Should()
            .OnlyContain(x => x == Path.GetFullPath(_folder));

        foreach (var model in models)
            store.Save(ModelAccount.Open(model, 100, Now).Snapshot());

        models.Should().OnlyContain(x => store.Load(x).Model == x);
    }

    [TestMethod]
    public void FileThatCanNotBeUsedIsReportedAndLeftAlone()
    {
        var store = new ModelAccountFileStore(_folder);
        var state = ModelAccount.Open("model-a", 100, Now).Snapshot();

        void Check(Action<ModelAccountState> spoil, string message)
        {
            var spoiled = ModelAccount.Open("model-a", 100, Now).Snapshot();
            store.Save(spoiled);
            spoil(spoiled);
            DataContractSerializationUtils.SaveToFile(store.GetFilePath("model-a"), spoiled);
            store.Invoking(x => x.Load("model-a")).Should().Throw<InvalidDataException>().WithMessage(message);
        }

        Check(x => x.Version = 2, "*newer version*");
        Check(x => x.Version = 0, "*Unknown format version*");
        Check(x => x.Model = "model-b", "It belongs to another model.");
        Check(x => x.Model = " ", "*which model*");
        Check(x => x.Capital = 0, "*money at the start*");
        Check(x => x.Journal = null, "*journal*");
        Check(x => x.Account.Balances["USDT"] = -1, "*negative*");
        Check(x => x.Account = null, "*missing*");

        File.WriteAllText(store.GetFilePath("model-a"), "nonsense");
        store.Invoking(x => x.Load("model-a")).Should().Throw<Exception>();
        File.ReadAllText(store.GetFilePath("model-a")).Should().Be("nonsense");
        ModelAccountState.Validate(state).Should().BeNull();
    }

    [TestMethod]
    public void AllAccountsAreLoadedAndTheBrokenFilesAreReported()
    {
        var store = new ModelAccountFileStore(_folder);
        store.LoadAll().Should().BeEquivalentTo(new ModelAccountsLoadResult([], []), "there is no folder yet");

        store.Save(ModelAccount.Open("a:1", 100, Now).Snapshot());
        store.Save(ModelAccount.Open("b:1", 200, Now).Snapshot());
        File.Copy(store.GetFilePath("a:1"), Path.Combine(_folder, "copy.xml"));
        File.WriteAllText(Path.Combine(_folder, "broken.xml"), "<?");

        var (states, problems) = store.LoadAll();

        states.Select(x => x.Model).Should().BeEquivalentTo("a:1", "b:1");
        problems.Should().HaveCount(2);
        problems.Should().ContainSingle(x => x.Contains("copy.xml") && x.Contains("renamed or copied"));
        problems.Should().ContainSingle(x => x.Contains("broken.xml"));
    }

    [TestMethod]
    public void AccountsThatArePutAsideAreKeptAndNotLoaded()
    {
        var store = new ModelAccountFileStore(_folder) { UtcNow = () => Now };
        var first = ModelAccount.Open("a:1", 100, Now).Snapshot();
        store.Save(first);

        store.Archive(first);
        store.Archive(ModelAccount.Open("a:1", 200, Now).Snapshot());

        store.LoadAll().States.Should().ContainSingle().Which.Capital.Should().Be(100);
        var files = Directory.GetFiles(Path.Combine(_folder, ModelAccountFileStore.ArchiveFolder)).Order().ToArray();
        files.Select(Path.GetFileName).Should().HaveCount(2).And.OnlyContain(x => x.Contains("-20270102-120000"));
        files.Select(x => DataContractSerializationUtils.LoadFromFile<ModelAccountState>(x).Capital)
            .Should().BeEquivalentTo([100m, 200m]);
    }

    [TestMethod]
    public void NumberOfRestartsIsKeptAndAFileWithoutItIsRead()
    {
        var store = new ModelAccountFileStore(_folder);
        store.Save(ModelAccount.Open("a:1", 100, Now, restarts: 3).Snapshot());
        new ModelAccount(store.Load("a:1")).Restarts.Should().Be(3);

        var path = store.GetFilePath("a:1");
        var text = File.ReadAllText(path);
        text.Should().Contain("<Restarts>3</Restarts>");
        File.WriteAllText(path, text.Replace("<Restarts>3</Restarts>", string.Empty));
        store.Load("a:1").Restarts.Should().Be(0);

        File.WriteAllText(path, text.Replace("<Restarts>3</Restarts>", "<Restarts>-1</Restarts>"));
        store.Invoking(x => x.Load("a:1")).Should().Throw<InvalidDataException>();
    }

    [TestMethod]
    public void RulesThatMakeNoSenseAreNamed()
    {
        TradingRules.Validate(Rules).Should().BeNull();
        TradingRules.Validate(Rules with { MaxPurchaseShare = 1, MaxCoinShare = 1, MaxOrdersPerAnswer = 20 }).Should()
            .BeNull();

        Check(Rules with { Capital = 99 }, "capital must be from 100 to 1,000,000,000 USDT");
        Check(Rules with { Capital = 1_000_000_001 }, "capital");
        Check(Rules with { MaxPurchaseShare = 0.009m }, "largest purchase must");
        Check(Rules with { MaxPurchaseShare = 1.01m }, "largest purchase must");
        Check(Rules with { MaxCoinShare = 0 }, "share of one coin");
        Check(Rules with { MinOrder = 0.5m }, "at least 1 USDT");
        Check(Rules with { MinOrder = 2501 }, "nothing could ever be bought");
        Check(Rules with { MaxCoinShare = 0.1m, MinOrder = 1001 }, "nothing could ever be bought");
        Check(Rules with { MaxOrdersPerAnswer = 0 }, "orders per answer");
        Check(Rules with { MaxOrdersPerAnswer = 21 }, "orders per answer");

        static void Check(TradingRules rules, string problem) =>
            TradingRules.Validate(rules).Should().Contain(problem);
    }

    [TestMethod]
    public void ChoicesOfTheUserAreKeptAndUnusableOnesAreReplaced()
    {
        var settings = new TradingSettings();
        (settings.Mode, settings.GetRules()).Should().Be((TradingMode.Off, Rules));

        var chosen = new TradingRules
        {
            Capital = 5000, MaxPurchaseShare = 0.1m, MaxCoinShare = 0.2m, MinOrder = 20, MaxOrdersPerAnswer = 2,
        };
        settings.Mode = TradingMode.AskUser;
        settings.SetRules(chosen);
        settings.Invoking(x => x.SetRules(chosen with { Capital = 0 })).Should().Throw<ArgumentException>();

        var path = Path.Combine(_folder, "settings.xml");
        DataContractSerializationUtils.SaveToFile(path, settings);
        var loaded = DataContractSerializationUtils.LoadFromFile<TradingSettings>(path);
        (loaded.Mode, loaded.GetRules()).Should().Be((TradingMode.AskUser, chosen));

        File.WriteAllText(path, File.ReadAllText(path).Replace("<Capital>5000</Capital>", string.Empty));
        loaded = DataContractSerializationUtils.LoadFromFile<TradingSettings>(path);
        loaded.GetRules().Should().Be(Rules);
    }

    [TestMethod]
    public void RecordsArePutIntoWords()
    {
        var bought = new ModelAccountEvent
        {
            Kind = ModelAccountEventKind.Bought, Text = "Bought 1 BTC.", Reason = "It rises.",
            Question = "Trade\nnow!", TradeId = 1, IsConfirmed = true,
        };

        ModelAccountText.Describe(bought).Should().Be("Bought 1 BTC. You have confirmed it.");
        ModelAccountText.Describe(bought with { IsConfirmed = false }).Should().Be("Bought 1 BTC. You were not asked.");
        ModelAccountText.Describe(new ModelAccountEvent { Kind = ModelAccountEventKind.Declined, Text = "Buy." })
            .Should().Be("Not executed: Buy.");
        ModelAccountText.DescribeInFull(bought).Split(Environment.NewLine).Should()
            .Equal("Bought 1 BTC. You have confirmed it.", "Reason: It rises.", "Question: Trade now!");
        ModelAccountText.DescribeInFull(ModelAccount.Open("a", 100, Now).Journal[0]).Should()
            .Be("Opened with 100 USDT.");
    }

    [TestMethod]
    public async Task FirstAnswerToAWaitingOrderCounts()
    {
        var quote = ModelAccount.Open("a", 1000, Now).Simulator
            .Quote(new TradeOrder("Binance", "BTCUSDT", TradeSide.Buy, 100, AmountUnit.Quote), 50);
        var proposal = new OrderProposal("a", 10, quote, " It rises. ");
        var order = new PendingOrder(proposal, new DateTime(2027, 1, 2, 9, 5, 0));

        order.Text.Should().Be("Buy BTC for 100.00 USDT (10 % of its free USDT), at about 50.");
        order.Reason.Should().Be("Reason: It rises.");
        order.Deadline.Should().Contain("09:05");

        var answer = order.WaitAsync(CancellationToken.None);
        // A double click on the order before this one does not count.
        order.Answer(true);
        order.IsEnabled.Should().BeFalse();
        answer.IsCompleted.Should().BeFalse();

        var changes = new List<string>();
        order.PropertyChanged += (_, e) => changes.Add(e.PropertyName);
        await order.EnableAsync(TimeSpan.Zero);
        order.IsEnabled.Should().BeTrue();
        changes.Should().Equal(nameof(PendingOrder.IsEnabled));
        order.Answer(true);
        order.Answer(false);
        (await answer).Should().BeTrue();

        using var cancellation = new CancellationTokenSource();
        answer = new PendingOrder(proposal, Now).WaitAsync(cancellation.Token);
        cancellation.Cancel();
        await FluentActions.Awaiting(() => answer).Should().ThrowAsync<OperationCanceledException>();
    }

    [TestMethod]
    public void FileThatIsInUseForAMomentIsTriedAgain()
    {
        var pauses = 0;
        FileStream user = null;
        var store = new ModelAccountFileStore(_folder)
        {
            // The other program is done with the file after the second attempt.
            Pause = () =>
            {
                if (++pauses == 2)
                    user.Dispose();
            },
        };
        store.Save(ModelAccount.Open("a", 100, Now).Snapshot());

        using (user = File.Open(store.GetFilePath("a"), FileMode.Open, FileAccess.Read, FileShare.Read))
            store.Save(ModelAccount.Open("a", 200, Now).Snapshot());

        pauses.Should().Be(2);
        pauses = 0;

        using (user = File.Open(store.GetFilePath("a"), FileMode.Open, FileAccess.Read, FileShare.None))
            store.LoadAll().States.Single().Capital.Should().Be(200);

        pauses.Should().Be(2);

        // Not for ever.
        using (File.Open(store.GetFilePath("a"), FileMode.Open, FileAccess.Read, FileShare.None))
            store.Invoking(x => x.Save(ModelAccount.Open("a", 300, Now).Snapshot())).Should().Throw<Exception>();

        pauses.Should().Be(4);
        store.Load("a").Capital.Should().Be(200);
    }

    [TestMethod]
    public void FolderCanBeLockedOnce()
    {
        using (var folderLock = FolderLock.TryTake(_folder))
        {
            folderLock.Should().NotBeNull();
            FolderLock.TryTake(_folder).Should().BeNull();
            // The accounts can be read and written meanwhile.
            new ModelAccountFileStore(_folder).Save(ModelAccount.Open("a", 100, Now).Snapshot());
        }

        Directory.GetFiles(_folder).Should().ContainSingle("the lock leaves no file behind");
        using var again = FolderLock.TryTake(_folder);
        again.Should().NotBeNull();
    }
}
