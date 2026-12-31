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
/// One parameter of a search: the values it can take.
/// </summary>
/// <remarks>
/// The values are those from <see cref="Min"/> to <see cref="Max"/> with <see cref="Decimals"/> decimals.
/// A search works with a coordinate from 0 (the lowest value) to 1 (the highest one) instead, which
/// <see cref="GetValue"/> turns into the nearest value. A coordinate has about 15 significant digits: of a
/// parameter with more values than that, or with values on a logarithmic scale that need more digits, not
/// every value has a coordinate of its own.
/// </remarks>
public sealed record SearchDimension
{
    /// <summary>
    /// The largest number of decimals a value can have.
    /// </summary>
    public const int MaxDecimals = 10;

    /// <summary>
    /// The name of the parameter.
    /// </summary>
    public string Key { get; }

    /// <summary>
    /// The lowest value.
    /// </summary>
    public decimal Min { get; }

    /// <summary>
    /// The highest value.
    /// </summary>
    public decimal Max { get; }

    /// <summary>
    /// The number of decimals of the values.
    /// </summary>
    public int Decimals { get; }

    /// <summary>
    /// "True" if equal distances of the coordinate stand for equal ratios of the values, "false" if they
    /// stand for equal differences. With a logarithmic scale a search looks as closely at the values
    /// from 5 to 10 as at those from 250 to 500.
    /// </summary>
    public bool IsLogarithmic { get; }

    /// <summary>
    /// The difference between two neighbouring values.
    /// </summary>
    public decimal Step { get; }

    /// <summary>
    /// Creates a parameter with the given values.
    /// </summary>
    /// <param name="key">The name of the parameter.</param>
    /// <param name="min">The lowest value; it has no more than the given number of decimals.</param>
    /// <param name="max">The highest value; it has no more than the given number of decimals.</param>
    /// <param name="decimals">The number of decimals of the values, from 0 to <see cref="MaxDecimals"/>.</param>
    /// <param name="isLogarithmic">"True" for a logarithmic scale, which needs positive values.</param>
    public SearchDimension(string key, decimal min, decimal max, int decimals, bool isLogarithmic = false)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        ArgumentOutOfRangeException.ThrowIfNegative(decimals);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(decimals, MaxDecimals);

        if (min > max)
            throw new ArgumentException($"{key}: the lowest value is above the highest one.", nameof(min));

        if (decimal.Round(min, decimals) != min || decimal.Round(max, decimals) != max)
            throw new ArgumentException($"{key}: a bound has more than {decimals} decimals.", nameof(decimals));

        if (isLogarithmic && min <= 0)
            throw new ArgumentException($"{key}: a logarithmic scale needs positive values.", nameof(min));

        (Key, Min, Max, Decimals, IsLogarithmic) = (key, min, max, decimals, isLogarithmic);
        Step = 1m;

        for (var i = 0; i < decimals; i++)
            Step /= 10;

        try
        {
            ValueCount = (max - min) / Step + 1;
        }
        catch (OverflowException)
        {
            throw new ArgumentException($"{key}: the range is too wide for values with {decimals} decimals.",
                nameof(max));
        }
    }

    /// <summary>
    /// "True" if the parameter has a single value.
    /// </summary>
    public bool IsFixed => Min == Max;

    /// <summary>
    /// The number of values.
    /// </summary>
    public decimal ValueCount { get; }

    /// <summary>
    /// The smallest difference between the coordinates of two neighbouring values: that of the two highest
    /// ones. It is 1 for a parameter with a single value.
    /// </summary>
    public double CoordinateStep
    {
        get
        {
            if (IsFixed)
                return 1;

            if (!IsLogarithmic)
                return (double)(Step / (Max - Min));

            // The logarithm of the ratio of the two highest values; it is that ratio less 1 where the ratio
            // is too close to 1 for the logarithm to tell.
            var ratio = (double)(Step / Max);
            return (ratio < 1e-8 ? ratio : -Math.Log(1 - ratio)) / Math.Log((double)Max / (double)Min);
        }
    }

    /// <summary>
    /// Returns "true" if the given value is one of the values of the parameter.
    /// </summary>
    public bool Contains(decimal value) => value >= Min && value <= Max && Round(value) == value;

    /// <summary>
    /// Returns the given number with the decimals of the values; a half is rounded away from zero.
    /// </summary>
    public decimal Round(decimal value) => decimal.Round(value, Decimals, MidpointRounding.AwayFromZero);

    /// <summary>
    /// Returns the value nearest to the given coordinate. A coordinate below 0 or above 1 gives the lowest
    /// or the highest value.
    /// </summary>
    public decimal GetValue(double coordinate)
    {
        if (IsFixed || !(coordinate > 0))
            return Min;

        if (coordinate >= 1)
            return Max;

        var raw = IsLogarithmic
            ? (decimal)((double)Min * Math.Pow((double)Max / (double)Min, coordinate))
            : Min + (decimal)coordinate * (Max - Min);
        return Math.Clamp(Round(raw), Min, Max);
    }

    /// <summary>
    /// Returns the coordinate of the given value, from 0 to 1. A value below the lowest or above the highest
    /// one has the coordinate of that one.
    /// </summary>
    public double GetCoordinate(decimal value)
    {
        if (IsFixed || value <= Min)
            return 0;

        if (value >= Max)
            return 1;

        return IsLogarithmic
            ? Math.Log((double)value / (double)Min) / Math.Log((double)Max / (double)Min)
            : (double)((value - Min) / (Max - Min));
    }
}

/// <summary>
/// The parameters of a search: every point of the space is a set of values, one for each parameter.
/// </summary>
/// <remarks>
/// A search moves in the coordinates of the parameters that have more than one value (see
/// <see cref="SearchDimension"/>); the others are not variables of it.
/// </remarks>
public sealed class SearchSpace
{
    /// <summary>
    /// Indices of the parameters with more than one value.
    /// </summary>
    private readonly int[] _free;

    /// <summary>
    /// The parameters.
    /// </summary>
    public IReadOnlyList<SearchDimension> Dimensions { get; }

    /// <summary>
    /// Creates the space of the given parameters, whose names must differ.
    /// </summary>
    public SearchSpace(IReadOnlyList<SearchDimension> dimensions)
    {
        ArgumentNullException.ThrowIfNull(dimensions);

        if (dimensions.Any(x => x == null))
            throw new ArgumentException("A parameter is missing.", nameof(dimensions));

        if (dimensions.Select(x => x.Key).Distinct(StringComparer.Ordinal).Count() != dimensions.Count)
            throw new ArgumentException("Two parameters have the same name.", nameof(dimensions));

        Dimensions = dimensions.ToArray();
        _free = Enumerable.Range(0, Dimensions.Count).Where(x => !Dimensions[x].IsFixed).ToArray();
    }

    /// <summary>
    /// The number of coordinates of a point: that of the parameters with more than one value.
    /// </summary>
    public int CoordinateCount => _free.Length;

    /// <summary>
    /// The number of points of the space. It can be too large for a whole number.
    /// </summary>
    public double Size => Dimensions.Aggregate(1.0, (size, x) => size * (double)x.ValueCount);

    /// <summary>
    /// The smallest difference between the coordinates of two neighbouring values of a parameter;
    /// 1 if no parameter has more than one value.
    /// </summary>
    public double CoordinateStep => _free.Length == 0 ? 1 : _free.Min(x => Dimensions[x].CoordinateStep);

    /// <summary>
    /// Returns "true" if the given values are a point of the space.
    /// </summary>
    public bool Contains(IReadOnlyList<decimal> values) => values != null && values.Count == Dimensions.Count &&
        Enumerable.Range(0, values.Count).All(x => Dimensions[x].Contains(values[x]));

    /// <summary>
    /// Returns the point of the space nearest to the given coordinates (see <see cref="CoordinateCount"/>).
    /// </summary>
    public decimal[] GetValues(IReadOnlyList<double> coordinates)
    {
        ArgumentNullException.ThrowIfNull(coordinates);

        if (coordinates.Count != _free.Length)
            throw new ArgumentException("The number of coordinates is not that of the space.", nameof(coordinates));

        var result = Dimensions.Select(x => x.Min).ToArray();

        for (var i = 0; i < _free.Length; i++)
            result[_free[i]] = Dimensions[_free[i]].GetValue(coordinates[i]);

        return result;
    }

    /// <summary>
    /// Returns the coordinates (see <see cref="CoordinateCount"/>) of the given values, one for each
    /// parameter. Values outside the space get the coordinates of the nearest point of it.
    /// </summary>
    public double[] GetCoordinates(IReadOnlyList<decimal> values)
    {
        ArgumentNullException.ThrowIfNull(values);

        if (values.Count != Dimensions.Count)
            throw new ArgumentException("The number of values is not that of the parameters.", nameof(values));

        return _free.Select(x => Dimensions[x].GetCoordinate(values[x])).ToArray();
    }

    /// <summary>
    /// Returns all the points of the space: the values of the last parameter change fastest, and each
    /// parameter goes from its lowest value to its highest one.
    /// </summary>
    public IEnumerable<decimal[]> Enumerate()
    {
        var current = Dimensions.Select(x => x.Min).ToArray();

        while (true)
        {
            yield return current.ToArray();
            var i = Dimensions.Count - 1;

            // Like a counter: the last parameter that is not at its highest value moves on by a step,
            // and those after it start again.
            for (; i >= 0 && current[i] >= Dimensions[i].Max; i--)
                current[i] = Dimensions[i].Min;

            if (i < 0)
                yield break;

            current[i] += Dimensions[i].Step;
        }
    }

    /// <summary>
    /// Returns the sets of values that differ from the given one in one parameter, by one step up or down:
    /// for each parameter with more than one value the upper neighbour, then the lower one. Of a value
    /// between two values of its parameter, these two are the neighbours. A neighbour whose changed value is
    /// not a value of its parameter is left out; the other values are not looked at, so the neighbours of
    /// values outside the space can be outside of it as well.
    /// </summary>
    public IEnumerable<decimal[]> GetNeighbours(IReadOnlyList<decimal> values)
    {
        ArgumentNullException.ThrowIfNull(values);

        if (values.Count != Dimensions.Count)
            throw new ArgumentException("The number of values is not that of the parameters.", nameof(values));

        foreach (var i in _free)
        {
            var step = Dimensions[i].Step;

            // The values of a parameter are multiples of its step.
            foreach (var neighbour in new[]
                     {
                         decimal.Floor(values[i] / step) * step + step, decimal.Ceiling(values[i] / step) * step - step,
                     })
            {
                if (!Dimensions[i].Contains(neighbour))
                    continue;

                var result = values.ToArray();
                result[i] = neighbour;
                yield return result;
            }
        }
    }
}
