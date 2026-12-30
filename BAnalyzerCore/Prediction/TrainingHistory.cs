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

using BAnalyzerCore.Clients;
using BAnalyzerCore.DataStructures;
using static BAnalyzerCore.Cache.ProgressReportDelegates;

namespace BAnalyzerCore.Prediction;

/// <summary>
/// The candles a net is trained on, brought up to date before the training.
/// </summary>
/// <param name="Candles">The closed candles of the coin (at least one).</param>
/// <param name="AuxiliaryCandles">The closed candles of the auxiliary coin, "null" if there is none.</param>
/// <param name="Warning">Says which candles are used if they could not be brought up to date, otherwise "null".</param>
public sealed record TrainingHistory(IReadOnlyList<KLine> Candles, IReadOnlyList<KLine> AuxiliaryCandles,
    string Warning)
{
    /// <summary>
    /// Downloads what is missing in the history of the given coin and of its auxiliary coin (if any), and returns
    /// the candles. If the exchange does not answer, the stored ones are returned with a warning.
    /// Throws <see cref="InvalidOperationException"/> if there are none.
    /// </summary>
    /// <param name="store">The stored history.</param>
    /// <param name="client">Client of the exchange, "null" if the exchange is not available.</param>
    /// <param name="exchange">Name of the exchange.</param>
    /// <param name="symbol">The coin.</param>
    /// <param name="auxiliarySymbol">The auxiliary coin, "null" if there is none.</param>
    /// <param name="granularity">The granularity.</param>
    /// <param name="from">The earliest open time of the candles.</param>
    /// <param name="now">The current time; candles that close later are left out.</param>
    /// <param name="progress">Gets descriptions of the progress (can be "null").</param>
    /// <param name="cancellationToken">Cancels the download; what has been downloaded so far is kept.</param>
    public static async Task<TrainingHistory> LoadAsync(HistoryStore store, IClientCached client, string exchange,
        string symbol, string auxiliarySymbol, TimeGranularity granularity, DateTime from, DateTime now,
        IProgress<string> progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(store);
        var warnings = new List<string>();

        async Task<IReadOnlyList<KLine>> LoadCoinAsync(string coin)
        {
            progress?.Report($"bringing the history of {coin} up to date…");
            var (candles, problem) = await store.UpdateAndGetClosedKLinesAsync(client, exchange, coin, granularity,
                from, DateTime.MaxValue, now, DescribeDownload(coin, progress), cancellationToken).ConfigureAwait(false);
            problem = problem?.TrimEnd('.');

            if (candles.Count == 0)
                throw new InvalidOperationException(problem == null
                    ? $"{exchange} has no candles of {coin} in the selected period."
                    : $"There are no stored candles of {coin} in the selected period, and they could not be " +
                      $"downloaded: {problem}.");

            if (problem != null)
                warnings.Add($"⚠ The history of {coin} could not be brought up to date: {problem}. The " +
                             $"{candles.Count:N0} stored candles from {candles[0].OpenTime:yyyy-MM-dd HH:mm} to " +
                             $"{candles[^1].CloseTime:yyyy-MM-dd HH:mm} UTC are used.");

            return candles;
        }

        var main = await LoadCoinAsync(symbol).ConfigureAwait(false);
        var auxiliary = string.IsNullOrEmpty(auxiliarySymbol) ? null
            : await LoadCoinAsync(auxiliarySymbol).ConfigureAwait(false);

        return new TrainingHistory(main, auxiliary, warnings.Count > 0 ? string.Join(" ", warnings) : null);
    }

    /// <summary>
    /// Returns what describes the progress of a download of the given coin in words, "null" if nobody listens.
    /// </summary>
    public static CachingProgressReport DescribeDownload(string coin, IProgress<string> progress) =>
        progress == null ? null : (_, begin, end, bytes) => progress.Report(
            $"downloading {coin}: {bytes / KLine.SizeInBytes:N0} candles received; " +
            $"stored are {begin:yyyy-MM-dd HH:mm} – {end:yyyy-MM-dd HH:mm} UTC…");
}
