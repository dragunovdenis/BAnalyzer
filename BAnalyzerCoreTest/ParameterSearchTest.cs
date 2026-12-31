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
/// Tests of <see cref="ParameterSearch"/>.
/// </summary>
[TestClass]
public class ParameterSearchTest
{
    /// <summary>
    /// A space of two whole numbers that has far more points than the budget: 500,000.
    /// </summary>
    private static readonly SearchSpace Plane = new(
        [new SearchDimension("x", 1, 500, 0), new SearchDimension("y", 1, 1000, 0)]);

    /// <summary>
    /// A space as that of a trading bot with several parameters: periods on a logarithmic scale,
    /// a width with a decimal and levels.
    /// </summary>
    private static readonly SearchSpace BotSpace = new(
    [
        new SearchDimension("fast", 2, 100, 0, true), new SearchDimension("slow", 3, 200, 0, true),
        new SearchDimension("width", 0.1m, 10m, 1), new SearchDimension("buy", 1, 99, 1),
        new SearchDimension("sell", 1, 99, 1),
    ]);

    /// <summary>
    /// The settings the tests were written for, whatever the default ones become: the stages are gone
    /// through once.
    /// </summary>
    private static readonly ParameterSearchOptions Options = new()
    {
        Budget = 4000, ScanShare = 0.5, Starts = 4, StartShare = 0.1, EdgeLength = 0.1, StartDistance = 0.2, Seed = 1,
        MaxRounds = 1,
    };

    /// <summary>
    /// Is told the progress at once, on the thread of the search.
    /// </summary>
    private sealed class Collector : IProgress<int>
    {
        /// <summary>
        /// What was reported.
        /// </summary>
        public List<int> Reports { get; } = new();

        /// <inheritdoc/>
        public void Report(int value) => Reports.Add(value);
    }

    /// <summary>
    /// Returns a function that does what the given one does and stores what it is asked for.
    /// </summary>
    private static Func<IReadOnlyList<decimal>, double?> Record(Func<IReadOnlyList<decimal>, double?> function,
        List<decimal[]> tries) => x =>
    {
        tries.Add(x.ToArray());
        return function(x);
    };

    /// <summary>
    /// A hill of the given height around the given point of <see cref="Plane"/>.
    /// </summary>
    private static double Hill(IReadOnlyList<decimal> x, double centerX, double centerY, double width, double height)
    {
        var (dx, dy) = (((double)x[0] - centerX) / width, ((double)x[1] - centerY) / width);
        return height * Math.Exp(-(dx * dx + dy * dy));
    }

    /// <summary>
    /// A wide hill and a narrow one that is twice as high.
    /// </summary>
    private static double? TwoHills(IReadOnlyList<decimal> x) =>
        Math.Max(Hill(x, 100, 200, 120, 1), Hill(x, 400, 700, 40, 2));

    /// <summary>
    /// A function without any order in it: a number between 0 and 1 that depends on the values only.
    /// </summary>
    private static double Noise(IReadOnlyList<decimal> x)
    {
        var hash = 17u;

        foreach (var value in x)
            hash = unchecked((hash ^ (uint)(int)(value * 10)) * 2654435761u);

        return (hash >> 8) / (double)(1 << 24);
    }

    /// <summary>
    /// A function like the return of a bot: a hill with jumps all over it. It has no value where the
    /// fast period is not below the slow one or the buy level not below the sell level.
    /// </summary>
    private static double? Rugged(IReadOnlyList<decimal> x)
    {
        if (x[0] >= x[1] || x[3] >= x[4])
            return null;

        var hill = Math.Exp(-Math.Pow(Math.Log((double)x[0] / 12), 2) - Math.Pow(Math.Log((double)x[1] / 60), 2)
                            - Math.Pow(((double)x[2] - 2.5) / 3, 2) - Math.Pow(((double)x[3] - 30) / 40, 2)
                            - Math.Pow(((double)x[4] - 70) / 40, 2));
        return hill + 0.05 * Noise(x);
    }

    [TestMethod]
    public void SpaceThatFitsIntoTheBudgetIsTriedCompletely()
    {
        // Arrange
        var space = new SearchSpace(
        [
            new SearchDimension("x", 1, 60, 0), new SearchDimension("fixed", 4, 4, 0),
            new SearchDimension("y", 0, 4.9m, 1),
        ]);
        var tries = new List<decimal[]>();
        var progress = new Collector();

        // Act: there is no order the search could follow. The starting values are written with other decimals
        // than the points of the space: they are the same values all the same.
        var result = ParameterSearch.Maximize(space, [30.000m, 4.0m, 2.50m], Record(x => Noise(x), tries),
            Options with { Budget = 3000 }, progress);

        // Assert
        var best = space.Enumerate().MaxBy(x => Noise(x));
        Assert.IsTrue(result.IsComplete);
        Assert.IsTrue(result.IsLocalBest);
        Assert.AreEqual(3000, result.Tries);
        Assert.HasCount(3000, tries);
        Assert.HasCount(3000, tries.Select(x => (x[0], x[1], x[2])).Distinct().ToArray());
        CollectionAssert.AreEqual(best, result.Best.ToArray());
        Assert.AreEqual(Noise(best), result.BestValue);
        CollectionAssert.AreEqual(new[] { 30, 4, 2.5m }, tries[0]);
        CollectionAssert.AreEqual(Enumerable.Range(1, 60).Select(x => 50 * x).ToArray(), progress.Reports);
    }

    [TestMethod]
    public void SpaceThatDoesNotFitIsNotTriedCompletely()
    {
        // Arrange: the starting values take the last try the space would need.
        var space = new SearchSpace([new SearchDimension("x", 1, 60, 0), new SearchDimension("y", 0, 4.9m, 1)]);

        var options = Options with { Budget = 3000 };

        // Act
        var inside = ParameterSearch.Maximize(space, [30, 2.5m], x => Noise(x), options);
        var outside = ParameterSearch.Maximize(space, [70, 2.5m], x => Noise(x), options);
        var enough = ParameterSearch.Maximize(space, [70, 2.5m], x => Noise(x), options with { Budget = 3001 });

        // Assert
        Assert.IsTrue(inside.IsComplete);
        Assert.IsFalse(outside.IsComplete);
        Assert.IsLessThanOrEqualTo(3000, outside.Tries);
        Assert.IsTrue(enough.IsComplete);
        Assert.AreEqual(3001, enough.Tries);
    }

    [TestMethod]
    [DataRow(317, 911, true)]
    [DataRow(700, 911, false)]
    [DataRow(317.5, 911, false)]
    public void ResultIsNeverWorseThanTheStart(double x, double y, bool isInTheSpace)
    {
        // Arrange: the starting values are the only ones that are worth anything.
        var start = new[] { (decimal)x, (decimal)y };
        var tries = new List<decimal[]>();

        // Act
        var result = ParameterSearch.Maximize(Plane, start,
            Record(v => v[0] == start[0] && v[1] == start[1] ? 1 : 0, tries), Options);

        // Assert
        Assert.AreEqual(isInTheSpace, Plane.Contains(start));
        CollectionAssert.AreEqual(start, tries[0]);
        CollectionAssert.AreEqual(start, result.Best.ToArray());
        Assert.AreEqual(1, result.BestValue);
        Assert.IsFalse(result.IsComplete);
        Assert.IsTrue(result.IsLocalBest);
    }

    [TestMethod]
    public void NoValuesAreTriedTwiceAndTheBudgetIsKept()
    {
        // Arrange: many points of the scan and of the refinements are the same values here.
        var space = new SearchSpace(
        [
            new SearchDimension("a", 1, 9, 0), new SearchDimension("b", 1, 9, 0), new SearchDimension("c", 1, 9, 0),
            new SearchDimension("d", 1, 9, 0), new SearchDimension("e", 0, 0.9m, 1),
        ]);
        var tries = new List<decimal[]>();
        var progress = new Collector();
        double? Function(IReadOnlyList<decimal> x) => -x.Sum(y => Math.Pow((double)y - 4.4, 2)) + 0.3 * Noise(x);

        // Act
        var result = ParameterSearch.Maximize(space, null, Record(Function, tries), Options, progress);

        // Assert
        Assert.IsFalse(result.IsComplete);
        Assert.AreEqual(tries.Count, result.Tries);
        Assert.IsLessThanOrEqualTo(4000, result.Tries);
        Assert.IsGreaterThan(1000, result.Tries);
        Assert.HasCount(tries.Count, tries.Select(x => (x[0], x[1], x[2], x[3], x[4])).Distinct().ToArray());
        Assert.IsTrue(tries.All(space.Contains));
        Assert.AreEqual(tries.Max(x => Function(x)), result.BestValue);
        Assert.AreEqual(result.Tries, progress.Reports[^1]);
        CollectionAssert.AreEqual(progress.Reports.Distinct().Order().ToArray(), progress.Reports);
        Assert.IsTrue(progress.Reports.SkipLast(1).All(x => x % 50 == 0));
    }

    [TestMethod]
    [DataRow(1, true)]
    [DataRow(2, true)]
    [DataRow(37, true)]
    [DataRow(300, true)]
    [DataRow(2500, false)]
    public void BudgetIsKept(int budget, bool isSpent)
    {
        // Arrange
        var tries = new List<decimal[]>();

        // Act
        var result = ParameterSearch.Maximize(BotSpace, [12, 26, 2, 30, 70], Record(Rugged, tries),
            Options with { Budget = budget });

        // Assert: a small budget is spent before the search has come to an end; a large one need not be.
        Assert.IsLessThanOrEqualTo(budget, result.Tries);
        Assert.AreEqual(isSpent, result.Tries == budget);
        Assert.AreEqual(isSpent, !result.IsLocalBest);
        Assert.HasCount(result.Tries, tries);
        Assert.AreEqual(tries.Max(Rugged), result.BestValue);
        Assert.IsFalse(result.IsComplete);
    }

    [TestMethod]
    public void RefinementSpendsItsShareOfTheBudgetOnly()
    {
        // Arrange: a curved valley in five dimensions with a million values of each parameter. A refinement
        // needs far more than its share to get to the bottom of it, and the steps do not get there at all.
        var space = new SearchSpace(
            Enumerable.Range(0, 5).Select(x => new SearchDimension($"p{x}", -2, 2, 6)).ToArray());
        var tries = new List<decimal[]>();
        var options = Options with { Budget = 1000, ScanShare = 0.1, Starts = 1, StartShare = 0.2 };

        double? Valley(IReadOnlyList<decimal> x)
        {
            var result = 0.0;

            for (var i = 0; i + 1 < x.Count; i++)
            {
                var (a, b) = (1 - (double)x[i], (double)(x[i + 1] - x[i] * x[i]));
                result -= a * a + 100 * b * b;
            }

            return result;
        }

        bool IsOneStepFromAnEarlierTry(int index) => tries.Take(index).Any(x =>
            Enumerable.Range(0, 5).Count(k => x[k] != tries[index][k]) == 1 &&
            Enumerable.Range(0, 5).Sum(k => Math.Abs(x[k] - tries[index][k])) == 0.000001m);

        // Act
        var result = ParameterSearch.Maximize(space, null, Record(Valley, tries), options);

        // Assert: 100 tries of the scan, 200 of the refinement, and steps from then on.
        Assert.AreEqual(1000, result.Tries);
        Assert.IsFalse(result.IsLocalBest);
        Assert.IsFalse(Enumerable.Range(0, 300).Any(IsOneStepFromAnEarlierTry));
        Assert.IsTrue(Enumerable.Range(300, 700).All(IsOneStepFromAnEarlierTry));
        Assert.IsGreaterThan(tries.Take(100).Max(Valley).Value, tries.Take(300).Max(Valley).Value);
    }

    [TestMethod]
    [DataRow(1)]
    [DataRow(60000)]
    [DataRow(99999)]
    [DataRow(100000)]
    public void RefinementLeavesTheEndsOfARange(int start)
    {
        // Arrange: no scan, so the refinement starts at the given value. The first simplex reaches towards
        // higher values, which there are none of at the upper end.
        var space = new SearchSpace([new SearchDimension("x", 1, 100000, 0)]);
        var tries = new List<decimal[]>();

        // Act
        var result = ParameterSearch.Maximize(space, [start],
            Record(x => -Math.Pow((double)x[0] - 60000, 2), tries), Options with { ScanShare = 0, Starts = 1 });

        // Assert: the refinement gets to the best value; steps alone would need thousands of tries.
        CollectionAssert.AreEqual(new[] { 60000m }, result.Best.ToArray());
        Assert.IsTrue(result.IsLocalBest);
        Assert.IsLessThan(100, result.Tries);
    }

    [TestMethod]
    public void RefinementFromACornerOfTheSpaceMovesInAllParameters()
    {
        // Arrange
        var tries = new List<decimal[]>();

        // Act
        var result = ParameterSearch.Maximize(Plane, [500, 1000], Record(x => Hill(x, 300, 500, 150, 1), tries),
            Options with { ScanShare = 0, Starts = 1 });

        // Assert
        CollectionAssert.AreEqual(new[] { 300m, 500m }, result.Best.ToArray());
        Assert.IsLessThan(150, result.Tries);
    }

    [TestMethod]
    public void RefinementKeepsAwayFromWhereTheFunctionHasNoValue()
    {
        // Arrange: the function is highest right at the border of the part it has no value in.
        var space = new SearchSpace([new SearchDimension("x", -2, 2, 6), new SearchDimension("y", -2, 2, 6)]);
        var options = Options with { Budget = 1000, ScanShare = 0.1, Starts = 1, StartShare = 0.5 };
        double? Function(IReadOnlyList<decimal> x) =>
            x[0] > 1 ? null : -Math.Pow((double)x[0] - 1, 2) - Math.Pow((double)x[1] - 0.5, 2);

        // Act
        var scan = ParameterSearch.Maximize(space, null, Function, options with { Budget = 100, ScanShare = 1 });
        var result = ParameterSearch.Maximize(space, null, Function, options);

        // Assert: the refinement gets from a point of the scan to the border. If it took what has no value
        // for the best there is, it would leave for that part and bring nothing back.
        Assert.IsLessThan(-1e-3, scan.BestValue);
        Assert.IsGreaterThan(-1e-9, result.BestValue);
        Assert.IsLessThanOrEqualTo(1, result.Best[0]);
    }

    [TestMethod]
    [Timeout(60000)]
    public void RefinementThatCanNotGetSmallEnoughComesToAnEnd()
    {
        // Arrange: a parameter has more values than a coordinate can tell apart, and the function is the same
        // everywhere. The simplex shrinks until its points can't get any closer, which is still far more
        // than half a step of the parameter; only the limit of what a refinement may ask for ends it.
        var space = new SearchSpace(
            [new SearchDimension("a", 0, 1000000000, 8), new SearchDimension("b", 1, 9, 0)]);

        // Act
        var result = ParameterSearch.Maximize(space, null, _ => 1, Options);

        // Assert
        Assert.AreEqual(1, result.BestValue);
        Assert.IsLessThanOrEqualTo(4000, result.Tries);
        Assert.IsTrue(result.IsLocalBest);
    }

    /// <summary>
    /// Returns a function on <see cref="Plane"/> with a wide hill of height 1 and a narrow, higher peak that
    /// no point of the first scan shows: the peak is put next to a point of that scan far from the hill, so
    /// that this point is worth a little less than the four best points of the scan, which are all on the hill.
    /// </summary>
    private static Func<IReadOnlyList<decimal>, double?> CreateHiddenPeak(out decimal[] peak, out double height)
    {
        // The points of the scan, which a search with the same settings tries first. Nothing follows the scan
        // of a function without any value.
        var scan = new List<decimal[]>();
        ParameterSearch.Maximize(Plane, null, Record(_ => null, scan), Options);
        double Wide(IReadOnlyList<decimal> x) => Hill(x, 100, 200, 60, 1);

        var fourth = scan.Select(Wide).OrderDescending().ElementAt(3);
        var near = scan.MinBy(x => Math.Abs((double)x[0] - 400) + Math.Abs((double)x[1] - 700));
        var (peakX, peakY) = ((double)near[0] + 9, (double)near[1]);
        var top = 0.9 * fourth / Math.Exp(-Math.Pow(9.0 / 12, 2));
        double? Function(IReadOnlyList<decimal> x) => Math.Max(Wide(x), Hill(x, peakX, peakY, 12, top));

        Assert.IsGreaterThan(1.2, top);
        Assert.HasCount(4, scan.Where(x => Function(x) >= fourth).ToArray());
        (peak, height) = ([(decimal)peakX, (decimal)peakY], top);
        return Function;
    }

    [TestMethod]
    public void RefinementsStartFromPointsThatLieApart()
    {
        // Arrange
        var function = CreateHiddenPeak(out var peak, out var height);

        // Act
        var apart = ParameterSearch.Maximize(Plane, null, function, Options);
        var together = ParameterSearch.Maximize(Plane, null, function, Options with { StartDistance = 0 });

        // Assert: the second refinement starts at the point next to the peak, unless it may start on the hill.
        CollectionAssert.AreEqual(peak, apart.Best.ToArray());
        Assert.AreEqual(height, apart.BestValue);
        CollectionAssert.AreEqual(new[] { 100m, 200m }, together.Best.ToArray());
    }

    [TestMethod]
    public void LaterRoundStartsItsRefinementsElsewhere()
    {
        // Arrange: one refinement per round. That of the first round starts on the hill.
        var function = CreateHiddenPeak(out var peak, out var height);
        var options = Options with { Starts = 1 };

        // Act
        var once = ParameterSearch.Maximize(Plane, null, function, options);
        var twice = ParameterSearch.Maximize(Plane, null, function, options with { MaxRounds = 2 });

        // Assert
        CollectionAssert.AreEqual(new[] { 100m, 200m }, once.Best.ToArray());
        Assert.IsTrue(once.IsLocalBest);
        CollectionAssert.AreEqual(peak, twice.Best.ToArray());
        Assert.AreEqual(height, twice.BestValue);
        Assert.IsTrue(twice.IsLocalBest);
    }

    [TestMethod]
    public void ResultOfSeveralRoundsIsCalledALocalBestOnlyIfNoNeighbourIsBetter()
    {
        // Arrange: many budgets, which run out in one round or another, or not at all.
        var function = CreateHiddenPeak(out var peak, out _);
        decimal[] start = [12, 26, 2, 30, 70];

        // Act
        var onThePlane = Enumerable.Range(0, 80).Select(x => ParameterSearch.Maximize(Plane, null, function,
            Options with { Budget = 300 + 47 * x, Starts = 1, MaxRounds = 3 })).ToArray();
        var withJumps = Enumerable.Range(0, 60).Select(x => ParameterSearch.Maximize(BotSpace, start, Rugged,
            Options with { Budget = 200 + 61 * x, MaxRounds = 5 })).ToArray();

        // Assert
        Assert.IsFalse(onThePlane.Any(x =>
            x.IsLocalBest && Plane.GetNeighbours(x.Best).Any(y => function(y) > x.BestValue)));
        Assert.IsFalse(withJumps.Any(x =>
            x.IsLocalBest && BotSpace.GetNeighbours(x.Best).Any(y => Rugged(y) > x.BestValue)));
        Assert.IsTrue(onThePlane.Any(x => x.IsLocalBest && x.Best.SequenceEqual(peak)));
        Assert.IsTrue(withJumps.Any(x => x.IsLocalBest));
        Assert.IsTrue(withJumps.Any(x => !x.IsLocalBest));
    }

    [TestMethod]
    public void LaterRoundsSpendWhatIsLeftOfTheBudget()
    {
        // Arrange
        var (first, more, all) = (new List<decimal[]>(), new List<decimal[]>(), new List<decimal[]>());
        decimal[] start = [12, 26, 2, 30, 70];

        // Act
        var one = ParameterSearch.Maximize(BotSpace, start, Record(Rugged, first), Options);
        var two = ParameterSearch.Maximize(BotSpace, start, Record(Rugged, more), Options with { MaxRounds = 2 });
        var many = ParameterSearch.Maximize(BotSpace, start, Record(Rugged, all), Options with { MaxRounds = 50 });

        // Assert: a round ends where no step improves the result, with a part of the budget left. The next
        // one goes on from there: it begins with the same tries and adds its own, and it is never worse.
        Assert.IsTrue(one.IsLocalBest);
        Assert.IsLessThan(2500, one.Tries);
        Assert.IsGreaterThan(one.Tries + 500, two.Tries);
        Assert.IsLessThan(4000, two.Tries);
        Assert.AreEqual(4000, many.Tries);
        Assert.HasCount(4000, all.Select(x => (x[0], x[1], x[2], x[3], x[4])).Distinct().ToArray());

        Assert.IsGreaterThanOrEqualTo(one.BestValue, two.BestValue);
        Assert.IsGreaterThanOrEqualTo(two.BestValue, many.BestValue);

        for (var i = 0; i < first.Count; i++)
            CollectionAssert.AreEqual(first[i], more[i]);

        for (var i = 0; i < more.Count; i++)
            CollectionAssert.AreEqual(more[i], all[i]);
    }

    [TestMethod]
    public void StepsFromStartingValuesOutsideOfTheSpaceKeepTheValueFromOutside()
    {
        // Arrange: a period of 700 where the search goes up to 500, and nothing in the space is as good.
        var tries = new List<decimal[]>();
        double? Function(IReadOnlyList<decimal> x) => x[0] == 700 ? 2 + (double)x[1] / 1000 : TwoHills(x) / 2;

        // Act
        var result = ParameterSearch.Maximize(Plane, [700, 911], Record(Function, tries), Options);

        // Assert: the other parameter was improved step by step.
        CollectionAssert.AreEqual(new[] { 700m, 1000m }, result.Best.ToArray());
        Assert.AreEqual(3, result.BestValue);
        Assert.IsTrue(result.IsLocalBest);
        Assert.IsFalse(Plane.Contains(result.Best));
        Assert.IsTrue(tries.Where(x => !Plane.Contains(x)).All(x => x[0] == 700));
    }

    [TestMethod]
    public void SearchWithoutScanAndStartTriesNothing()
    {
        // Arrange
        var progress = new Collector();

        // Act
        var result = ParameterSearch.Maximize(Plane, null, TwoHills, Options with { ScanShare = 0 }, progress);

        // Assert
        Assert.IsNull(result.Best);
        Assert.AreEqual(0, result.Tries);
        Assert.IsFalse(result.IsLocalBest);
        CollectionAssert.AreEqual(new[] { 0 }, progress.Reports);
    }

    [TestMethod]
    public void StartingValuesWithoutNeighboursAreALocalBestAlsoWithASingleTry()
    {
        // Act: values outside of the space in every parameter have no neighbours to try.
        var result = ParameterSearch.Maximize(Plane, [700, 2000], _ => 1, Options with { Budget = 1 });

        // Assert: the stages are gone through once, though the only try is spent.
        Assert.AreEqual(1, result.Tries);
        Assert.IsTrue(result.IsLocalBest);
        Assert.IsFalse(result.IsComplete);
    }

    [TestMethod]
    public void HigherOfTwoHillsIsFound()
    {
        // Arrange: the search starts on the lower hill.
        var tries = new List<decimal[]>();

        // Act
        var result = ParameterSearch.Maximize(Plane, [100, 200], Record(TwoHills, tries), Options);

        // Assert: the top of the higher one, not just a point near it.
        CollectionAssert.AreEqual(new[] { 400m, 700m }, result.Best.ToArray());
        Assert.AreEqual(2, result.BestValue);
        Assert.IsTrue(result.IsLocalBest);
        Assert.IsFalse(result.IsComplete);
        Assert.IsLessThan(4000, result.Tries);
    }

    [TestMethod]
    public void EachStageFindsWhatTheOnesBeforeItDoNot()
    {
        // Arrange
        var options = Options;
        decimal[] start = [12, 26, 2, 30, 70];

        // Act: the whole search, one without refinements, and a scan only (no budget is left for the rest).
        var whole = ParameterSearch.Maximize(BotSpace, start, Rugged, options);
        var withoutRefinements = ParameterSearch.Maximize(BotSpace, start, Rugged, options with { Starts = 0 });
        var scanOnly = ParameterSearch.Maximize(BotSpace, start, Rugged, options with { ScanShare = 1 });
        var hillScan = ParameterSearch.Maximize(Plane, null, TwoHills, options with { Budget = 2000, ScanShare = 1 });
        var hillSteps = ParameterSearch.Maximize(Plane, null, TwoHills, options with { Starts = 0 });

        // Assert: in five dimensions the points of a scan are far from the top of the hill, which is 1, and
        // the steps alone end on one of the jumps; the refinements get there.
        Assert.IsGreaterThan(1, whole.BestValue);
        Assert.IsLessThan(whole.BestValue - 0.05, withoutRefinements.BestValue);
        Assert.IsLessThan(withoutRefinements.BestValue - 0.05, scanOnly.BestValue);
        Assert.IsTrue(whole.IsLocalBest);
        Assert.IsTrue(withoutRefinements.IsLocalBest);
        Assert.IsFalse(scanOnly.IsLocalBest);
        Assert.AreEqual(4000, scanOnly.Tries);

        // In two dimensions 2,000 points of 500,000 come close to the top, and the steps reach it.
        Assert.IsLessThan(2, hillScan.BestValue);
        Assert.IsGreaterThan(1.5, hillScan.BestValue);
        Assert.AreEqual(2, hillSteps.BestValue);
    }

    [TestMethod]
    public void ValuesWithoutAValueOfTheFunctionAreNeverTheResult()
    {
        // Arrange: the higher hill is where the function has no value, or one that is not a number.
        var tries = new List<decimal[]>();
        double? Function(IReadOnlyList<decimal> x) =>
            x[0] > 250 ? x[1] > 500 ? null : x[1] > 300 ? double.NaN : double.PositiveInfinity : TwoHills(x);

        // Act
        var result = ParameterSearch.Maximize(Plane, [400, 700], Record(Function, tries), Options);
        var nowhere = ParameterSearch.Maximize(Plane, [400, 700], _ => null, Options);

        // Assert
        CollectionAssert.AreEqual(new[] { 100m, 200m }, result.Best.ToArray());
        Assert.AreEqual(1, result.BestValue);
        Assert.IsGreaterThan(500, tries.Count(x => x[0] > 250));
        Assert.IsNull(nowhere.Best);
        Assert.IsTrue(double.IsNaN(nowhere.BestValue));
        Assert.IsFalse(nowhere.IsLocalBest);

        // Without a point to start from there is nothing to refine: the search ends with its scan.
        Assert.IsGreaterThan(1900, nowhere.Tries);
        Assert.IsLessThanOrEqualTo(2001, nowhere.Tries);
    }

    [TestMethod]
    public void ResultOnAFunctionWithJumpsIsALocalBest()
    {
        // Arrange
        var tries = new List<decimal[]>();

        // Act
        var result = ParameterSearch.Maximize(BotSpace, [12, 26, 2, 30, 70], Record(Rugged, tries),
            Options with { Budget = 20000 });

        // Assert: no neighbour is better, the rules between the parameters are kept, and the search has
        // come close to the top of the hill under the jumps, which is 1.
        var neighbours = BotSpace.GetNeighbours(result.Best).ToArray();
        Assert.IsTrue(result.IsLocalBest);
        Assert.HasCount(10, neighbours);
        Assert.IsTrue(neighbours.All(x => !(Rugged(x) > result.BestValue)));
        Assert.AreEqual(Rugged(result.Best), result.BestValue);
        Assert.IsLessThan(result.Best[1], result.Best[0]);
        Assert.IsLessThan(result.Best[4], result.Best[3]);
        Assert.IsGreaterThan(0.95, result.BestValue);
        Assert.IsGreaterThan(Rugged([12, 26, 2, 30, 70]).Value, result.BestValue);
        Assert.IsLessThan(20000, result.Tries);
    }

    [TestMethod]
    public void TheSameSearchMakesTheSameTries()
    {
        // Arrange
        var (first, second, other) = (new List<decimal[]>(), new List<decimal[]>(), new List<decimal[]>());

        // Act
        var one = ParameterSearch.Maximize(BotSpace, null, Record(Rugged, first), Options);
        var two = ParameterSearch.Maximize(BotSpace, null, Record(Rugged, second), Options);
        ParameterSearch.Maximize(BotSpace, null, Record(Rugged, other), Options with { Seed = 2 });

        // Assert
        Assert.AreEqual(one, two with { Best = one.Best });
        CollectionAssert.AreEqual(one.Best.ToArray(), two.Best.ToArray());
        Assert.HasCount(first.Count, second);

        for (var i = 0; i < first.Count; i++)
            CollectionAssert.AreEqual(first[i], second[i]);

        CollectionAssert.AreNotEqual(first[0], other[0]);
    }

    [TestMethod]
    public void OfEqualValuesTheFirstOneStays()
    {
        // Arrange
        var tries = new List<decimal[]>();

        // Act: the function is the same everywhere.
        var result = ParameterSearch.Maximize(Plane, null, Record(_ => 3, tries), Options);
        var withStart = ParameterSearch.Maximize(Plane, [7, 8], _ => 3, Options);

        // Assert
        CollectionAssert.AreEqual(tries[0], result.Best.ToArray());
        CollectionAssert.AreEqual(new[] { 7m, 8m }, withStart.Best.ToArray());
        Assert.IsTrue(result.IsLocalBest);
    }

    [TestMethod]
    public void CancelledSearchThrows()
    {
        // Arrange
        using var cancellation = new CancellationTokenSource();
        var tries = new List<decimal[]>();
        double? Function(IReadOnlyList<decimal> x)
        {
            if (tries.Count == 700)
                cancellation.Cancel();

            return TwoHills(x);
        }

        // Act, Assert: nothing is tried after the cancellation, and nothing at all if it came before.
        Assert.Throws<OperationCanceledException>(() => ParameterSearch.Maximize(Plane, null, Record(Function, tries),
            Options, cancellationToken: cancellation.Token));
        Assert.HasCount(700, tries);
        Assert.Throws<OperationCanceledException>(() => ParameterSearch.Maximize(Plane, null, Record(Function, tries),
            Options, cancellationToken: cancellation.Token));
        Assert.HasCount(700, tries);
    }

    [TestMethod]
    public void SearchCancelledDuringItsLastTryHasNoResult()
    {
        // Arrange: a space of twelve points, which is tried completely.
        using var cancellation = new CancellationTokenSource();
        var space = new SearchSpace([new SearchDimension("x", 1, 3, 0), new SearchDimension("y", 1, 4, 0)]);
        var tries = new List<decimal[]>();
        double? Function(IReadOnlyList<decimal> x)
        {
            if (tries.Count == 12)
                cancellation.Cancel();

            return 1;
        }

        // Act, Assert
        Assert.Throws<OperationCanceledException>(() => ParameterSearch.Maximize(space, null, Record(Function, tries),
            Options, cancellationToken: cancellation.Token));
        Assert.HasCount(12, tries);
    }

    [TestMethod]
    public void ErrorOfTheFunctionGoesToTheCaller()
    {
        // Act, Assert
        Assert.ThrowsExactly<InvalidOperationException>(() => ParameterSearch.Maximize(Plane, null,
            x => x[0] > 400 ? throw new InvalidOperationException("No value") : 1, Options));
    }

    [TestMethod]
    public void RefusesWrongArguments()
    {
        // Arrange
        ParameterSearchOptions[] wrong =
        [
            new() { Budget = 0 }, new() { ScanShare = -0.1 }, new() { ScanShare = 1.1 }, new() { StartShare = 2 },
            new() { Starts = -1 }, new() { EdgeLength = 0 }, new() { EdgeLength = double.NaN },
            new() { StartDistance = -1 }, new() { MaxRounds = 0 },
        ];

        // Act, Assert
        foreach (var options in wrong)
            Assert.Throws<ArgumentException>(() => ParameterSearch.Maximize(Plane, null, _ => 1, options));

        Assert.Throws<ArgumentException>(() => ParameterSearch.Maximize(Plane, [1], _ => 1));
        Assert.Throws<ArgumentNullException>(() => ParameterSearch.Maximize(null, null, _ => 1));
        Assert.Throws<ArgumentNullException>(() => ParameterSearch.Maximize(Plane, null, null));
    }

    [TestMethod]
    public void SpaceWithoutAnyChoiceHasOnePoint()
    {
        // Arrange
        var space = new SearchSpace([new SearchDimension("a", 3, 3, 0), new SearchDimension("b", 0.5m, 0.5m, 1)]);

        // Act
        var result = ParameterSearch.Maximize(space, null, x => (double)(x[0] + x[1]), Options);
        var withStart = ParameterSearch.Maximize(space, [9, 9], x => (double)(x[0] + x[1]), Options);

        // Assert
        CollectionAssert.AreEqual(new[] { 3, 0.5m }, result.Best.ToArray());
        Assert.AreEqual(new SearchResult(result.Best, 3.5, 1, true, true), result);
        CollectionAssert.AreEqual(new[] { 9m, 9m }, withStart.Best.ToArray());
        Assert.AreEqual(2, withStart.Tries);
    }
}
