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

using BAnalyzerCore.Clients;

namespace BAnalyzer.DataStructures;

/// <summary>
/// Prices of assets and what follows from them.
/// </summary>
public static class AssetPricing
{
    /// <summary>
    /// How long a price is waited for.
    /// </summary>
    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(3);

    /// <summary>
    /// Retrieves the current prices of the given exchange symbols; "NaN" for those that are not available.
    /// </summary>
    /// <param name="symbols">The symbols.</param>
    /// <param name="client">Client of the exchange; "null" if the exchange is not available.</param>
    /// <param name="timeout">How long a price is waited for, so that a request without an answer does not hold up
    /// the others; "null" for the default time.</param>
    public static async Task<IReadOnlyDictionary<string, double>> RetrieveAsync(IEnumerable<string> symbols,
        IClientCached client, TimeSpan? timeout = null)
    {
        var prices = await Task.WhenAll(symbols.Distinct().Select(async symbol => (Symbol: symbol,
            Price: client == null ? double.NaN : await RetrieveAsync(symbol, client, timeout ?? DefaultTimeout))));

        return prices.ToDictionary(x => x.Symbol, x => x.Price);
    }

    /// <summary>
    /// Retrieves the current price of the given exchange symbol; "NaN" if it is not available in time.
    /// </summary>
    private static async Task<double> RetrieveAsync(string symbol, IClientCached client, TimeSpan timeout)
    {
        try
        {
            return (await client.GetPriceAsync(symbol, 500).WaitAsync(timeout))?.Price ?? double.NaN;
        }
        catch (TimeoutException)
        {
            return double.NaN;
        }
    }

    /// <summary>
    /// Assigns the given prices to the given assets. Assets that have been added after the prices were requested
    /// stay as they are.
    /// </summary>
    public static void Apply(IReadOnlyDictionary<string, double> prices, IEnumerable<AssetRecord> assets)
    {
        foreach (var asset in assets)
            if (prices.TryGetValue(asset.Symbol, out var price))
                asset.Price = price;
    }

    /// <summary>
    /// Returns the total value and the total profit of the selected assets; "NaN" if a price is missing.
    /// </summary>
    public static (double Value, double Profit) GetTotals(IEnumerable<AssetRecord> assets)
    {
        var selected = assets.Where(x => x.Selected).ToArray();

        return (selected.Sum(x => x.CurrentValue), selected.Sum(x => x.CurrentProfit));
    }
}
