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

using BAnalyzerCore.Optimization;

namespace BAnalyzerCoreTest;

/// <summary>
/// Tests of <see cref="NelderMead"/>.
/// </summary>
[TestClass]
public class NelderMeadTest
{
    /// <summary>
    /// A function to minimize together with where and how the minimization starts.
    /// </summary>
    private sealed record Case(Func<IReadOnlyList<double>, double> Function, double[] Start, double EdgeLength,
        bool IsRegular, double[] Lower, double[] Upper, double MinSimplexSize, double Rho = 1, double Chi = 2,
        double Gamma = 0.5, double Sigma = 0.5);

    /// <summary>
    /// The lowest allowed values of the bounded cases.
    /// </summary>
    private static readonly double[] Zeros = [0, 0, 0];

    /// <summary>
    /// The highest allowed values of the bounded cases.
    /// </summary>
    private static readonly double[] Ones = [1, 1, 1];

    /// <summary>
    /// The function of Rosenbrock: a curved valley with the minimum 0 where all the variables are 1.
    /// </summary>
    private static double Rosenbrock(IReadOnlyList<double> x)
    {
        var result = 0.0;

        for (var i = 0; i + 1 < x.Count; i++)
        {
            var (a, b) = (1 - x[i], x[i + 1] - x[i] * x[i]);
            result += a * a + 100 * b * b;
        }

        return result;
    }

    /// <summary>
    /// A bowl with the minimum 0 where the variables are 1, 2, 3 and so on.
    /// </summary>
    private static double Bowl(IReadOnlyList<double> x)
    {
        var result = 0.0;

        for (var i = 0; i < x.Count; i++)
        {
            var d = x[i] - (i + 1);
            result += d * d;
        }

        return result;
    }

    /// <summary>
    /// A bowl whose minimum, where all the variables are 2, lies outside of the bounds of the case.
    /// </summary>
    private static double OutsideBowl(IReadOnlyList<double> x)
    {
        var result = 0.0;

        for (var i = 0; i < x.Count; i++)
        {
            var d = x[i] - 2;
            result += (i + 1) * d * d;
        }

        return result;
    }

    /// <summary>
    /// A function that is flat between the tenths of its variables.
    /// </summary>
    private static double Steps(IReadOnlyList<double> x)
    {
        var (a, b) = (Math.Floor(10 * x[0]) - 2, Math.Floor(10 * x[1]) - 7);
        return a * a + b * b;
    }

    /// <summary>
    /// A bowl with steps, for the case with other coefficients than the usual ones: every kind of step
    /// meets equal values on it.
    /// </summary>
    private static double SteppedBowl(IReadOnlyList<double> x)
    {
        var (a, b, c) = (x[0] - 0.5, x[1] - 1, x[2] - 0);
        return Math.Floor(4 * (1 * a * a + 2 * b * b + 0.5 * c * c));
    }

    /// <summary>
    /// The cases the original was run on (see <see cref="MakesTheStepsOfTheOriginal"/>).
    /// </summary>
    private static Case GetCase(string name) => name switch
    {
        "rosenbrock2" => new(Rosenbrock, [-1.2, 1.0], 1, true, null, null, 1e-6),
        "bowl5" => new(Bowl, [0, 0, 0, 0, 0], 1, false, null, null, 1e-6),
        "bounded3" => new(OutsideBowl, [0.2, 0.3, 0.4], 0.3, true, Zeros, Ones, 1e-6),
        "steps2" => new(Steps, [0.9, 0.15], 0.1, true, Zeros[..2], Ones[..2], 1e-3),
        "line1" => new(x => (x[0] - 3) * (x[0] - 3), [10.0], 1, true, null, null, 1e-6),
        "flat2" => new(_ => 5, [1.0, 2.0], 1, true, null, null, 1e-6),
        "coefficients3" => new(SteppedBowl, [-1.0, 2.0, 1.5], 0.5, true, null, null, 1e-3, 0.8, 2.5, 0.3, 0.25),
        _ => throw new ArgumentOutOfRangeException(nameof(name), name, null),
    };

    /// <summary>
    /// Minimizes the function of the given case and returns the result with the points the function was
    /// evaluated at, in their order.
    /// </summary>
    private static (NelderMeadResult Result, List<double[]> Tries) Minimize(Case data,
        int maxEvaluations = int.MaxValue, CancellationToken stop = default)
    {
        var tries = new List<double[]>();
        var minimizer = new NelderMead(data.Rho, data.Chi, data.Gamma, data.Sigma, data.MinSimplexSize)
        {
            LowerBounds = data.Lower, UpperBounds = data.Upper,
        };

        var result = minimizer.Minimize(x =>
        {
            tries.Add(x.ToArray());
            return data.Function(x);
        }, data.Start, data.EdgeLength, data.IsRegular, maxEvaluations, stop);

        return (result, tries);
    }

    /// <summary>
    /// The port is compared with the original: "DeepLearning::NelderMeadOptimizer" of DeepLearningOpenCpp 2.6.0,
    /// compiled for double precision, was run on the cases of <see cref="GetCase"/>. The expected numbers are
    /// what it printed: how often it evaluated the function, the sum of the coordinates of all the points it
    /// evaluated (each multiplied by the number of its evaluation, so that the order counts), and its result.
    /// The port makes the same calculations in the same order, so the numbers are the same to the last digit.
    /// </summary>
    [TestMethod]
    [DataRow("rosenbrock2", 170, 24491.050214212206, 2.8584501675899703e-14,
        new[] { 1.0000001689819717, 1.0000003385079841 })]
    [DataRow("bowl5", 354, 940113.29405947775, 1.8522899748026279e-13, new[]
    {
        1.0000002206061525, 1.9999999187251778, 3.0000002908169492, 4.0000000788638532, 5.0000001978947219,
    })]
    [DataRow("bounded3", 17, 405.58022668535511, 6, new[] { 1.0, 1.0, 1.0 })]
    [DataRow("steps2", 33, 658.21798928074168, 74, new[] { 0.9258819045102521, 0.24659258262890682 })]
    [DataRow("line1", 50, 3893.0000495910645, 0, new[] { 3.0 })]
    [DataRow("flat2", 83, 14722.561645689537, 5, new[] { 1.2588190451025207, 2.9659258262890682 })]
    [DataRow("coefficients3", 48, 1775.1079478555534, 0,
        new[] { 0.53945631545685568, 0.71510212577030119, 0.21702545621512659 })]
    public void MakesTheStepsOfTheOriginal(string name, int evaluations, double checksum, double value, double[] point)
    {
        // Act
        var (result, tries) = Minimize(GetCase(name));

        // Assert
        var actualChecksum = 0.0;

        for (var i = 0; i < tries.Count; i++)
            foreach (var coordinate in tries[i])
                actualChecksum += (i + 1) * coordinate;

        Assert.AreEqual(evaluations, result.Evaluations);
        Assert.HasCount(evaluations, tries);
        Assert.AreEqual(checksum, actualChecksum);
        Assert.AreEqual(value, result.Value);
        CollectionAssert.AreEqual(point, result.Point.ToArray());

        Assert.IsTrue(result.IsConverged);
        Assert.IsLessThanOrEqualTo(GetCase(name).MinSimplexSize, result.SimplexSize);
    }

    [TestMethod]
    public void FindsTheMinimumOfACurvedValleyInFiveDimensions()
    {
        // Arrange
        var minimizer = new NelderMead(minSimplexSize: 1e-9);

        // Act
        var result = minimizer.Minimize(Rosenbrock, [0.5, 1.5, 0.5, 1.5, 0.5]);

        // Assert
        Assert.IsTrue(result.IsConverged);
        Assert.IsLessThan(1e-12, result.Value);

        foreach (var coordinate in result.Point)
            Assert.AreEqual(1, coordinate, 1e-5);
    }

    [TestMethod]
    public void NeverLeavesItsBounds()
    {
        // Arrange
        var data = GetCase("bounded3") with { Start = [0.9, 0.05, 0.5], EdgeLength = 0.8 };

        // Act
        var (result, tries) = Minimize(data);

        // Assert
        Assert.IsTrue(tries.All(x => x.All(y => y is >= 0 and <= 1)));
        CollectionAssert.AreEqual(Ones, result.Point.ToArray());
    }

    [TestMethod]
    public void TheSameRunMakesTheSameTries()
    {
        // Act
        var (_, first) = Minimize(GetCase("rosenbrock2"));
        var (_, second) = Minimize(GetCase("rosenbrock2"));

        // Assert
        Assert.HasCount(first.Count, second);

        for (var i = 0; i < first.Count; i++)
            CollectionAssert.AreEqual(first[i], second[i]);
    }

    [TestMethod]
    [DataRow(1)]
    [DataRow(6)]
    [DataRow(7)]
    [DataRow(20)]
    [DataRow(100)]
    public void MakesNoStepAfterTheLimitOfEvaluations(int limit)
    {
        // Act
        var (result, tries) = Minimize(GetCase("bowl5"), limit);

        // Assert: the six vertices of the first simplex are always evaluated, and a step of five variables
        // makes seven evaluations at most. With a limit of six no step is made at all.
        Assert.IsFalse(result.IsConverged);
        Assert.AreEqual(tries.Count, result.Evaluations);
        Assert.AreEqual(limit > 6, result.Evaluations > 6);
        Assert.IsGreaterThanOrEqualTo(Math.Max(limit, 6), result.Evaluations);
        Assert.IsLessThan(Math.Max(limit, 6) + 7, result.Evaluations);
        Assert.AreEqual(tries.Min(Bowl), result.Value);
        Assert.AreEqual(result.Value, Bowl(result.Point));
    }

    [TestMethod]
    public void ReturnsWhatItHasFoundWhenItIsStopped()
    {
        // Arrange
        using var stop = new CancellationTokenSource();
        var data = GetCase("rosenbrock2");
        var counted = data with
        {
            Function = x =>
            {
                if (x[0] > 0)
                    stop.Cancel();

                return data.Function(x);
            },
        };

        // Act
        var (result, tries) = Minimize(counted, stop: stop.Token);
        var (stoppedAtOnce, firstSimplex) = Minimize(data, stop: new CancellationToken(true));

        // Assert: the step that is being made is finished, no further one is begun.
        var firstPositive = tries.FindIndex(x => x[0] > 0);
        Assert.IsFalse(result.IsConverged);
        Assert.IsLessThan(170, tries.Count);
        Assert.IsLessThan(firstPositive + 4, tries.Count);
        Assert.AreEqual(tries.Min(Rosenbrock), result.Value);
        Assert.IsFalse(stoppedAtOnce.IsConverged);
        Assert.HasCount(3, firstSimplex);
    }

    [TestMethod]
    public void ValueThatIsNotANumberCountsAsTheHighest()
    {
        // Arrange: the function has no value left of 2, where the minimization starts.
        var data = GetCase("line1") with
        {
            Function = x => x[0] < 2 ? double.NaN : (x[0] - 3) * (x[0] - 3), Start = [1.5],
        };

        // Act
        var (result, _) = Minimize(data);
        var (nowhere, _) = Minimize(data with { Function = _ => double.NaN });

        // Assert
        Assert.IsTrue(result.IsConverged);
        Assert.AreEqual(3, result.Point[0], 1e-5);
        Assert.IsTrue(nowhere.IsConverged);
        Assert.AreEqual(double.PositiveInfinity, nowhere.Value);
    }

    [TestMethod]
    public void EndsOnAFunctionWithoutALowestValue()
    {
        // Act: the simplex grows on its way down until its size is no finite number any more.
        var (result, tries) = Minimize(GetCase("line1") with { Function = x => x[0] });
        var (plane, _) = Minimize(GetCase("rosenbrock2") with { Function = x => x[0] - 3 * x[1] });

        // Assert
        Assert.IsFalse(result.IsConverged);
        Assert.IsFalse(double.IsFinite(result.SimplexSize));
        Assert.IsLessThan(-1e150, result.Value);
        Assert.IsLessThan(5000, tries.Count);
        Assert.IsFalse(plane.IsConverged);
        Assert.IsLessThan(-1e150, plane.Value);
    }

    [TestMethod]
    [DataRow(1, true)]
    [DataRow(2, true)]
    [DataRow(7, true)]
    [DataRow(1, false)]
    [DataRow(4, false)]
    public void FirstSimplexHasEdgesOfTheGivenLength(int dimension, bool isRegular)
    {
        // Arrange
        var start = Enumerable.Range(0, dimension).Select(x => 0.5 * x - 1).ToArray();

        // Act
        var simplex = isRegular
            ? NelderMead.CreateRegularSimplex(start, 0.3)
            : NelderMead.CreateAxesAlignedSimplex(start, 0.3);

        // Assert: all the edges of a regular simplex have the length, of the other one those at the start.
        Assert.HasCount(dimension + 1, simplex);
        CollectionAssert.AreEqual(start, simplex[0]);

        for (var i = 0; i < simplex.Length; i++)
            for (var j = i + 1; j < (isRegular ? simplex.Length : 1); j++)
                Assert.AreEqual(0.3, Math.Sqrt(simplex[i].Zip(simplex[j], (x, y) => (x - y) * (x - y)).Sum()), 1e-12);

        for (var i = 1; i < simplex.Length && !isRegular; i++)
            for (var k = 0; k < dimension; k++)
                Assert.AreEqual(start[k] + (k == i - 1 ? 0.3 : 0), simplex[i][k]);
    }

    [TestMethod]
    public void RefusesWrongArguments()
    {
        // Arrange
        var minimizer = new NelderMead { LowerBounds = Zeros, UpperBounds = Ones };

        // Act, Assert
        Assert.Throws<ArgumentException>(() => new NelderMead(rho: 0));
        Assert.Throws<ArgumentException>(() => new NelderMead(rho: 2, chi: 2));
        Assert.Throws<ArgumentException>(() => new NelderMead(gamma: 1));
        Assert.Throws<ArgumentException>(() => new NelderMead(sigma: 0));
        Assert.Throws<ArgumentException>(() => new NelderMead(minSimplexSize: double.NaN));
        Assert.Throws<ArgumentException>(() => new NelderMead(minSimplexSize: -1e-9));
        Assert.Throws<ArgumentException>(() => new NelderMead().Minimize(Bowl, [1.0, double.NaN]));
        Assert.Throws<ArgumentException>(() => new NelderMead().Minimize(Bowl, [double.PositiveInfinity]));
        Assert.Throws<ArgumentException>(() =>
            new NelderMead { LowerBounds = Ones, UpperBounds = Zeros }.Minimize(Bowl, [0.5, 0.5, 0.5]));
        Assert.Throws<ArgumentException>(() => minimizer.Minimize(Bowl, [0.5, 0.5]));
        Assert.Throws<ArgumentException>(() => new NelderMead().Minimize(Bowl, []));
        Assert.Throws<ArgumentException>(() => new NelderMead().Minimize(Bowl, [1.0], double.NaN));
        Assert.Throws<ArgumentNullException>(() => new NelderMead().Minimize(null, [1.0]));
        Assert.Throws<ArgumentNullException>(() => new NelderMead().Minimize(Bowl, null));
    }
}
