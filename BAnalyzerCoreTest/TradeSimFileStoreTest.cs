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

using BAnalyzerCore.TradeSim;
using FluentAssertions;

namespace BAnalyzerCoreTest;

/// <summary>
/// Tests of <see cref="TradeSimFileStore"/>.
/// </summary>
[TestClass]
public class TradeSimFileStoreTest
{
    private static readonly DateTime Now = new(2026, 5, 6, 7, 0, 0, DateTimeKind.Utc);

    private string _directory;

    private string FilePath => Path.Combine(_directory, "trade-sim.xml");

    [TestInitialize]
    public void Initialize()
    {
        _directory = Path.Combine(Path.GetTempPath(), "BAnalyzerTradeSimTest-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_directory);
    }

    [TestCleanup]
    public void Cleanup()
    {
        if (Directory.Exists(_directory))
            Directory.Delete(_directory, recursive: true);
    }

    [TestMethod]
    public void MissingFileGivesFreshStateWithoutWarning()
    {
        var result = new TradeSimFileStore(FilePath).Load();

        result.Warning.Should().BeNull();
        TradeSimulator.Validate(result.State).Should().BeNull();
        result.State.Trades.Should().BeEmpty();
    }

    [TestMethod]
    public void SavedStateIsLoadedBackExactly()
    {
        var sim = new TradeSimulator();
        sim.SetFeeRate(0.00075m, out _);
        sim.Deposit(1234.56789012m, Now, out _);
        var time = new DateTime(2026, 5, 6, 7, 8, 9, 123, DateTimeKind.Utc);
        sim.Execute(new TradeOrder("Bybit", "BTCUSDT", TradeSide.Buy, 100m, AmountUnit.Quote), 43_210.98765m,
            43_210.98765m, 0.005m, time).Success.Should().BeTrue();
        sim.Execute(new TradeOrder("Binance", "ETHUSDT", TradeSide.Buy, 0.25m, AmountUnit.Coin), 2_345.6m,
            2_345.6m, 0.005m, time).Success.Should().BeTrue();
        var store = new TradeSimFileStore(FilePath);

        store.Save(sim.Snapshot());
        var result = store.Load();

        result.Warning.Should().BeNull();
        var restored = new TradeSimulator(result.State);
        restored.Balances.Should().BeEquivalentTo(sim.Balances);
        restored.Trades.Should().BeEquivalentTo(sim.Trades);
        restored.Transfers.Should().BeEquivalentTo(sim.Transfers, x => x.WithStrictOrdering());
        restored.Transfers.Should().ContainSingle().Which.TimeUtc.Should().Be(Now);
        restored.Trades[0].TimeUtc.Kind.Should().Be(DateTimeKind.Utc);
        restored.FeeRate.Should().Be(0.00075m);
        result.State.NextTradeId.Should().Be(3);
        File.Exists(FilePath + ".tmp").Should().BeFalse();
    }

    [TestMethod]
    public void SaveOverwritesExistingFileAndCreatesDirectory()
    {
        var path = Path.Combine(_directory, "sub", "trade-sim.xml");
        var store = new TradeSimFileStore(path);
        var sim = new TradeSimulator();

        store.Save(sim.Snapshot());
        sim.Deposit(10m, Now, out _);
        store.Save(sim.Snapshot());

        store.Load().State.Balances["USDT"].Should().Be(10m);
    }

    /// <summary>
    /// A file as version 1 of the application wrote it: it has no transfers.
    /// </summary>
    private const string Version1File = """
        <TradeSimState xmlns="BAnalyzer.TradeSim" xmlns:i="http://www.w3.org/2001/XMLSchema-instance">
          <Version>1</Version>
          <FeeRate>0.002</FeeRate>
          <Balances xmlns:a="http://schemas.microsoft.com/2003/10/Serialization/Arrays">
            <a:KeyValueOfstringdecimal><a:Key>USDT</a:Key><a:Value>9028.77</a:Value></a:KeyValueOfstringdecimal>
            <a:KeyValueOfstringdecimal><a:Key>BTC</a:Key><a:Value>0.00999</a:Value></a:KeyValueOfstringdecimal>
          </Balances>
          <Trades>
            <TradeRecord>
              <Id>1</Id><TimeUtc>2026-01-15T15:40:12.123Z</TimeUtc><Exchange>Binance</Exchange>
              <Symbol>BTCUSDT</Symbol><Asset>BTC</Asset><Side>Buy</Side><Price>97123.45</Price>
              <CoinAmount>0.01</CoinAmount><QuoteAmount>971.2345</QuoteAmount>
              <Fee>0.00001</Fee><FeeAsset>BTC</FeeAsset><FeeRate>0.001</FeeRate>
            </TradeRecord>
          </Trades>
          <NextTradeId>2</NextTradeId>
        </TradeSimState>
        """;

    [TestMethod]
    public void FileOfVersion1IsUpgradedAndStoredAtOnce()
    {
        File.WriteAllText(FilePath, Version1File);

        var first = new TradeSimFileStore(FilePath) { UtcNow = () => Now }.Load();
        // The moment of the upgrade must not move with the next start of the application.
        var second = new TradeSimFileStore(FilePath) { UtcNow = () => Now.AddDays(3) }.Load();

        first.Warning.Should().BeNull();
        second.Warning.Should().BeNull();

        // The file of the old version is kept next to the upgraded one.
        var copy = new TradeSimFileStore(FilePath).GetOldVersionCopyPath(1);
        Directory.GetFiles(_directory).Should().BeEquivalentTo(FilePath, copy);
        Path.GetFileName(copy).Should().Be("trade-sim.v1.xml");
        File.ReadAllText(copy).Should().Be(Version1File);
        File.ReadAllText(FilePath).Should().Contain("<Version>2</Version>").And.Contain("TransferRecord");

        foreach (var state in new[] { first.State, second.State })
        {
            state.Version.Should().Be(TradeSimState.CurrentVersion);
            state.FeeRate.Should().Be(0.002m);
            state.Trades.Should().ContainSingle().Which.Price.Should().Be(97123.45m);
            state.Transfers.Select(x => (x.Asset, x.Amount, x.LastTradeId, x.TimeUtc))
                .Should().Equal(("USDT", 9028.77m, 1, Now), ("BTC", 0.00999m, 1, Now));

            var sim = new TradeSimulator(state);
            sim.GetBalance("USDT").Should().Be(9028.77m);
            sim.GetBalance("BTC").Should().Be(0.00999m);
        }
    }

    [TestMethod]
    public void EarlierCopyOfAnOldFileIsNotOverwritten()
    {
        var store = new TradeSimFileStore(FilePath) { UtcNow = () => Now };
        File.WriteAllText(store.GetOldVersionCopyPath(1), "an earlier copy");
        File.WriteAllText(FilePath, Version1File);

        var result = store.Load();

        result.Warning.Should().BeNull();
        result.State.Version.Should().Be(TradeSimState.CurrentVersion);
        File.ReadAllText(store.GetOldVersionCopyPath(1)).Should().Be("an earlier copy");
    }

    [TestMethod]
    public void InvalidFileOfVersion1IsTreatedAsCorrupt()
    {
        File.WriteAllText(FilePath, Version1File.Replace("9028.77", "-1"));

        var result = new TradeSimFileStore(FilePath) { UtcNow = () => Now }.Load();

        result.Warning.Should().Contain("negative");
        result.State.Transfers.Should().BeEmpty();
        var backup = Directory.GetFiles(_directory, "trade-sim.corrupt-*.xml").Should().ContainSingle().Subject;
        File.ReadAllText(backup).Should().Contain("<Version>1</Version>");
        Directory.GetFiles(_directory).Should().ContainSingle();
    }

    [TestMethod]
    public void CorruptFileIsPreservedAndFreshStateIsReturned()
    {
        File.WriteAllText(FilePath, "this is not xml");

        var result = new TradeSimFileStore(FilePath).Load();

        result.Warning.Should().NotBeNullOrEmpty();
        result.State.Balances.Should().BeEquivalentTo(new Dictionary<string, decimal> { ["USDT"] = 0m });
        File.Exists(FilePath).Should().BeFalse();
        var backups = Directory.GetFiles(_directory, "trade-sim.corrupt-*.xml");
        backups.Should().ContainSingle();
        File.ReadAllText(backups[0]).Should().Be("this is not xml");
        result.Warning.Should().Contain(backups[0]);
    }

    [TestMethod]
    public void InvalidStateIsTreatedAsCorrupt()
    {
        var store = new TradeSimFileStore(FilePath);
        store.Save(new TradeSimState { FeeRate = 0.5m });

        var result = store.Load();

        result.Warning.Should().Contain("fee rate");
        result.State.FeeRate.Should().Be(TradeSimState.DefaultFeeRate);
        Directory.GetFiles(_directory, "trade-sim.corrupt-*.xml").Should().ContainSingle();
    }

    [TestMethod]
    public void RepeatedCorruptionsDoNotOverwriteEarlierBackups()
    {
        var store = new TradeSimFileStore(FilePath);

        File.WriteAllText(FilePath, "first");
        store.Load();
        File.WriteAllText(FilePath, "second");
        store.Load();

        Directory.GetFiles(_directory, "trade-sim.corrupt-*.xml").Select(File.ReadAllText)
            .Should().BeEquivalentTo("first", "second");
    }
}
