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

namespace BAnalyzerCore.Prediction.Search;

/// <summary>
/// Candles of a hyper-parameter search split into walk-forward folds and a closed holdout
/// (see "docs/rnn-hyperparameter-search-design.md", §3).
/// All the candidates get exactly the same samples, whatever their depth and features are.
/// </summary>
public sealed class SearchData
{
    private readonly IReadOnlyList<KLine> _candles;
    private readonly IReadOnlyList<KLine> _auxiliaryCandles;
    private readonly int _volumeLookback;
    private readonly double _tieThreshold;
    private readonly (int[] Train, int[] Stop, int[] Score)[] _folds;
    private readonly (int[] Train, int[] Validation, int[] Holdout) _final;

    /// <summary>
    /// The candles available to the search, i.e. without those of the holdout.
    /// </summary>
    internal IReadOnlyList<KLine> SearchCandles { get; }

    /// <summary>Number of folds.</summary>
    public int FoldCount => _folds.Length;

    /// <summary>Number of scored samples of a fold.</summary>
    public int GetScoreCount(int fold) => _folds[fold].Score.Length;

    /// <summary>Open time of the first predicted candle of the holdout.</summary>
    public DateTime HoldoutBegin => _candles[_final.Holdout[0] + 1].OpenTime;

    /// <summary>Open time of the last predicted candle of the holdout.</summary>
    public DateTime HoldoutEnd => _candles[_final.Holdout[^1] + 1].OpenTime;

    /// <summary>
    /// Identifies the data the results of a search refer to.
    /// </summary>
    public string Signature { get; }

    /// <summary>
    /// Constructor.
    /// </summary>
    /// <param name="candles">Chronological series of closed candles.</param>
    /// <param name="auxiliaryCandles">Candles of the auxiliary coin (required iff the features include auxiliary ones).</param>
    /// <param name="search">The search the data is meant for.</param>
    public SearchData(IReadOnlyList<KLine> candles, IReadOnlyList<KLine> auxiliaryCandles,
        SearchState search)
    {
        ArgumentNullException.ThrowIfNull(candles);
        ArgumentNullException.ThrowIfNull(search);
        var options = search.Options;

        _candles = candles;
        _auxiliaryCandles = auxiliaryCandles;
        _volumeLookback = options.VolumeLookback;
        _tieThreshold = options.TieThreshold;

        // Refined candidates are not known yet, so the limits of the search space count.
        var baseline = search.Candidates[0];
        var extractors = (search.Space.FeatureSets ?? []).Append(baseline.Features).Distinct().Select(CreateExtractor).ToArray();
        var depth = Math.Max(search.Space.Depth?.Max ?? 0, baseline.Depth);
        var samples = DatasetBuilder.FindCommonSamples(candles, extractors, depth, auxiliaryCandles);
        var embargo = DatasetBuilder.GetEmbargo(depth, extractors[0]);

        var trainCount = (int)(samples.Length * options.TrainFraction);
        var searchCount = trainCount + (int)(samples.Length * options.ValidationFraction);
        var searchSamples = samples[..searchCount];
        _final = Separate(samples[..trainCount], samples[trainCount..searchCount], samples[searchCount..], embargo);
        _folds = Enumerable.Range(1, options.FoldCount).Select(i => CreateFold(searchSamples, i, options, embargo)).ToArray();

        // The last sample of the search predicts the last candle of the slice.
        SearchCandles = candles.Take(searchSamples[^1] + 2).ToArray();
        Signature = FormattableString.Invariant(
            $"{candles[0].OpenTime:s}..{candles[^1].OpenTime:s}, {candles.Count} candles, {samples.Length} samples, depth {depth}");
    }

    /// <summary>
    /// Returns the segments of the (1-based) fold <paramref name="number"/> of the given samples:
    /// the score segments of the folds are adjacent, and the last one ends where the samples end.
    /// </summary>
    private static (int[], int[], int[]) CreateFold(int[] samples, int number, SearchOptions options, int embargo)
    {
        var scoreCount = (int)(samples.Length * options.ScoreFraction);
        var stopCount = (int)(samples.Length * options.StopFraction);
        var scoreEnd = samples.Length - (options.FoldCount - number) * scoreCount;
        var scoreStart = scoreEnd - scoreCount;
        var stopStart = scoreStart - stopCount;
        return Separate(samples[..stopStart], samples[stopStart..scoreStart], samples[scoreStart..scoreEnd], embargo);
    }

    /// <summary>
    /// Applies the embargo to the given consecutive segments.
    /// </summary>
    private static (int[], int[], int[]) Separate(int[] first, int[] second, int[] third, int embargo)
    {
        var separatedSecond = DatasetBuilder.ApplyEmbargo(second, first, embargo);
        var separatedThird = DatasetBuilder.ApplyEmbargo(third, separatedSecond, embargo);

        if (first.Length == 0 || separatedSecond.Length == 0 || separatedThird.Length < SearchOptions.HoldoutBlockCount)
            throw new InvalidOperationException("Not enough data for a hyper-parameter search: extend the history or reduce the maximal depth.");

        return (first, separatedSecond, separatedThird);
    }

    private FeatureExtractor CreateExtractor(FeatureSet features) => new(features, _volumeLookback);

    /// <summary>
    /// Returns the dataset of the given candidate for the given fold: the validation segment controls the
    /// training, the test segment provides the score. The dataset contains no data of the holdout.
    /// </summary>
    public PredictionDataset BuildFold(Candidate candidate, int fold) => Build(SearchCandles, candidate, _folds[fold]);

    /// <summary>
    /// Returns the dataset of the given candidate for the final training; its test segment is the holdout.
    /// </summary>
    public PredictionDataset BuildFinal(Candidate candidate) => Build(_candles, candidate, _final);

    /// <summary>
    /// Returns the predictions of the given net on a segment of a dataset built by this class.
    /// </summary>
    internal RangeEvaluation Predict(Rnn net, PredictionDataset dataset, SegmentView segment) => new()
    {
        Candles = _candles,
        TargetIndices = Enumerable.Range(0, segment.Count).Select(i => segment.EndIndex(i) + 1).ToArray(),
        PUp = RnnTrainer.Predict(net, dataset, segment),
        Labels = segment.GetLabels(),
        NextReturns = segment.GetNextReturns(),
        LastReturns = segment.GetLastReturns(),
    };

    /// <summary>
    /// Creates a model from the result of the final training of the given candidate (see <see cref="BuildFinal"/>).
    /// </summary>
    public PredictorModel CreateModel(SearchTarget target, Candidate candidate, TrainingResult result, DateTime createdUtc)
    {
        var extractor = CreateExtractor(candidate.Features);
        var auxiliaryCandles = extractor.HasAuxiliary ? _auxiliaryCandles : null;
        var model = PredictorModel.Create(result, BuildFinal(candidate), extractor, candidate.Training, target.Exchange,
            target.Symbol, target.Granularity, createdUtc, extractor.HasAuxiliary ? target.AuxiliarySymbol : null);

        // The search uses only the candles that all the candidates can predict; the model itself may predict some more.
        SegmentInfo Recount(SegmentInfo segment) =>
            segment with { Count = ModelEvaluator.Evaluate(model, _candles, segment.Begin, segment.End, auxiliaryCandles).Count };

        var info = model.Info;
        return new PredictorModel(info with
        {
            Train = Recount(info.Train), Validation = Recount(info.Validation), Test = Recount(info.Test),
        }, model.Net);
    }

    private PredictionDataset Build(IReadOnlyList<KLine> candles, Candidate candidate, (int[], int[], int[]) segments)
    {
        var extractor = CreateExtractor(candidate.Features);
        return DatasetBuilder.Build(candles, extractor, new DatasetOptions(candidate.Depth, _tieThreshold),
            extractor.HasAuxiliary ? _auxiliaryCandles : null, segments.Item1, segments.Item2, segments.Item3);
    }
}
