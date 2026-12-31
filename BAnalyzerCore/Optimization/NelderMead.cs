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
/// The outcome of a minimization with <see cref="NelderMead"/>.
/// </summary>
/// <param name="Point">The vertex of the last simplex with the lowest value of the function.</param>
/// <param name="Value">The value of the function at that vertex.</param>
/// <param name="Evaluations">How many times the function was evaluated.</param>
/// <param name="SimplexSize">The length of the longest edge of the last simplex.</param>
/// <param name="IsConverged">"True" if the simplex became as small as asked for; "false" if the minimization
/// ended before that: by the limit of evaluations, by the caller, or because the simplex has grown beyond
/// what numbers can hold.</param>
public sealed record NelderMeadResult(IReadOnlyList<double> Point, double Value, int Evaluations, double SimplexSize,
    bool IsConverged);

/// <summary>
/// Minimizes a function of several variables with the method of Nelder and Mead ("amoeba"): a simplex,
/// i.e. a triangle in two dimensions, is moved downhill by reflecting, expanding and contracting its worst
/// vertex, and shrinks around a minimum.
/// </summary>
/// <remarks>
/// <para>
/// A port of "DeepLearning::NelderMeadOptimizer" of the DeepLearningOpenCpp package (Math/Optimization/
/// NelderMeadOptimizer.h). It makes the same steps with the same arithmetic, so the two evaluate the same
/// points: the coefficients, the conditions of the steps, the order of the vertices, the way a point is
/// moved back into its bounds and the rule for equal values are those of the original.
/// </para>
/// <para>
/// What differs:
/// </para>
/// <list type="bullet">
/// <item>The number of variables is that of the starting point, not a parameter of the type.</item>
/// <item>The number of evaluations can be limited.</item>
/// <item>A value that is not a number counts as the highest possible one, since no comparison would ever
/// move such a vertex. Infinite values are compared like all the others; the original fails if no vertex
/// has a finite value.</item>
/// <item>A simplex that has grown beyond what numbers can hold, as on a function without a lowest value,
/// ends the minimization without convergence; the original fails or does not end there.</item>
/// <item>A starting point with a value that is not a finite number, a lower bound above the upper one
/// and a negative smallest size of the simplex are refused.</item>
/// <item>The state of a run is not kept, so a run can't be saved and continued, and an object can be
/// used by several threads at once. There is no call-back for diagnostics.</item>
/// </list>
/// </remarks>
public sealed class NelderMead
{
    /// <summary>
    /// The reflection coefficient.
    /// </summary>
    public double Rho { get; }

    /// <summary>
    /// The expansion coefficient.
    /// </summary>
    public double Chi { get; }

    /// <summary>
    /// The contraction coefficient.
    /// </summary>
    public double Gamma { get; }

    /// <summary>
    /// The shrinkage coefficient.
    /// </summary>
    public double Sigma { get; }

    /// <summary>
    /// The minimization ends when the longest edge of the simplex is not longer than this.
    /// </summary>
    public double MinSimplexSize { get; }

    /// <summary>
    /// The lowest allowed value of each variable, or "null" if there is none.
    /// </summary>
    public IReadOnlyList<double> LowerBounds { get; init; }

    /// <summary>
    /// The highest allowed value of each variable, or "null" if there is none.
    /// </summary>
    public IReadOnlyList<double> UpperBounds { get; init; }

    /// <summary>
    /// Creates a minimizer with the given coefficients; the defaults are the usual ones.
    /// </summary>
    /// <param name="rho">The reflection coefficient: positive.</param>
    /// <param name="chi">The expansion coefficient: greater than the reflection coefficient.</param>
    /// <param name="gamma">The contraction coefficient: between 0 and 1.</param>
    /// <param name="sigma">The shrinkage coefficient: between 0 and 1.</param>
    /// <param name="minSimplexSize">The length of the longest edge the minimization ends at: not negative.</param>
    public NelderMead(double rho = 1, double chi = 2, double gamma = 0.5, double sigma = 0.5,
        double minSimplexSize = 1e-6)
    {
        if (!(rho > 0 && chi > rho))
            throw new ArgumentException("Rho must be positive and less than chi.", nameof(rho));

        if (!(gamma > 0 && gamma < 1))
            throw new ArgumentOutOfRangeException(nameof(gamma), gamma, "Gamma must be between 0 and 1.");

        if (!(sigma > 0 && sigma < 1))
            throw new ArgumentOutOfRangeException(nameof(sigma), sigma, "Sigma must be between 0 and 1.");

        if (!(minSimplexSize >= 0))
            throw new ArgumentOutOfRangeException(nameof(minSimplexSize), minSimplexSize, "Must not be negative.");

        (Rho, Chi, Gamma, Sigma, MinSimplexSize) = (rho, chi, gamma, sigma, minSimplexSize);
    }

    /// <summary>
    /// Returns the vertices of a regular simplex with edges of the given length
    /// whose first vertex is the given point.
    /// </summary>
    public static double[][] CreateRegularSimplex(IReadOnlyList<double> start, double edgeLength)
    {
        ArgumentNullException.ThrowIfNull(start);
        var n = start.Count;
        var factor = 1 / (n * Math.Sqrt(2));
        var radical = Math.Sqrt(n + 1);
        var p = factor * (n - 1 + radical);
        var q = factor * (radical - 1);
        var result = new double[n + 1][];
        result[0] = start.ToArray();

        for (var vertexId = 1; vertexId < n + 1; vertexId++)
        {
            var vertex = result[vertexId] = start.ToArray();

            for (var i = 0; i < n; i++)
                vertex[i] += i == vertexId - 1 ? edgeLength * p : edgeLength * q;
        }

        return result;
    }

    /// <summary>
    /// Returns the vertices of a simplex whose first vertex is the given point and whose other vertices
    /// lie at the given distance from it, each along another axis.
    /// </summary>
    public static double[][] CreateAxesAlignedSimplex(IReadOnlyList<double> start, double edgeLength)
    {
        ArgumentNullException.ThrowIfNull(start);
        var result = new double[start.Count + 1][];
        result[0] = start.ToArray();

        for (var vertexId = 1; vertexId < result.Length; vertexId++)
        {
            result[vertexId] = start.ToArray();
            result[vertexId][vertexId - 1] += edgeLength;
        }

        return result;
    }

    /// <summary>
    /// Minimizes the given function, starting with a simplex at the given point.
    /// </summary>
    /// <param name="function">The function to minimize. It must not change the point it is given.</param>
    /// <param name="start">The first vertex of the first simplex; it has as many values as the function
    /// has variables.</param>
    /// <param name="edgeLength">The length of the edges of the first simplex.</param>
    /// <param name="regularSimplex">"True" to start with a regular simplex, "false" with one whose edges
    /// at the starting point are parallel to the axes.</param>
    /// <param name="maxEvaluations">The number of evaluations after which no further step is made. It is
    /// looked at before each step, and a step makes up to as many evaluations as the function has
    /// variables, plus two; the vertices of the first simplex are always evaluated.</param>
    /// <param name="stop">Stops the minimization before the next step. As in the original, nothing is
    /// thrown then: what was found so far is returned.</param>
    public NelderMeadResult Minimize(Func<IReadOnlyList<double>, double> function, IReadOnlyList<double> start,
        double edgeLength = 1, bool regularSimplex = true, int maxEvaluations = int.MaxValue,
        CancellationToken stop = default)
    {
        ArgumentNullException.ThrowIfNull(function);
        ArgumentNullException.ThrowIfNull(start);

        if (start.Count == 0)
            throw new ArgumentException("The function must have at least one variable.", nameof(start));

        if (!start.All(double.IsFinite))
            throw new ArgumentException("The starting point must have finite values.", nameof(start));

        if (LowerBounds != null && LowerBounds.Count != start.Count)
            throw new ArgumentException("There must be a lower bound for each variable.", nameof(start));

        if (UpperBounds != null && UpperBounds.Count != start.Count)
            throw new ArgumentException("There must be an upper bound for each variable.", nameof(start));

        if (LowerBounds != null && UpperBounds != null && !LowerBounds.Zip(UpperBounds, (x, y) => x <= y).All(x => x))
            throw new ArgumentException("A lower bound is above its upper bound.", nameof(start));

        if (!double.IsFinite(edgeLength))
            throw new ArgumentOutOfRangeException(nameof(edgeLength), edgeLength, "Not a finite number.");

        var run = new Run(this, function, regularSimplex
            ? CreateRegularSimplex(start, edgeLength)
            : CreateAxesAlignedSimplex(start, edgeLength));

        return run.Minimize(maxEvaluations, stop);
    }

    /// <summary>
    /// Returns the given point after its values were moved into the bounds.
    /// </summary>
    private double[] FulfillConstraints(double[] point)
    {
        for (var i = 0; i < point.Length; i++)
        {
            if (LowerBounds != null && point[i] < LowerBounds[i])
                point[i] = LowerBounds[i];
            else if (UpperBounds != null && point[i] > UpperBounds[i])
                point[i] = UpperBounds[i];
        }

        return point;
    }

    /// <summary>
    /// A minimization in progress.
    /// </summary>
    private sealed class Run
    {
        /// <summary>
        /// The coefficients and the bounds.
        /// </summary>
        private readonly NelderMead _owner;

        /// <summary>
        /// The function to minimize.
        /// </summary>
        private readonly Func<IReadOnlyList<double>, double> _function;

        /// <summary>
        /// The number of variables.
        /// </summary>
        private readonly int _n;

        /// <summary>
        /// The vertices of the current simplex. Their order matters when values are equal.
        /// </summary>
        private readonly double[][] _simplex;

        /// <summary>
        /// The values of the function at the vertices of the current simplex.
        /// </summary>
        private readonly double[] _values;

        /// <summary>
        /// Index of the vertex with the lowest value.
        /// </summary>
        private int _minId = -1;

        /// <summary>
        /// Index of the vertex with the highest value.
        /// </summary>
        private int _maxId = -1;

        /// <summary>
        /// Index of the vertex with the second highest value.
        /// </summary>
        private int _secondMaxId = -1;

        /// <summary>
        /// How many times the function was evaluated.
        /// </summary>
        private int _evaluations;

        /// <summary>
        /// Starts a minimization of the given function with the given first simplex.
        /// </summary>
        public Run(NelderMead owner, Func<IReadOnlyList<double>, double> function, double[][] simplex)
        {
            (_owner, _function, _simplex, _n) = (owner, function, simplex, simplex.Length - 1);
            _values = new double[_n + 1];

            foreach (var vertex in _simplex)
                _owner.FulfillConstraints(vertex);

            for (var i = 0; i < _n + 1; i++)
                _values[i] = Evaluate(_simplex[i]);
        }

        /// <summary>
        /// Returns the value of the function at the given point.
        /// </summary>
        private double Evaluate(double[] point)
        {
            _evaluations++;
            var result = _function(point);

            // No comparison is true for a value that is not a number, so its vertex would never move.
            return double.IsNaN(result) ? double.PositiveInfinity : result;
        }

        /// <summary>
        /// Finds the vertices with the lowest, the highest and the second highest value. Of equal values
        /// the last one is the lowest, the first one the highest.
        /// </summary>
        private void UpdateBasicVertexIndices()
        {
            (_minId, _maxId, _secondMaxId) = (-1, -1, -1);

            for (var i = 0; i < _n + 1; i++)
            {
                var value = _values[i];

                if (_minId < 0 || _values[_minId] >= value)
                    _minId = i;

                if (_maxId < 0 || _values[_maxId] < value)
                    (_secondMaxId, _maxId) = (_maxId, i);
                else if (_secondMaxId < 0 || _values[_secondMaxId] < value)
                    _secondMaxId = i;
            }
        }

        /// <summary>
        /// Puts the given vertex in the place of the one with the highest value. The new vertex becomes
        /// the first one and those before the replaced one move up by one place: this order and
        /// <see cref="UpdateBasicVertexIndices"/> together decide between equal values.
        /// </summary>
        private void ReplaceMaxVertex(double[] vertex, double value)
        {
            for (var i = _maxId; i > 0; i--)
                (_values[i], _simplex[i]) = (_values[i - 1], _simplex[i - 1]);

            (_values[0], _simplex[0]) = (value, vertex);
        }

        /// <summary>
        /// Returns the length of the longest edge of the simplex.
        /// </summary>
        private double GetSimplexSize()
        {
            var result = 0.0;

            for (var i = 0; i < _n + 1; i++)
                for (var j = i + 1; j < _n + 1; j++)
                {
                    var sumOfSquares = 0.0;

                    for (var k = 0; k < _n; k++)
                    {
                        var difference = _simplex[i][k] - _simplex[j][k];
                        sumOfSquares += difference * difference;
                    }

                    result = Math.Max(result, Math.Sqrt(sumOfSquares));
                }

            return result;
        }

        /// <summary>
        /// Returns the centroid of all the vertices but the one with the highest value.
        /// </summary>
        private double[] GetCentroid()
        {
            var result = new double[_n];

            for (var i = 0; i < _n + 1; i++)
            {
                if (i == _maxId)
                    continue;

                for (var k = 0; k < _n; k++)
                    result[k] += _simplex[i][k];
            }

            var factor = 1.0 / _n;

            for (var k = 0; k < _n; k++)
                result[k] *= factor;

            return result;
        }

        /// <summary>
        /// Returns the point on the line through the vertex with the highest value and the given centroid
        /// that the given factor stands for: 1 is the reflection of the vertex at the centroid,
        /// 0 the centroid itself, a negative factor a point between the two.
        /// </summary>
        private double[] Move(double[] centroid, double factor)
        {
            var result = new double[_n];

            for (var k = 0; k < _n; k++)
                result[k] = (1 + factor) * centroid[k] - factor * _simplex[_maxId][k];

            return _owner.FulfillConstraints(result);
        }

        /// <summary>
        /// Moves all the vertices towards the one with the lowest value.
        /// </summary>
        private void Shrink()
        {
            var minVertex = _simplex[_minId];

            for (var i = 0; i < _n + 1; i++)
            {
                if (i == _minId)
                    continue;

                var vertex = new double[_n];

                for (var k = 0; k < _n; k++)
                    vertex[k] = minVertex[k] + _owner.Sigma * (_simplex[i][k] - minVertex[k]);

                _simplex[i] = _owner.FulfillConstraints(vertex);
                _values[i] = Evaluate(_simplex[i]);
            }
        }

        /// <summary>
        /// Makes steps until the simplex is small enough, the limit of evaluations is reached
        /// or the caller stops the minimization.
        /// </summary>
        public NelderMeadResult Minimize(int maxEvaluations, CancellationToken stop)
        {
            double simplexSize;

            // A simplex whose size is not a finite number has run away and will not get small any more.
            while ((simplexSize = GetSimplexSize()) > _owner.MinSimplexSize && double.IsFinite(simplexSize) &&
                   _evaluations < maxEvaluations && !stop.IsCancellationRequested)
            {
                UpdateBasicVertexIndices();
                Step();
            }

            UpdateBasicVertexIndices();
            return new NelderMeadResult(_simplex[_minId].ToArray(), _values[_minId], _evaluations, simplexSize,
                simplexSize <= _owner.MinSimplexSize);
        }

        /// <summary>
        /// Makes one step: replaces the vertex with the highest value by a better point of the line
        /// through it and the centroid of the others, or shrinks the simplex if there is none.
        /// </summary>
        private void Step()
        {
            var (minValue, maxValue, secondMaxValue) = (_values[_minId], _values[_maxId], _values[_secondMaxId]);
            var centroid = GetCentroid();
            var reflected = Move(centroid, _owner.Rho);
            var reflectedValue = Evaluate(reflected);

            if (minValue <= reflectedValue && reflectedValue < secondMaxValue)
            {
                ReplaceMaxVertex(reflected, reflectedValue);
                return;
            }

            if (reflectedValue < minValue)
            {
                var expanded = Move(centroid, _owner.Rho * _owner.Chi);
                var expandedValue = Evaluate(expanded);

                if (expandedValue < reflectedValue)
                    ReplaceMaxVertex(expanded, expandedValue);
                else
                    ReplaceMaxVertex(reflected, reflectedValue);

                return;
            }

            // The reflected point is not better than the second worst vertex.
            var isOutside = reflectedValue < maxValue;
            var contracted = Move(centroid, isOutside ? _owner.Rho * _owner.Gamma : -_owner.Gamma);
            var contractedValue = Evaluate(contracted);

            if (isOutside ? contractedValue <= reflectedValue : contractedValue < maxValue)
                ReplaceMaxVertex(contracted, contractedValue);
            else
                Shrink();
        }
    }
}
