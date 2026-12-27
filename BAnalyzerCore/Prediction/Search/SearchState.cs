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

using System.Runtime.Serialization;
using BAnalyzerCore.DataStructures;

namespace BAnalyzerCore.Prediction.Search;

/// <summary>
/// The candles a hyper-parameter search is based on.
/// </summary>
/// <param name="Exchange">Name of the exchange.</param>
/// <param name="Symbol">Symbol of the predicted coin.</param>
/// <param name="AuxiliarySymbol">Symbol of the auxiliary coin ("null" if none).</param>
/// <param name="GranularityCode">Encoded (see <see cref="TimeGranularity.Encode"/>) granularity.</param>
/// <param name="FromUtc">Minimal open time of the candles.</param>
/// <param name="ToUtc">The candles that had not closed by this time are not used.</param>
/// <remarks>When a search starts, the period is narrowed to the cached candles, so that later downloads do not change its data.</remarks>
[DataContract(Namespace = PredictionConstants.DataContractNamespace)]
public sealed record SearchTarget([property: DataMember] string Exchange, [property: DataMember] string Symbol,
    [property: DataMember] string AuxiliarySymbol, [property: DataMember] string GranularityCode,
    [property: DataMember] DateTime FromUtc, [property: DataMember] DateTime ToUtc)
{
    /// <summary>The granularity.</summary>
    public TimeGranularity Granularity => TimeGranularity.Decode(GranularityCode);

    /// <summary>
    /// "True" if the other target is the same coin with the same granularity of the same exchange.
    /// </summary>
    public bool IsSameSeries(SearchTarget other) =>
        Exchange == other.Exchange && Symbol == other.Symbol && GranularityCode == other.GranularityCode;

    /// <summary>
    /// Returns the cached candles of the coin and of the auxiliary coin ("null" if there is none).
    /// </summary>
    public (IReadOnlyList<KLine> Candles, IReadOnlyList<KLine> AuxiliaryCandles) GetCandles(HistoryStore history)
    {
        ArgumentNullException.ThrowIfNull(history);

        IReadOnlyList<KLine> Get(string symbol) =>
            history.GetClosedKLines(Exchange, symbol, Granularity, FromUtc, DateTime.MaxValue, ToUtc);

        return (Get(Symbol), AuxiliarySymbol == null ? null : Get(AuxiliarySymbol));
    }

    /// <inheritdoc/>
    public override string ToString() =>
        $"{Symbol}{(AuxiliarySymbol == null ? "" : $" (+{AuxiliarySymbol})")} · {Granularity.Name} · {Exchange}";
}

/// <summary>
/// Options of a hyper-parameter search.
/// </summary>
[DataContract(Namespace = PredictionConstants.DataContractNamespace)]
public sealed record SearchOptions
{
    /// <summary>Number of equal blocks a score segment is divided into (see <see cref="PairedComparison"/>).</summary>
    public const int BlockCount = 10;

    /// <summary>Number of equal blocks the holdout is divided into.</summary>
    internal const int HoldoutBlockCount = 30;

    /// <summary>Number of candidates in the first round (including the current settings).</summary>
    [DataMember] public int CandidateCount { get; init; } = 36;

    /// <summary>Number of candidates that enter the second round.</summary>
    [DataMember] public int SecondRoundCount { get; init; } = 12;

    /// <summary>
    /// Number of new candidates created near the best ones after the second round; they are trained on all the folds.
    /// </summary>
    [DataMember] public int RefinementCount { get; init; } = 12;

    /// <summary>Number of candidates that enter the last round.</summary>
    [DataMember] public int FinalistCount { get; init; } = 4;

    /// <summary>Number of seeds each finalist is trained with.</summary>
    [DataMember] public int SeedCount { get; init; } = 3;

    /// <summary>Number of seeds the winner and the current settings are trained with for the final comparison.</summary>
    [DataMember] public int FinalSeedCount { get; init; } = 5;

    /// <summary>Number of walk-forward folds.</summary>
    [DataMember] public int FoldCount { get; init; } = 3;

    /// <summary>Share of the samples used by the final training (see <see cref="DatasetOptions.TrainFraction"/>).</summary>
    [DataMember] public double TrainFraction { get; init; } = 0.7;

    /// <summary>Share of the samples used by the final validation; the rest is the holdout.</summary>
    [DataMember] public double ValidationFraction { get; init; } = 0.15;

    /// <summary>Share of the samples of the search in the score segment of each fold.</summary>
    [DataMember] public double ScoreFraction { get; init; } = 0.12;

    /// <summary>Share of the samples of the search in the segment controlling the training of each fold.</summary>
    [DataMember] public double StopFraction { get; init; } = 0.10;

    /// <summary>See <see cref="DatasetOptions.TieThreshold"/>.</summary>
    [DataMember] public double TieThreshold { get; init; }

    /// <summary>See <see cref="FeatureExtractor.VolumeLookback"/>.</summary>
    [DataMember] public int VolumeLookback { get; init; } = 20;

    /// <summary>
    /// "True" if the probabilities are scored with the confidence corrected the way it is done live
    /// (see <see cref="ConfidenceCorrection"/>), "false" if the raw ones are scored.
    /// </summary>
    [DataMember] public bool ScoreCorrected { get; init; } = true;

    /// <summary>Seed of the generator of the candidates.</summary>
    [DataMember] public int Seed { get; init; } = 1;

    /// <summary>A coarse search for a first impression.</summary>
    public static SearchOptions Quick { get; } = new()
    {
        CandidateCount = 16, SecondRoundCount = 6, RefinementCount = 6, FinalistCount = 3, SeedCount = 2, FinalSeedCount = 3,
    };

    /// <summary>A search with the default options.</summary>
    public static SearchOptions Normal { get; } = new();

    /// <summary>A search that tries many candidates and examines the best ones carefully.</summary>
    public static SearchOptions Thorough { get; } = new()
    {
        CandidateCount = 150, SecondRoundCount = 45, RefinementCount = 60, FinalistCount = 10, SeedCount = 5, FinalSeedCount = 10, FoldCount = 4,
    };

    /// <summary>
    /// Throws an exception if the options are inconsistent.
    /// </summary>
    public void Validate()
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(FinalistCount, 1, nameof(FinalistCount));
        ArgumentOutOfRangeException.ThrowIfLessThan(SecondRoundCount, FinalistCount, nameof(SecondRoundCount));
        ArgumentOutOfRangeException.ThrowIfLessThan(CandidateCount, SecondRoundCount, nameof(CandidateCount));
        ArgumentOutOfRangeException.ThrowIfNegative(RefinementCount, nameof(RefinementCount));
        ArgumentOutOfRangeException.ThrowIfLessThan(SeedCount, 1, nameof(SeedCount));
        ArgumentOutOfRangeException.ThrowIfLessThan(FinalSeedCount, 2, nameof(FinalSeedCount));
        ArgumentOutOfRangeException.ThrowIfLessThan(FoldCount, 1, nameof(FoldCount));
        new DatasetOptions(1, TieThreshold, TrainFraction, ValidationFraction).Validate();

        if (!(ScoreFraction > 0 && StopFraction > 0 && FoldCount * ScoreFraction + StopFraction < 1))
            throw new ArgumentOutOfRangeException(nameof(ScoreFraction), "The folds must leave room for training");
    }

    /// <summary>
    /// Returns options for training with the seed of the given index. The seeds are far from each other,
    /// because <see cref="RnnTrainer"/> also uses the values that follow the seed.
    /// </summary>
    internal static TrainingOptions WithSeed(TrainingOptions options, int seedIndex) =>
        options with { Seed = unchecked(options.Seed + 100_003 * seedIndex) };
}

/// <summary>
/// Result of training a candidate on a fold.
/// </summary>
[DataContract(Namespace = PredictionConstants.DataContractNamespace)]
public sealed record TrialResult
{
    /// <summary>Index of the candidate.</summary>
    [DataMember] public int Candidate { get; init; }

    /// <summary>Index of the fold.</summary>
    [DataMember] public int Fold { get; init; }

    /// <summary>Index of the seed.</summary>
    [DataMember] public int SeedIndex { get; init; }

    /// <summary>
    /// Log-loss skill on each of the equal blocks of the score segment with respect to the baseline of the
    /// whole segment ("null" if the training has diverged).
    /// </summary>
    [DataMember] public double[] BlockSkills { get; init; }

    /// <summary>Log-loss skill of the uncorrected probabilities on the score segment (for information).</summary>
    [DataMember] public double RawSkill { get; init; }

    /// <summary>Accuracy on the score segment (for information).</summary>
    [DataMember] public double Accuracy { get; init; }

    /// <summary>Best epoch.</summary>
    [DataMember] public int BestEpoch { get; init; }

    /// <summary>Duration of the training in seconds.</summary>
    [DataMember] public double Seconds { get; init; }

    /// <summary>Log-loss skill on the score segment.</summary>
    public double Skill => BlockSkills?.Average() ?? double.NegativeInfinity;
}

/// <summary>
/// Outcome of a hyper-parameter search.
/// </summary>
public enum SearchVerdict
{
    /// <summary>The found hyper-parameters are better than the current ones.</summary>
    Better,

    /// <summary>There is no reliable difference.</summary>
    NoReliableImprovement,

    /// <summary>The found hyper-parameters are worse than the current ones.</summary>
    Worse,
}

/// <summary>
/// Result of a net on the holdout.
/// </summary>
[DataContract(Namespace = PredictionConstants.DataContractNamespace)]
public sealed record HoldoutResult
{
    /// <summary>Log-loss skill of the scored probabilities (see <see cref="SearchOptions.ScoreCorrected"/>).</summary>
    [DataMember] public double Skill { get; init; }

    /// <summary>Log-loss skill of the uncorrected probabilities.</summary>
    [DataMember] public double RawSkill { get; init; }

    /// <summary>Accuracy.</summary>
    [DataMember] public double Accuracy { get; init; }

    /// <summary>Area under the ROC curve.</summary>
    [DataMember] public double Auc { get; init; }

    /// <summary>Total log-return of the informational long/short backtest on the uncorrected probabilities.</summary>
    [DataMember] public double BacktestReturn { get; init; }

    /// <summary>Number of trades of that backtest.</summary>
    [DataMember] public int BacktestTrades { get; init; }

    /// <summary>Number of trades of the same backtest on the scored probabilities.</summary>
    [DataMember] public int ScoredBacktestTrades { get; init; }

    /// <summary>Total log-return of the same backtest on the scored probabilities.</summary>
    [DataMember] public double ScoredBacktestReturn { get; init; }
}

/// <summary>
/// Comparison of the winner with the current settings on the holdout.
/// </summary>
[DataContract(Namespace = PredictionConstants.DataContractNamespace)]
public sealed record FinalComparison
{
    /// <summary>Index of the winner (0 means the current settings).</summary>
    [DataMember] public int Winner { get; init; }

    /// <summary>Open time of the first predicted candle of the holdout.</summary>
    [DataMember] public DateTime HoldoutBegin { get; init; }

    /// <summary>Open time of the last predicted candle of the holdout.</summary>
    [DataMember] public DateTime HoldoutEnd { get; init; }

    /// <summary>Results of the winner, one per seed.</summary>
    [DataMember] public HoldoutResult[] WinnerResults { get; init; }

    /// <summary>Results of the current settings, one per seed.</summary>
    [DataMember] public HoldoutResult[] BaselineResults { get; init; }

    /// <summary>Difference of the skills (positive if the winner is better).</summary>
    [DataMember] public double Difference { get; init; }

    /// <summary>Standard error of <see cref="Difference"/>.</summary>
    [DataMember] public double StandardError { get; init; }

    /// <summary>Lower bound of the (approximately) 95 % confidence interval of the difference.</summary>
    public double Lower => Difference - 2 * StandardError;

    /// <summary>Upper bound of the (approximately) 95 % confidence interval of the difference.</summary>
    public double Upper => Difference + 2 * StandardError;

    /// <summary>Verdict.</summary>
    public SearchVerdict Verdict => Winner == 0 ? SearchVerdict.NoReliableImprovement
        : Lower > 0 ? SearchVerdict.Better
        : Upper < 0 ? SearchVerdict.Worse : SearchVerdict.NoReliableImprovement;
}

/// <summary>
/// Everything needed to continue an interrupted search or to show its results.
/// </summary>
[DataContract(Namespace = PredictionConstants.DataContractNamespace)]
public sealed class SearchState
{
    /// <summary>Unique identifier.</summary>
    [DataMember] public Guid Id { get; private set; } = Guid.NewGuid();

    /// <summary>Time of creation.</summary>
    [DataMember] public DateTime CreatedUtc { get; private set; } = DateTime.UtcNow;

    /// <summary>The candles the search is based on.</summary>
    [DataMember] public SearchTarget Target { get; private set; }

    /// <summary>The searched space.</summary>
    [DataMember] public SearchSpace Space { get; private set; }

    /// <summary>Options.</summary>
    [DataMember] public SearchOptions Options { get; private set; }

    /// <summary>
    /// Candidates; the first one is the current settings, those from <see cref="InitialCandidateCount"/> on are refined ones.
    /// </summary>
    [DataMember] public Candidate[] Candidates { get; private set; }

    /// <summary>Number of the candidates of the first round.</summary>
    [DataMember] public int InitialCandidateCount { get; private set; }

    /// <summary>"True" if the refined candidates have been created (or are not wanted).</summary>
    [DataMember] public bool IsRefined { get; private set; }

    /// <summary>See <see cref="SearchData.Signature"/> ("null" until the search is started).</summary>
    [DataMember] public string DataSignature { get; internal set; }

    /// <summary>"True" if the results were obtained with the single precision native library.</summary>
    [DataMember] public bool NativeSinglePrecision { get; private set; } = Rnn.IsNativeSinglePrecision;

    /// <summary>Results of the completed trainings (in no particular order).</summary>
    [DataMember] public List<TrialResult> Trials { get; private set; } = [];

    /// <summary>The final comparison or "null" if it has not been made.</summary>
    [DataMember] public FinalComparison Final { get; internal set; }

    /// <summary>
    /// Constructor.
    /// </summary>
    public SearchState(SearchTarget target, Candidate baseline, SearchSpace space, SearchOptions options)
    {
        ArgumentNullException.ThrowIfNull(space);
        ArgumentNullException.ThrowIfNull(options);
        options.Validate();
        Target = target;
        Space = space;
        Options = options;
        Candidates = space.Generate(baseline, options.CandidateCount, options.Seed).ToArray();
        InitialCandidateCount = Candidates.Length;
        IsRefined = options.RefinementCount == 0;
    }

    /// <summary>
    /// Narrows the period of the candles to the given one; does nothing if the search has already been started.
    /// </summary>
    internal void FixPeriod(DateTime fromUtc, DateTime toUtc)
    {
        if (DataSignature == null)
            Target = Target with { FromUtc = fromUtc, ToUtc = toUtc };
    }

    /// <summary>
    /// Adds candidates that are close to the given ones (once).
    /// </summary>
    internal void Refine(IEnumerable<int> parents)
    {
        if (IsRefined)
            return;

        // The seed differs from that of the initial candidates, otherwise the same random numbers would be used again.
        Candidates = [.. Candidates, .. Space.Refine(parents.Select(x => Candidates[x]).ToArray(), Candidates,
            Options.RefinementCount, unchecked(Options.Seed + 7919))];
        IsRefined = true;
    }
}
