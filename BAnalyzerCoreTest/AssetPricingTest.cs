//Copyright (c) 2024 Denys Dragunov, dragunovdenis@gmail.com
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
using BAnalyzerCore.DataStructures;
using System.Runtime.Serialization;
using System.Text;

namespace BAnalyzerCoreTest;

[TestClass]
public class AssetPricingTest
{
    /// <summary>
    /// Returns an asset.
    /// </summary>
    private static AssetRecord Asset(string id, double amount, double investment, bool selected = true) =>
        new() { AssetId = id, Amount = amount, Investment = investment, Selected = selected };

    /// <summary>
    /// Returns a client that knows the given prices only.
    /// </summary>
    private static StubToolClient Client(Dictionary<string, double> prices, List<string> requests = null) =>
        new(null)
        {
            PriceHandler = symbol =>
            {
                requests?.Add(symbol);
                return Task.FromResult<IPriceData>(prices.TryGetValue(symbol, out var price)
                    ? new PriceData(price, symbol, DateTime.UtcNow) : null);
            }
        };

    [TestMethod]
    public async Task RetrievesEveryPriceOnce()
    {
        // Arrange
        var requests = new List<string>();
        var client = Client(new() { ["BTCUSDT"] = 50000, ["ETHUSDT"] = 1500 }, requests);

        // Act
        var prices = await AssetPricing.RetrieveAsync(["BTCUSDT", "ETHUSDT", "BTCUSDT", "XYZUSDT"], client);

        // Assert
        CollectionAssert.AreEqual(new[] { "BTCUSDT", "ETHUSDT", "XYZUSDT" }, requests);
        Assert.AreEqual(3, prices.Count);
        Assert.AreEqual(50000, prices["BTCUSDT"]);
        Assert.AreEqual(1500, prices["ETHUSDT"]);
        Assert.AreEqual(double.NaN, prices["XYZUSDT"]);
    }

    [TestMethod]
    public async Task DoesNotWaitForAPriceForever()
    {
        // Arrange: the exchange does not answer the request for ETH
        var client = new StubToolClient(null)
        {
            PriceHandler = symbol => symbol == "ETHUSDT" ? new TaskCompletionSource<IPriceData>().Task :
                Task.FromResult<IPriceData>(new PriceData(50000, symbol, DateTime.UtcNow))
        };

        // Act
        var prices = await AssetPricing.RetrieveAsync(["BTCUSDT", "ETHUSDT"], client, TimeSpan.FromMilliseconds(50))
            .WaitAsync(TimeSpan.FromSeconds(10));

        // Assert
        Assert.AreEqual(50000, prices["BTCUSDT"]);
        Assert.AreEqual(double.NaN, prices["ETHUSDT"]);
    }

    [TestMethod]
    public async Task HasNoPricesWithoutAnExchange()
    {
        var prices = await AssetPricing.RetrieveAsync(["BTCUSDT"], client: null);

        Assert.AreEqual(double.NaN, prices["BTCUSDT"]);
    }

    [TestMethod]
    public void AssignsThePricesToTheAssets()
    {
        // Arrange
        AssetRecord[] assets = [Asset("BTC", 0.1, 4000), Asset("ETH", 2, 3000), Asset("SOL", 1, 100)];
        assets[1].Price = 1500;
        assets[2].Price = 80;

        // Act: SOL has been added after the prices were requested, ETH has no price anymore
        AssetPricing.Apply(new Dictionary<string, double> { ["BTCUSDT"] = 50000, ["ETHUSDT"] = double.NaN }, assets);

        // Assert
        CollectionAssert.AreEqual(new[] { 50000, double.NaN, 80 }, assets.Select(x => x.Price).ToArray());
        Assert.AreEqual(5000, assets[0].CurrentValue);
        Assert.AreEqual(1000, assets[0].CurrentProfit);
    }

    [TestMethod]
    public void SumsUpTheSelectedAssets()
    {
        // Arrange: the price of the asset that is not selected is not known
        AssetRecord[] assets = [Asset("BTC", 0.1, 4000), Asset("ETH", 2, 3500), Asset("SOL", 1, 100, selected: false)];
        assets[0].Price = 50000;
        assets[1].Price = 1500;

        // Act + Assert
        Assert.AreEqual((8000, 500), AssetPricing.GetTotals(assets));

        assets[2].Selected = true;
        Assert.AreEqual((double.NaN, double.NaN), AssetPricing.GetTotals(assets));

        Assert.AreEqual((0, 0), AssetPricing.GetTotals([]));
    }

    [TestMethod]
    public void HasNoValueWithoutAPrice()
    {
        // Arrange
        var asset = Asset("BTC", 0.1, 5000);
        var changes = new List<string>();
        asset.PropertyChanged += (_, e) => changes.Add(e.PropertyName);

        // Act + Assert: the investment must not be shown as a loss
        Assert.AreEqual(double.NaN, asset.Price);
        Assert.AreEqual(double.NaN, asset.CurrentValue);
        Assert.AreEqual(double.NaN, asset.CurrentProfit);

        asset.Price = 0;

        Assert.AreEqual(-5000, asset.CurrentProfit);
        CollectionAssert.AreEqual(new[] { nameof(AssetRecord.Price), nameof(AssetRecord.CurrentValue),
            nameof(AssetRecord.CurrentProfit) }, changes);
    }

    [TestMethod]
    public void LoadsStoredAssets()
    {
        // Arrange: as earlier versions have stored it
        const string stored = """
            <AssetRecord xmlns="http://schemas.datacontract.org/2004/07/BAnalyzer.DataStructures">
              <Amount>0.1</Amount><AssetId>BTC</AssetId><Investment>5000</Investment><Selected>true</Selected>
            </AssetRecord>
            """;
        var serializer = new DataContractSerializer(typeof(AssetRecord));

        // Act
        var asset = (AssetRecord)serializer.ReadObject(new MemoryStream(Encoding.UTF8.GetBytes(stored)));

        // Assert
        Assert.AreEqual("BTC", asset.AssetId);
        Assert.AreEqual(0.1, asset.Amount);
        Assert.AreEqual(5000, asset.Investment);
        Assert.IsTrue(asset.Selected);
        Assert.AreEqual(double.NaN, asset.Price);

        asset.Price = 50000;
        using var output = new MemoryStream();
        serializer.WriteObject(output, asset);
        Assert.IsFalse(Encoding.UTF8.GetString(output.ToArray()).Contains("rice"), "The price must not be stored.");
    }
}
