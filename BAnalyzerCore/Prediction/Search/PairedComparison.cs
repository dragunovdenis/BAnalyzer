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

namespace BAnalyzerCore.Prediction.Search;

/// <summary>
/// Mean difference of two paired series together with its standard error.
/// </summary>
/// <param name="Difference">Mean difference (first minus second).</param>
/// <param name="StandardError">Standard error of the difference.</param>
public readonly record struct PairedComparison(double Difference, double StandardError)
{
    /// <summary>
    /// Compares two nets (or sets of hyper-parameters) by their skills on the same blocks of candles. Neighbouring
    /// candles are not independent, but long blocks of them nearly are. The luck of the training seeds is not
    /// visible in the differences of the blocks, so its variance is added separately.
    /// </summary>
    /// <param name="first">Block skills of the first one averaged over the seeds.</param>
    /// <param name="second">Block skills of the second one averaged over the seeds.</param>
    /// <param name="seedVariance">Variance of the difference caused by the seeds.</param>
    public static PairedComparison Create(IReadOnlyList<double> first, IReadOnlyList<double> second, double seedVariance)
    {
        ArgumentNullException.ThrowIfNull(first);
        ArgumentNullException.ThrowIfNull(second);

        if (first.Count != second.Count || first.Count < 2)
            throw new ArgumentException("At least two pairs of blocks are required");

        var differences = first.Zip(second, (x, y) => x - y).ToArray();
        return new PairedComparison(differences.Average(),
            Math.Sqrt(Variance(differences) / differences.Length + seedVariance));
    }

    /// <summary>
    /// Returns the unbiased variance of the given values (zero if there are fewer than two of them).
    /// </summary>
    public static double Variance(IReadOnlyCollection<double> values)
    {
        if (values.Count < 2)
            return 0;

        var mean = values.Average();
        return values.Sum(x => (x - mean) * (x - mean)) / (values.Count - 1);
    }

    /// <summary>
    /// Returns the means of <paramref name="count"/> consecutive blocks of (almost) equal size.
    /// </summary>
    public static double[] BlockMeans(IReadOnlyList<double> values, int count)
    {
        ArgumentNullException.ThrowIfNull(values);

        if (count < 1 || values.Count < count)
            throw new ArgumentException("Not enough values", nameof(values));

        var result = new double[count];

        for (var block = 0; block < count; block++)
        {
            var begin = (int)((long)values.Count * block / count);
            var end = (int)((long)values.Count * (block + 1) / count);

            for (var i = begin; i < end; i++)
                result[block] += values[i] / (end - begin);
        }

        return result;
    }
}
