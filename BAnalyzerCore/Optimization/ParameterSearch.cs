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

namespace BAnalyzerCore.Optimization;

/// <summary>
/// The settings of a search with <see cref="ParameterSearch"/>.
/// </summary>
public sealed record ParameterSearchOptions
{
    /// <summary>
    /// The largest number of different points the function is evaluated at.
    /// </summary>
    public int Budget { get; init; } = 4000;

    /// <summary>
    /// The share of the budget that is spent on the scan of the whole space; in a later round, the share of
    /// what is left of the budget.
    /// </summary>
    public double ScanShare { get; init; } = 0.5;

    /// <summary>
    /// How many times the stages are gone through at most. A round usually ends at a point no single step
    /// improves before the budget is spent; the next one goes on with what is left of it, elsewhere.
    /// </summary>
    public int MaxRounds { get; init; } = 5;

    /// <summary>
    /// The number of points a refinement with <see cref="NelderMead"/> is started from in each round: the best
    /// ones of the scans and of the starting values.
    /// </summary>
    public int Starts { get; init; } = 4;

    /// <summary>
    /// The share of the budget that each of the refinements may spend; it may always make one try.
    /// </summary>
    public double StartShare { get; init; } = 0.1;

    /// <summary>
    /// The length of the edges of the first simplex of a refinement, as a part of the range of a parameter.
    /// </summary>
    public double EdgeLength { get; init; } = 0.1;

    /// <summary>
    /// The distance, in coordinates, that the points the refinements are started from keep from each other.
    /// </summary>
    public double StartDistance { get; init; } = 0.2;

    /// <summary>
    /// The seed of the random numbers the points of the scan are made of.
    /// </summary>
    public int Seed { get; init; } = 1;
}

/// <summary>
/// The outcome of a search with <see cref="ParameterSearch"/>.
/// </summary>
/// <param name="Best">The values the function is highest at, of those that were tried; "null" if the
/// function has no value at any of them.</param>
/// <param name="BestValue">The value of the function there; not a number if there is none.</param>
/// <param name="Tries">The number of different sets of values the function was evaluated at.</param>
/// <param name="IsComplete">"True" if all the points of the space were tried, so that the result is the
/// best there is.</param>
/// <param name="IsLocalBest">"True" if all the neighbours of the result were tried (see
/// <see cref="SearchSpace.GetNeighbours"/>): none of them is better.</param>
public sealed record SearchResult(IReadOnlyList<decimal> Best, double BestValue, int Tries, bool IsComplete,
    bool IsLocalBest);

/// <summary>
/// Searches a space of parameters for the point a function is highest at.
/// </summary>
/// <remarks>
/// <para>
/// The function is meant to be one like the return of a trading bot: cheap to evaluate, with many peaks,
/// flat between two neighbouring whole numbers, and jumping where a single decision changes. The method of
/// Nelder and Mead alone ends near where it was started on such a function, so it is the middle one
/// of three stages:
/// </para>
/// <list type="number">
/// <item>A scan: points spread evenly over the whole space (a Latin hypercube, in which every parameter
/// takes each part of its range equally often).</item>
/// <item>Refinements: <see cref="NelderMead"/> is started from the best points of the scan that lie apart
/// from each other.</item>
/// <item>Steps: from the best point so far, each parameter is moved one step up and one step down and the
/// best neighbour is taken, until none is better.</item>
/// </list>
/// <para>
/// A round of these stages usually ends before the budget is spent. The search then goes through them again
/// with what is left: another scan, and refinements from the best points that lie apart from those the
/// earlier refinements were started from. So the rest of the budget goes into other parts of the space.
/// </para>
/// <para>
/// A space with no more points than the budget is not searched but tried completely. If a scan finds no
/// point the function has a value at, the search ends with it: there is nothing to refine.
/// </para>
/// <para>
/// The given starting values are always tried, so the result is never worse than they are. If they are
/// the best and not a point of the space, the steps start from them all the same: the result can then keep
/// a value from outside the space, with other values changed. Every set of
/// values is evaluated once, whatever asks for it and however often. Of equal values the one that was
/// found first stays, and the points are tried in a fixed order: the same search gives the same result.
/// </para>
/// </remarks>
public static class ParameterSearch
{
    /// <summary>
    /// How many times a refinement may ask for a value, compared with the number of new points it may try:
    /// most of what it asks for near its end was tried before. The limit only guards against a refinement
    /// that does not come to an end.
    /// </summary>
    private const int RequestsPerTry = 50;

    /// <summary>
    /// The progress is reported each time this many more points have been tried.
    /// </summary>
    private const int ProgressStep = 50;

    /// <summary>
    /// Searches the given space for the point the given function is highest at.
    /// </summary>
    /// <param name="space">The space.</param>
    /// <param name="start">Values that are tried first, one for each parameter, or "null". They need not
    /// be a point of the space; they take one try of the budget then.</param>
    /// <param name="function">The function to maximize. It returns "null", or a value that is not a finite
    /// number, for values it can't be evaluated at; these are never the result.</param>
    /// <param name="options">The settings of the search, or "null" for the default ones.</param>
    /// <param name="progress">Is told the number of points tried so far, or "null".</param>
    /// <param name="cancellationToken">Cancels the search.</param>
    public static SearchResult Maximize(SearchSpace space, IReadOnlyList<decimal> start,
        Func<IReadOnlyList<decimal>, double?> function, ParameterSearchOptions options = null,
        IProgress<int> progress = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(space);
        ArgumentNullException.ThrowIfNull(function);
        options ??= new ParameterSearchOptions();

        if (start != null && start.Count != space.Dimensions.Count)
            throw new ArgumentException("The number of values is not that of the parameters.", nameof(start));

        if (options.Budget < 1 || options.Starts < 0 || options.MaxRounds < 1)
            throw new ArgumentOutOfRangeException(nameof(options),
                "The budget and the number of rounds must be at least 1, the number of starts not negative.");

        if (!(options.ScanShare >= 0 && options.ScanShare <= 1 && options.StartShare >= 0 && options.StartShare <= 1))
            throw new ArgumentOutOfRangeException(nameof(options), "A share of the budget is from 0 to 1.");

        if (!(options.EdgeLength > 0 && options.EdgeLength <= 1 && options.StartDistance >= 0))
            throw new ArgumentOutOfRangeException(nameof(options), "A length is not valid.");

        return new Run(space, function, options, progress, cancellationToken).Search(start);
    }

    /// <summary>
    /// Compares sets of values by their numbers: 1 and 1.0 are the same.
    /// </summary>
    private sealed class ValuesComparer : IEqualityComparer<decimal[]>
    {
        /// <inheritdoc/>
        public bool Equals(decimal[] x, decimal[] y) => x.AsSpan().SequenceEqual(y);

        /// <inheritdoc/>
        public int GetHashCode(decimal[] values)
        {
            var result = new HashCode();

            foreach (var value in values)
                result.Add(value);

            return result.ToHashCode();
        }
    }

    /// <summary>
    /// A search in progress.
    /// </summary>
    private sealed class Run(SearchSpace space, Func<IReadOnlyList<decimal>, double?> function,
        ParameterSearchOptions options, IProgress<int> progress, CancellationToken cancellationToken)
    {
        /// <summary>
        /// What the function has returned for the sets of values tried so far.
        /// </summary>
        private readonly Dictionary<decimal[], double?> _tried = new(new ValuesComparer());

        /// <summary>
        /// The points of the space the function has a value at, in the order they were tried in.
        /// </summary>
        private readonly List<(decimal[] Values, double Value)> _points = new();

        /// <summary>
        /// The points the refinements so far were started from.
        /// </summary>
        private readonly List<double[]> _starts = new();

        /// <summary>
        /// The random numbers the points of the scans are made of.
        /// </summary>
        private readonly Random _random = new(options.Seed);

        /// <summary>
        /// The values the function is highest at so far, or "null".
        /// </summary>
        private decimal[] _best;

        /// <summary>
        /// The highest value of the function so far.
        /// </summary>
        private double _bestValue = double.NaN;

        /// <summary>
        /// The number of tries that must not be exceeded at present: the budget, or less for a stage that
        /// may spend only a part of it.
        /// </summary>
        private int _limit = options.Budget;

        /// <summary>
        /// Returns what the function gives for the given values, which is "null" if it has no value there.
        /// Values that were not tried before are tried now, unless the limit of tries is reached: "false" is
        /// returned then.
        /// </summary>
        private bool TryGet(decimal[] values, out double? value)
        {
            if (_tried.TryGetValue(values, out value))
                return true;

            if (_tried.Count >= _limit)
                return false;

            cancellationToken.ThrowIfCancellationRequested();
            value = function(values) is { } result && double.IsFinite(result) ? result : null;
            _tried.Add(values, value);

            if (value != null)
            {
                if (space.Contains(values))
                    _points.Add((values, value.Value));

                // Of equal values the first one stays.
                if (_best == null || value > _bestValue)
                    (_best, _bestValue) = (values, value.Value);
            }

            if (_tried.Count % ProgressStep == 0)
                progress?.Report(_tried.Count);

            return true;
        }

        /// <summary>
        /// Makes the search and returns its outcome.
        /// </summary>
        public SearchResult Search(IReadOnlyList<decimal> start)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (start != null)
                TryGet(start.ToArray(), out _);

            // The starting values take one try of the budget if they are not a point of the space.
            var isComplete = space.Size <= options.Budget - (start == null || space.Contains(start) ? 0 : 1);
            var isLocalBest = isComplete;

            if (isComplete)
                foreach (var values in space.Enumerate())
                    TryGet(values, out _);
            else
                for (var round = 0; round < options.MaxRounds && (round == 0 || _tried.Count < options.Budget); round++)
                {
                    var tried = _tried.Count;
                    Scan(round == 0 ? options.Budget : options.Budget - tried);
                    Refine();
                    isLocalBest = Climb();

                    // A round that has found nothing to try has nothing left to do, and so has the next one.
                    if (_tried.Count == tried || _best == null)
                        break;
                }

            // A search that was cancelled during its last try has no result either.
            cancellationToken.ThrowIfCancellationRequested();

            if (_tried.Count % ProgressStep != 0 || _tried.Count == 0)
                progress?.Report(_tried.Count);

            return new SearchResult(_best, _bestValue, _tried.Count, isComplete, isLocalBest && _best != null);
        }

        /// <summary>
        /// Tries points that are spread evenly over the whole space: as many as the share of the scan in the
        /// given number of tries.
        /// </summary>
        private void Scan(int tries)
        {
            var count = (int)(tries * options.ScanShare);
            var random = _random;
            var coordinates = new double[count][];

            for (var i = 0; i < count; i++)
                coordinates[i] = new double[space.CoordinateCount];

            // A Latin hypercube: the range of each parameter is cut into as many parts as there are points,
            // and each part holds the coordinate of exactly one point.
            for (var k = 0; k < space.CoordinateCount; k++)
            {
                var parts = Enumerable.Range(0, count).ToArray();

                // Shuffled here and not by the library, so that the points stay the same with its next version.
                for (var i = count - 1; i > 0; i--)
                {
                    var j = random.Next(i + 1);
                    (parts[i], parts[j]) = (parts[j], parts[i]);
                }

                for (var i = 0; i < count; i++)
                    coordinates[i][k] = (parts[i] + 0.5) / count;
            }

            foreach (var point in coordinates)
                if (!TryGet(space.GetValues(point), out _))
                    return;
        }

        /// <summary>
        /// Returns the best points tried so far that keep the required distance from each other and from the
        /// points earlier refinements were started from, the best one first.
        /// </summary>
        private List<double[]> SelectStarts()
        {
            var result = new List<double[]>();
            var earlier = _starts.ToArray();

            // The sorting keeps the order of equal values, so the first one found comes first.
            foreach (var (values, _) in _points.OrderByDescending(x => x.Value))
            {
                if (result.Count >= options.Starts)
                    break;

                var candidate = space.GetCoordinates(values);

                if (result.Concat(earlier).All(x => GetDistance(x, candidate) >= options.StartDistance))
                    result.Add(candidate);
            }

            _starts.AddRange(result);
            return result;
        }

        /// <summary>
        /// Returns the distance between the given points.
        /// </summary>
        private static double GetDistance(double[] one, double[] other) =>
            Math.Sqrt(one.Zip(other, (x, y) => (x - y) * (x - y)).Sum());

        /// <summary>
        /// Starts a refinement from each of the best points of the scan.
        /// </summary>
        private void Refine()
        {
            if (space.CoordinateCount == 0)
                return;

            var triesPerStart = Math.Max(1, (int)(options.Budget * options.StartShare));
            var maxRequests = (int)Math.Min(int.MaxValue, (long)triesPerStart * RequestsPerTry);

            // A simplex that is smaller than half a step of the finest parameter stands for one point.
            var minimizer = new NelderMead(minSimplexSize: space.CoordinateStep / 2)
            {
                LowerBounds = new double[space.CoordinateCount],
                UpperBounds = Enumerable.Repeat(1.0, space.CoordinateCount).ToArray(),
            };

            foreach (var best in SelectStarts())
            {
                // The first simplex reaches from its first vertex towards higher coordinates by up to the length
                // of an edge. From a vertex at the upper end of a range it would be flat after it is put back
                // into the bounds, and could not leave that end any more.
                var start = best.Select(x => Math.Min(x, 1 - options.EdgeLength)).ToArray();

                _limit = (int)Math.Min(options.Budget, (long)_tried.Count + triesPerStart);

                if (_tried.Count >= _limit)
                    break;

                using var stop = new CancellationTokenSource();

                minimizer.Minimize(x =>
                {
                    if (TryGet(space.GetValues(x), out var value))
                        return -value ?? double.PositiveInfinity;

                    // The refinement has spent its part of the budget: it ends before its next step, and
                    // what it still asks for counts as not better than anything.
                    stop.Cancel();
                    return double.PositiveInfinity;
                }, start, options.EdgeLength, maxEvaluations: maxRequests, stop: stop.Token);
            }

            _limit = options.Budget;
        }

        /// <summary>
        /// Goes from the best values so far to their best neighbour for as long as there is a better one.
        /// Returns "true" if there is none in the end, "false" if the budget was spent before that
        /// or the function has no value anywhere.
        /// </summary>
        private bool Climb()
        {
            while (_best != null)
            {
                var current = _best;

                // A better neighbour becomes the best point so far as soon as it is tried.
                foreach (var neighbour in space.GetNeighbours(current))
                    if (!TryGet(neighbour, out _))
                        return false;

                if (ReferenceEquals(current, _best))
                    return true;
            }

            return false;
        }
    }
}
