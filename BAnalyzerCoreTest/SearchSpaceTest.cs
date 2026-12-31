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
/// Tests of <see cref="SearchDimension"/> and <see cref="SearchSpace"/>.
/// </summary>
[TestClass]
public class SearchSpaceTest
{
    /// <summary>
    /// A period on a logarithmic scale.
    /// </summary>
    private static readonly SearchDimension Period = new("period", 2, 500, 0, true);

    /// <summary>
    /// A width with one decimal.
    /// </summary>
    private static readonly SearchDimension Width = new("width", 0.1m, 10m, 1);

    /// <summary>
    /// A level that can be negative, with two decimals.
    /// </summary>
    private static readonly SearchDimension Level = new("level", -1.5m, 0.25m, 2);

    /// <summary>
    /// A parameter with a single value.
    /// </summary>
    private static readonly SearchDimension Fixed = new("fixed", 7, 7, 0);

    /// <summary>
    /// Returns the values of the given parameter, the lowest first.
    /// </summary>
    private static IEnumerable<decimal> GetValues(SearchDimension dimension)
    {
        for (var value = dimension.Min; value <= dimension.Max; value += dimension.Step)
            yield return value;
    }

    [TestMethod]
    public void ValuesHaveTheDecimalsAndStayInTheRange()
    {
        // Arrange
        var random = new Random(3);
        var coordinates = Enumerable.Range(0, 2000).Select(_ => 1.4 * random.NextDouble() - 0.2)
            .Concat([0, 1, double.NaN, double.NegativeInfinity, double.PositiveInfinity]).ToArray();

        foreach (var dimension in new[] { Period, Width, Level, Fixed })
            foreach (var coordinate in coordinates)
            {
                // Act
                var value = dimension.GetValue(coordinate);

                // Assert
                Assert.IsTrue(dimension.Contains(value), $"{dimension.Key}: {coordinate} gives {value}");

                if (!(coordinate > 0))
                    Assert.AreEqual(dimension.Min, value);

                if (coordinate >= 1)
                    Assert.AreEqual(dimension.Max, value);
            }
    }

    [TestMethod]
    public void ValueGrowsWithTheCoordinate()
    {
        foreach (var dimension in new[] { Period, Width, Level })
        {
            // Act
            var values = Enumerable.Range(0, 5001).Select(x => dimension.GetValue(x / 5000.0)).ToArray();

            // Assert: no value is left out either.
            CollectionAssert.AreEqual(values.Order().ToArray(), values);
            CollectionAssert.AreEqual(GetValues(dimension).ToArray(), values.Distinct().ToArray());
        }
    }

    [TestMethod]
    public void CoordinateOfAValueGivesTheValue()
    {
        foreach (var dimension in new[] { Period, Width, Level, Fixed })
        {
            var last = -1.0;

            foreach (var value in GetValues(dimension))
            {
                // Act
                var coordinate = dimension.GetCoordinate(value);

                // Assert
                Assert.AreEqual(value, dimension.GetValue(coordinate));
                Assert.IsTrue(coordinate is >= 0 and <= 1);

                if (!dimension.IsFixed)
                {
                    Assert.IsGreaterThanOrEqualTo(last + dimension.CoordinateStep * (1 - 1e-9), coordinate);
                    last = coordinate;
                }
            }

            Assert.AreEqual(0, dimension.GetCoordinate(dimension.Min - 1));
            Assert.AreEqual(dimension.IsFixed ? 0 : 1, dimension.GetCoordinate(dimension.Max + 1));
        }
    }

    [TestMethod]
    public void LogarithmicScaleStandsForRatios()
    {
        // Act, Assert: the middle of the scale is the geometric mean, and a tenth of it covers the same ratio
        // everywhere (500 / 2 to the power of 0.1 is 1.737).
        Assert.AreEqual(Math.Round(Math.Sqrt(2 * 500)), (double)Period.GetValue(0.5));
        Assert.AreEqual(250.5, (double)new SearchDimension("linear", 1, 500, 0).GetValue(0.5), 0.5);
        Assert.AreEqual(0.1, Period.GetCoordinate(20) - Period.GetCoordinate(20 / 1.7370m), 1e-3);
        Assert.AreEqual(0.1, Period.GetCoordinate(400) - Period.GetCoordinate(400 / 1.7370m), 1e-3);
    }

    [TestMethod]
    public void LargeValuesWithManyDecimalsKeepTheirDigits()
    {
        // Arrange: values with 17 digits, which a floating-point number does not hold.
        var narrow = new SearchDimension("narrow", 999999999, 1000000000, 8);
        var wide = new SearchDimension("wide", 0, 1000000000, 8);

        // Act, Assert
        foreach (var value in new[] { 999999999.12345678m, 999999999.00000001m, 999999999.99999999m })
        {
            Assert.AreEqual(value, narrow.GetValue(narrow.GetCoordinate(value)));
            Assert.AreEqual(1, wide.GetCoordinate(value), 1e-8);
            Assert.IsTrue(wide.Contains(wide.GetValue(wide.GetCoordinate(value))));
        }

        Assert.AreEqual(1e-8, narrow.CoordinateStep, 1e-20);
        Assert.AreEqual(1e-17, wide.CoordinateStep, 1e-29);
        Assert.AreEqual(100000000000000001m, wide.ValueCount);
        Assert.IsGreaterThan(0, new SearchDimension("log", 1, 1000000000, 10, true).CoordinateStep);
    }

    [TestMethod]
    public void NumberOfValuesAndStep()
    {
        // Act, Assert
        Assert.AreEqual(499, Period.ValueCount);
        Assert.AreEqual(100, Width.ValueCount);
        Assert.AreEqual(176, Level.ValueCount);
        Assert.AreEqual(1, Fixed.ValueCount);
        Assert.AreEqual(0.01m, Level.Step);
        Assert.AreEqual(1m, Period.Step);
        Assert.AreEqual(1.0 / 99, Width.CoordinateStep, 1e-12);
        Assert.AreEqual(Math.Log(500.0 / 499) / Math.Log(250), Period.CoordinateStep, 1e-12);
        Assert.IsTrue(Fixed.IsFixed);
        Assert.IsFalse(Width.IsFixed);
    }

    [TestMethod]
    public void ContainsItsValuesOnly()
    {
        // Act, Assert
        Assert.IsTrue(Width.Contains(0.1m));
        Assert.IsTrue(Width.Contains(10.0m));
        Assert.IsTrue(Width.Contains(2.50m));
        Assert.IsFalse(Width.Contains(2.55m));
        Assert.IsFalse(Width.Contains(0m));
        Assert.IsFalse(Width.Contains(10.1m));
        Assert.IsTrue(Level.Contains(-1.5m));
        Assert.IsFalse(Level.Contains(-1.51m));
    }

    [TestMethod]
    public void RefusesWrongParameters()
    {
        // Act, Assert
        Assert.Throws<ArgumentException>(() => new SearchDimension("", 1, 2, 0));
        Assert.Throws<ArgumentException>(() => new SearchDimension("x", 3, 2, 0));
        Assert.Throws<ArgumentException>(() => new SearchDimension("x", 1.5m, 2, 0));
        Assert.Throws<ArgumentException>(() => new SearchDimension("x", 1, 2.25m, 1));
        Assert.Throws<ArgumentException>(() => new SearchDimension("x", 0, 2, 0, true));
        Assert.Throws<ArgumentException>(() => new SearchDimension("x", 1, 2, -1));
        Assert.Throws<ArgumentException>(() => new SearchDimension("x", 1, 2, SearchDimension.MaxDecimals + 1));
        Assert.Throws<ArgumentException>(() => new SearchDimension("x", decimal.MinValue, decimal.MaxValue, 0));
        Assert.Throws<ArgumentException>(() => new SearchDimension("x", 0, 1e20m, 10));
        Assert.Throws<ArgumentException>(() => new SearchSpace([Period, Period]));
        Assert.Throws<ArgumentException>(() => new SearchSpace([Period, null]));
        Assert.Throws<ArgumentNullException>(() => new SearchSpace(null));
    }

    [TestMethod]
    public void ParameterWithOneValueIsNoCoordinate()
    {
        // Arrange
        var space = new SearchSpace([Fixed, Width, new SearchDimension("other", -3, -3, 0), Period]);

        // Act
        var values = space.GetValues([0.5, 1]);
        var coordinates = space.GetCoordinates([7, 10m, -3, 2]);
        var ofOtherValues = space.GetCoordinates([8, 10m, 0, 2]);

        // Assert
        Assert.AreEqual(2, space.CoordinateCount);
        CollectionAssert.AreEqual(new[] { 7, 5.1m, -3, 500 }, values);
        CollectionAssert.AreEqual(new[] { 1.0, 0.0 }, coordinates);
        CollectionAssert.AreEqual(coordinates, ofOtherValues);
    }

    [TestMethod]
    public void SizeAndCoordinatesOfASpace()
    {
        // Arrange
        var space = new SearchSpace([Period, Fixed, Width]);
        var empty = new SearchSpace([]);
        var onlyFixed = new SearchSpace([Fixed]);

        // Act, Assert
        Assert.AreEqual(2, space.CoordinateCount);
        Assert.AreEqual(49900, space.Size);
        Assert.AreEqual(Period.CoordinateStep, space.CoordinateStep);
        Assert.IsTrue(space.Contains([20, 7, 2.5m]));
        Assert.IsFalse(space.Contains([20, 8, 2.5m]));
        Assert.IsFalse(space.Contains([20, 7]));
        Assert.IsFalse(space.Contains(null));
        Assert.Throws<ArgumentException>(() => space.GetValues([0.5]));
        Assert.Throws<ArgumentException>(() => space.GetCoordinates([1, 2]));
        Assert.AreEqual(0, onlyFixed.CoordinateCount);
        Assert.AreEqual(1, onlyFixed.Size);
        Assert.AreEqual(1, onlyFixed.CoordinateStep);
        CollectionAssert.AreEqual(new[] { 7m }, onlyFixed.GetValues([]));
        Assert.AreEqual(1, empty.Size);
        Assert.HasCount(1, empty.Enumerate().ToArray());
    }

    [TestMethod]
    public void EnumeratesEveryPointOnce()
    {
        // Arrange
        var space = new SearchSpace(
            [new SearchDimension("a", 1, 3, 0), Fixed, new SearchDimension("b", -0.2m, 0.1m, 1)]);

        // Act
        var points = space.Enumerate().ToArray();

        // Assert: the last parameter changes fastest.
        var expected = new[] { 1m, 2m, 3m }
            .SelectMany(a => new[] { -0.2m, -0.1m, 0m, 0.1m }.Select(b => new[] { a, 7m, b })).ToArray();
        Assert.AreEqual(space.Size, points.Length);
        Assert.HasCount(expected.Length, points);

        for (var i = 0; i < expected.Length; i++)
            CollectionAssert.AreEqual(expected[i], points[i]);

        Assert.IsTrue(points.All(space.Contains));
    }

    [TestMethod]
    public void NeighboursDifferByOneStepOfOneParameter()
    {
        // Arrange
        var space = new SearchSpace([Period, Fixed, Width]);

        // Act
        var inside = space.GetNeighbours([20, 7, 2.5m]).ToArray();
        var atTheEdge = space.GetNeighbours([500, 7, 0.1m]).ToArray();
        var outside = space.GetNeighbours([600, 9, 2.54m]).ToArray();
        var between = new SearchSpace([Period, Width]).GetNeighbours([317.5m, 10.04m]).ToArray();

        // Assert: the upper neighbour comes first; what is outside of the range of its parameter is left out.
        Assert.HasCount(4, inside);
        CollectionAssert.AreEqual(new[] { 21, 7, 2.5m }, inside[0]);
        CollectionAssert.AreEqual(new[] { 19, 7, 2.5m }, inside[1]);
        CollectionAssert.AreEqual(new[] { 20, 7, 2.6m }, inside[2]);
        CollectionAssert.AreEqual(new[] { 20, 7, 2.4m }, inside[3]);
        Assert.HasCount(2, atTheEdge);
        CollectionAssert.AreEqual(new[] { 499, 7, 0.1m }, atTheEdge[0]);
        CollectionAssert.AreEqual(new[] { 500, 7, 0.2m }, atTheEdge[1]);

        // A value between two values of its parameter has these two as its neighbours.
        Assert.HasCount(2, outside);
        CollectionAssert.AreEqual(new[] { 600, 9, 2.6m }, outside[0]);
        CollectionAssert.AreEqual(new[] { 600, 9, 2.5m }, outside[1]);
        Assert.HasCount(3, between);
        CollectionAssert.AreEqual(new[] { 318, 10.04m }, between[0]);
        CollectionAssert.AreEqual(new[] { 317, 10.04m }, between[1]);
        CollectionAssert.AreEqual(new[] { 317.5m, 10.0m }, between[2]);
    }
}
