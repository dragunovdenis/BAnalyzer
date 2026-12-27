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

namespace BAnalyzerCore.Prediction.Search;

/// <summary>
/// Inclusive range of integers searched on the logarithmic scale.
/// </summary>
[DataContract(Namespace = PredictionConstants.DataContractNamespace)]
public sealed record IntRange([property: DataMember] int Min, [property: DataMember] int Max)
{
    /// <summary>
    /// Returns a random element of the range.
    /// </summary>
    internal int Sample(Random random) =>
        Math.Clamp((int)Math.Round(new RealRange(Min, Max).Sample(random)), Min, Max);
}

/// <summary>
/// Inclusive range of positive numbers searched on the logarithmic scale.
/// </summary>
[DataContract(Namespace = PredictionConstants.DataContractNamespace)]
public sealed record RealRange([property: DataMember] double Min, [property: DataMember] double Max)
{
    /// <summary>
    /// Returns a random element of the range.
    /// </summary>
    internal double Sample(Random random) => Min * Math.Pow(Max / Min, random.NextDouble());

    /// <summary>
    /// Throws an exception if the range is inconsistent.
    /// </summary>
    internal void Validate(string name)
    {
        if (!(Min > 0 && Max >= Min && double.IsFinite(Max)))
            throw new ArgumentException($"{name}: the range must be positive and ordered", name);
    }
}

/// <summary>
/// Hyper-parameters to search. A parameter whose range is "null" keeps its current value.
/// </summary>
[DataContract(Namespace = PredictionConstants.DataContractNamespace)]
public sealed record SearchSpace
{
    /// <summary>Probability of trying no L2 regularization at all.</summary>
    private const double ZeroL2Probability = 0.25;

    /// <summary>Range of depths.</summary>
    [DataMember] public IntRange Depth { get; init; } = new(4, 48);

    /// <summary>Range of the sizes of the hidden layers.</summary>
    [DataMember] public IntRange LayerSize { get; init; } = new(2, 32);

    /// <summary>Maximal number of hidden layers (relevant only if <see cref="LayerSize"/> is searched).</summary>
    [DataMember] public int MaxLayers { get; init; } = 1;

    /// <summary>Range of learning rates.</summary>
    [DataMember] public RealRange LearningRate { get; init; } = new(0.01, 0.5);

    /// <summary>Batch sizes to choose from.</summary>
    [DataMember] public int[] BatchSizes { get; init; } = [32, 64, 128];

    /// <summary>
    /// Range of non-zero L2 regularization factors; zero is tried as well. A range of a single value (0 is allowed)
    /// fixes the factor.
    /// </summary>
    [DataMember] public RealRange L2 { get; init; } = new(1e-5, 1e-2);

    /// <summary>Feature sets to choose from.</summary>
    [DataMember] public FeatureSet[] FeatureSets { get; init; }

    /// <summary>
    /// Throws an exception if the search space is inconsistent.
    /// </summary>
    public void Validate()
    {
        (Depth is { } d ? new RealRange(d.Min, d.Max) : null)?.Validate(nameof(Depth));
        (LayerSize is { } s ? new RealRange(s.Min, s.Max) : null)?.Validate(nameof(LayerSize));
        LearningRate?.Validate(nameof(LearningRate));

        if (L2 is not { Min: 0, Max: 0 })
            L2?.Validate(nameof(L2));

        ArgumentOutOfRangeException.ThrowIfLessThan(MaxLayers, 1, nameof(MaxLayers));

        if (BatchSizes != null && (BatchSizes.Length == 0 || BatchSizes.Any(x => x < 1)))
            throw new ArgumentException("At least one positive batch size is required", nameof(BatchSizes));

        if (FeatureSets is { Length: 0 })
            throw new ArgumentException("At least one feature set is required", nameof(FeatureSets));
    }

    /// <summary>
    /// Returns <paramref name="count"/> different candidates; the first one is <paramref name="baseline"/>, the
    /// others are random. The candidates depend only on the arguments, and a greater count only adds new ones.
    /// Returns fewer candidates if the search space does not contain enough of them.
    /// </summary>
    public IReadOnlyList<Candidate> Generate(Candidate baseline, int count, int seed)
    {
        ArgumentNullException.ThrowIfNull(baseline);
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        Validate();
        baseline.Validate();

        var random = new Random(seed);
        var result = new List<Candidate> { baseline };
        var known = new HashSet<string> { baseline.ToString() };

        // The number of attempts is limited, because the space can be finite and small.
        for (var attempt = 0; attempt < 100 * count && result.Count < count; attempt++)
        {
            var candidate = Sample(baseline, random);

            if (known.Add(candidate.ToString()))
                result.Add(candidate);
        }

        return result;
    }

    /// <summary>
    /// Returns up to <paramref name="count"/> new candidates that are close to the given good ones and stay within the
    /// ranges. The result depends only on the arguments.
    /// </summary>
    internal IReadOnlyList<Candidate> Refine(IReadOnlyList<Candidate> parents, IEnumerable<Candidate> known, int count, int seed)
    {
        var random = new Random(seed);
        var knownNames = known.Select(x => x.ToString()).ToHashSet();
        var result = new List<Candidate>();

        for (var attempt = 0; attempt < 100 * count && result.Count < count; attempt++)
        {
            var candidate = Vary(parents[random.Next(parents.Count)], random);

            if (knownNames.Add(candidate.ToString()))
                result.Add(candidate);
        }

        return result;
    }

    /// <summary>
    /// Returns a random neighbour of the given candidate.
    /// </summary>
    private Candidate Vary(Candidate parent, Random random)
    {
        const double switchProbability = 0.25;
        var training = parent.Training;

        double Shift(double value, double octaves, double min, double max) =>
            Math.Clamp(value * Math.Pow(2, octaves * (2 * random.NextDouble() - 1)), min, max);

        int ShiftInt(int value, IntRange range) => (int)Math.Round(Shift(value, 0.7, range.Min, range.Max));

        if (LayerSize != null)
        {
            var layers = training.HiddenLayers.Take(MaxLayers).Select(x => ShiftInt(x, LayerSize)).ToList();

            if (MaxLayers > 1 && random.NextDouble() < switchProbability)
            {
                if (layers.Count > 1)
                    layers.RemoveAt(layers.Count - 1);
                else
                    layers.Add(LayerSize.Sample(random));
            }

            training = training with { HiddenLayers = layers.ToArray() };
        }

        if (LearningRate != null)
            training = training with { LearningRate = Round(Shift(training.LearningRate, 1, LearningRate.Min, LearningRate.Max), LearningRate) };

        if (BatchSizes != null && (random.NextDouble() < switchProbability || !BatchSizes.Contains(training.BatchSize)))
            training = training with { BatchSize = BatchSizes[random.Next(BatchSizes.Length)] };

        if (L2 != null)
            training = training with
            {
                L2 = random.NextDouble() < switchProbability || L2.Min == L2.Max ? SampleL2(random)
                    : training.L2 > 0 ? Round(Shift(training.L2, 1.5, L2.Min, L2.Max), L2) : 0
            };

        return new Candidate(Depth != null ? ShiftInt(parent.Depth, Depth) : parent.Depth,
            FeatureSets != null && random.NextDouble() < switchProbability ? FeatureSets[random.Next(FeatureSets.Length)] : parent.Features,
            training);
    }

    private double SampleL2(Random random) => L2.Min == L2.Max ? L2.Min
        : random.NextDouble() < ZeroL2Probability ? 0 : Round(L2.Sample(random), L2);

    /// <summary>
    /// Returns a random candidate.
    /// </summary>
    private Candidate Sample(Candidate baseline, Random random)
    {
        var training = baseline.Training;

        if (LayerSize != null)
            training = training with
            {
                HiddenLayers = Enumerable.Range(0, random.Next(MaxLayers) + 1).Select(_ => LayerSize.Sample(random)).ToArray()
            };

        if (LearningRate != null)
            training = training with { LearningRate = Round(LearningRate.Sample(random), LearningRate) };

        if (BatchSizes != null)
            training = training with { BatchSize = BatchSizes[random.Next(BatchSizes.Length)] };

        if (L2 != null)
            training = training with { L2 = SampleL2(random) };

        return new Candidate(Depth?.Sample(random) ?? baseline.Depth,
            FeatureSets != null ? FeatureSets[random.Next(FeatureSets.Length)] : baseline.Features, training);
    }

    /// <summary>
    /// Rounds the given positive number to two significant digits, so that it is easy to read and to type,
    /// but does not leave the given range.
    /// </summary>
    private static double Round(double value, RealRange range)
    {
        var digits = 1 - (int)Math.Floor(Math.Log10(value));
        return Math.Clamp(Math.Round(value, Math.Clamp(digits, 0, 15)), range.Min, range.Max);
    }
}

/// <summary>
/// A set of hyper-parameters.
/// </summary>
/// <param name="Depth">Number of candles in a sample.</param>
/// <param name="Features">Features of a candle.</param>
/// <param name="Training">Options of the net and of its training.</param>
[DataContract(Namespace = PredictionConstants.DataContractNamespace)]
public sealed record Candidate([property: DataMember] int Depth, [property: DataMember] FeatureSet Features,
    [property: DataMember] TrainingOptions Training)
{
    /// <summary>
    /// Number of trainable parameters of the net (all the layers, including the output one, are recurrent).
    /// </summary>
    public int WeightCount
    {
        get
        {
            var input = new FeatureExtractor(Features).FeatureCount;
            var result = 0;

            foreach (var size in Training.HiddenLayers.Append(1))
            {
                result += size * (input + size + 1);
                input = size;
            }

            return result;
        }
    }

    /// <summary>
    /// Throws an exception if the hyper-parameters are inconsistent.
    /// </summary>
    public void Validate()
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(Depth, 1, nameof(Depth));
        ArgumentNullException.ThrowIfNull(Training, nameof(Training));
        Training.Validate();
    }

    /// <summary>
    /// Description of the hyper-parameters that can be searched.
    /// </summary>
    public override string ToString() => FormattableString.Invariant(
        $"depth {Depth}, layers {string.Join(",", Training.HiddenLayers)}, rate {Training.LearningRate}, batch {Training.BatchSize}, L2 {Training.L2}, features {Features}");
}
