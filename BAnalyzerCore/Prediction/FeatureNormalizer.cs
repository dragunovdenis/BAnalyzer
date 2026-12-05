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

namespace BAnalyzerCore.Prediction;

/// <summary>
/// Per-feature z-score normalization followed by clipping.
/// </summary>
[DataContract(Namespace = PredictionConstants.DataContractNamespace)]
public sealed class FeatureNormalizer
{
    /// <summary>
    /// Standard deviations below this value are considered to be zero.
    /// </summary>
    private const double MinStd = 1e-12;

    /// <summary>
    /// Means of the features.
    /// </summary>
    [DataMember]
    public double[] Mean { get; private set; }

    /// <summary>
    /// Standard deviations of the features.
    /// </summary>
    [DataMember]
    public double[] Std { get; private set; }

    /// <summary>
    /// Normalized values are clipped to [-Clip, Clip].
    /// </summary>
    [DataMember]
    public double Clip { get; private set; }

    /// <summary>
    /// Number of features.
    /// </summary>
    public int FeatureCount => Mean.Length;

    /// <summary>
    /// Constructor.
    /// </summary>
    public FeatureNormalizer(double[] mean, double[] std, double clip)
    {
        ArgumentNullException.ThrowIfNull(mean);
        ArgumentNullException.ThrowIfNull(std);

        if (mean.Length != std.Length || mean.Length == 0)
            throw new ArgumentException("Inconsistent or empty statistics");

        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(clip);

        Mean = mean.ToArray();
        Std = std.Select(x => x < MinStd ? 1.0 : x).ToArray();
        Clip = clip;
    }

    /// <summary>
    /// Returns a normalizer fitted to the rows of the given row-major <paramref name="features"/> matrix
    /// with the given indices <paramref name="rowIds"/>.
    /// </summary>
    public static FeatureNormalizer Fit(ReadOnlySpan<double> features, int featureCount,
        IEnumerable<int> rowIds, double clip = 5.0)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(featureCount);
        ArgumentNullException.ThrowIfNull(rowIds);

        var sum = new double[featureCount];
        var sumOfSquares = new double[featureCount];
        var count = 0;

        foreach (var rowId in rowIds)
        {
            var row = features.Slice(rowId * featureCount, featureCount);

            for (var i = 0; i < featureCount; i++)
            {
                sum[i] += row[i];
                sumOfSquares[i] += row[i] * row[i];
            }

            count++;
        }

        if (count == 0)
            throw new ArgumentException("No rows to fit the normalizer to", nameof(rowIds));

        var mean = sum.Select(x => x / count).ToArray();
        var std = new double[featureCount];

        for (var i = 0; i < featureCount; i++)
            std[i] = Math.Sqrt(Math.Max(0, sumOfSquares[i] / count - mean[i] * mean[i]));

        return new FeatureNormalizer(mean, std, clip);
    }

    /// <summary>
    /// Normalizes the given row-major matrix of features in place.
    /// </summary>
    public void Apply(Span<double> features)
    {
        if (features.Length % FeatureCount != 0)
            throw new ArgumentException("Inconsistent size of the feature matrix", nameof(features));

        for (var i = 0; i < features.Length; i++)
        {
            var featureId = i % FeatureCount;
            features[i] = Math.Clamp((features[i] - Mean[featureId]) / Std[featureId], -Clip, Clip);
        }
    }
}
