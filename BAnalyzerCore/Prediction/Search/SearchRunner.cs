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

namespace BAnalyzerCore.Prediction.Search;

/// <summary>
/// Runs a whole search: from the cached candles to the model of the winner.
/// </summary>
public static class SearchRunner
{
    /// <summary>
    /// Downloads what is missing in the history the given search is based on, unless it has already been started.
    /// Returns a warning if the exchange does not answer and the search has to do with the stored candles, otherwise
    /// "null". Throws <see cref="InvalidOperationException"/> if there are none.
    /// </summary>
    /// <param name="state">The search.</param>
    /// <param name="history">The stored history.</param>
    /// <param name="client">Client of the exchange of the search, "null" if the exchange is not available.</param>
    /// <param name="progress">Gets descriptions of the progress (can be "null").</param>
    /// <param name="cancellationToken">Cancels the download; what has been downloaded so far is kept.</param>
    public static async Task<string> UpdateHistoryAsync(SearchState state, HistoryStore history, IClientCached client,
        IProgress<string> progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(state);

        if (state.DataSignature != null)
            return null;

        var target = state.Target;
        var loaded = await TrainingHistory.LoadAsync(history, client, target.Exchange, target.Symbol,
            target.AuxiliarySymbol, target.Granularity, target.FromUtc, target.ToUtc, progress, cancellationToken)
            .ConfigureAwait(false);

        // Without an update the last stored candle is not reliable, so the search must not find it in the store.
        var end = loaded.Candles[^1].CloseTime;
        var auxiliaryEnd = loaded.AuxiliaryCandles?[^1].CloseTime ?? end;
        state.FixPeriod(target.FromUtc, (end < auxiliaryEnd ? end : auxiliaryEnd).AddTicks(1));
        return loaded.Warning;
    }

    /// <summary>
    /// Returns the data of the given search built from the cached candles.
    /// Throws <see cref="InvalidOperationException"/> if there are not enough of them.
    /// </summary>
    public static SearchData CreateData(SearchState state, HistoryStore history) => CreateData(state, x => x.GetCandles(history));

    /// <summary>
    /// Returns the data of the given search built from the given candles.
    /// </summary>
    internal static SearchData CreateData(SearchState state,
        Func<SearchTarget, (IReadOnlyList<KLine> Candles, IReadOnlyList<KLine> AuxiliaryCandles)> getCandles)
    {
        ArgumentNullException.ThrowIfNull(state);
        var (candles, auxiliaryCandles) = GetCandles();

        if (state.DataSignature == null)
        {
            // Candles that are downloaded later must not change the data, otherwise the search could not be continued.
            var auxiliary = auxiliaryCandles ?? candles;
            state.FixPeriod(Max(candles[0].OpenTime, auxiliary[0].OpenTime), Min(candles[^1].CloseTime, auxiliary[^1].CloseTime).AddTicks(1));
            (candles, auxiliaryCandles) = GetCandles();
        }

        return new SearchData(candles, auxiliaryCandles, state);

        (IReadOnlyList<KLine> Candles, IReadOnlyList<KLine> AuxiliaryCandles) GetCandles()
        {
            var result = getCandles(state.Target);
            return result.Candles.Count > 0 && result.AuxiliaryCandles is not { Count: 0 } ? result
                : throw new InvalidOperationException($"{state.Target}: nothing is cached; download the history first.");
        }

        static DateTime Min(DateTime a, DateTime b) => a < b ? a : b;
        static DateTime Max(DateTime a, DateTime b) => a > b ? a : b;
    }

    /// <summary>
    /// Runs (or continues) the given search including the comparison on the holdout and returns the model of the
    /// winner ("null" if cancelled). The search is stored after each training.
    /// </summary>
    public static PredictorModel Run(SearchState state, SearchData data, SearchStore store, int threadCount,
        IProgress<SearchProgress> progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(store);

        if (!HyperParameterSearch.Run(state, data, threadCount, store.Save, progress, cancellationToken))
            return null;

        var nets = HyperParameterSearch.CompareOnHoldout(state, data, threadCount, store.Save, progress, cancellationToken);

        if (nets == null)
            return null;

        // The net is chosen by the validation period: choosing it by the holdout would make its result there too good.
        var seedIndex = Enumerable.Range(0, nets.Count).MinBy(i => nets[i].ValidationReport.LogLoss);
        var candidate = state.Candidates[state.Final.Winner];
        var model = data.CreateModel(state.Target, candidate with { Training = SearchOptions.WithSeed(candidate.Training, seedIndex) },
            nets[seedIndex], DateTime.UtcNow);
        model.SetNote($"Hyper-parameter search of {state.CreatedUtc:yyyy-MM-dd HH:mm} UTC");
        return model;
    }
}
