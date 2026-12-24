//Copyright (c) 2025 Denys Dragunov, dragunovdenis@gmail.com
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

using BAnalyzerCore;
using BAnalyzerCore.Clients;
using BAnalyzerCore.DataStructures;

namespace BAnalyzer.DataStructures;

/// <summary>
/// Enumerates all the supported crypto-exchanges.
/// </summary>
public enum ExchangeId
{
    None = 0,
    Binance = 1,
    ByBit = 2,
}

/// <summary>
/// General interface for a multi-exchange client.
/// </summary>
public interface IMultiExchange : IDisposable
{
    /// <summary>
    /// Returns instance of the client that corresponds to the given <paramref name="id"/>;
    /// </summary>
    IClientCached this[ExchangeId id] { get; }

    /// <summary>
    /// Collection of supported granularities.
    /// </summary>
    IReadOnlyList<TimeGranularity> Granularities { get; }

    /// <summary>
    /// Union of the exchange symbols of all the clients (except for the unavailable ones, see <see cref="Failures"/>).
    /// </summary>
    IReadOnlyList<string> Symbols { get; }

    /// <summary>
    /// Exchanges that were not available when the instance was created with the corresponding error messages.
    /// </summary>
    IReadOnlyDictionary<ExchangeId, string> Failures { get; }

    /// <summary>
    /// Returns IDs of all the supported exchanges.
    /// </summary>
    IReadOnlyList<ExchangeId> Exchanges { get; }
}

/// <summary>
/// Implementation of the corresponding interface.
/// </summary>
public class MultiExchange : IMultiExchange
{
    private readonly Dictionary<ExchangeId, IClientCached> _clients = new()
    {
        { ExchangeId.Binance, new ExchangeClient<ClientBinance>() },
        { ExchangeId.ByBit, new ExchangeClient<ClientByBit>() }
    };

    /// <inheritdoc/>
    public IReadOnlyList<TimeGranularity> Granularities { get; }

    /// <inheritdoc/>
    public IReadOnlyList<string> Symbols { get; }

    private readonly Dictionary<ExchangeId, string> _failures = new();

    /// <inheritdoc/>
    public IReadOnlyDictionary<ExchangeId, string> Failures => _failures;

    /// <inheritdoc/>
    public IReadOnlyList<ExchangeId> Exchanges { get; }

    /// <inheritdoc/>
    public IClientCached this[ExchangeId id] => _clients.ContainsKey(id) ? _clients[id] : null;

    /// <summary>
    /// Constructor. Throws an exception only if none of the exchanges is available.
    /// </summary>
    public MultiExchange()
    {
        Granularities = GetGranularities();
        Symbols = GetSymbols();
        Exchanges = _clients.Keys.ToArray();
    }

    /// <summary>
    /// Returns intersection of the granularity sets of all the exchange-clients.
    /// </summary>
    /// <returns></returns>
    private IReadOnlyList<TimeGranularity> GetGranularities()
    {
        HashSet<TimeGranularity> commonGranularities = null;

        foreach (var (_, c) in _clients)
        {
            if (commonGranularities == null)
                commonGranularities = [.. c.Granularities];
            else
                commonGranularities.IntersectWith(c.Granularities);
        }

        return commonGranularities!.OrderBy(x => x.Seconds).ToArray();
    }

    /// <summary>
    /// Returns union of all the symbols supported by the available exchange-clients
    /// and registers those that are not available.
    /// </summary>
    private IReadOnlyList<string> GetSymbols()
    {
        var results = Task.Run(async () => await Task.WhenAll(_clients.Select(async x =>
        {
            try
            {
                return (Id: x.Key, Symbols: await x.Value.GetSymbolsAsync(), Error: (Exception)null);
            }
            catch (Exception e)
            {
                return (Id: x.Key, Symbols: (IList<string>)[], Error: e);
            }
        }))).Result;

        foreach (var (id, _, error) in results)
            if (error != null)
                _failures[id] = error.Message;

        if (_failures.Count == _clients.Count)
            throw new InvalidOperationException("None of the exchanges is available: " +
                string.Join("; ", _failures.Select(x => $"{x.Key}: {x.Value}")));

        return results.SelectMany(x => x.Symbols).Distinct().Where(x => x.EndsWith("USDT")).ToArray();
    }

    /// <summary>
    /// Disposes the instance.
    /// </summary>
    public void Dispose()
    {
        foreach (var (_, c) in _clients)
            c.Dispose();
    }
}