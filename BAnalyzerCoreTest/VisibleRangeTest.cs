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

using BAnalyzer.Utils;

namespace BAnalyzerCoreTest;

[TestClass]
public class VisibleRangeTest
{
    private const double HalfWidth = 0.4;

    /// <summary>
    /// Returns the range for the items at 0, 1, 2 ... with the given values.
    /// </summary>
    private static (double Low, double High)? Find(double begin, double end,
        params (double Low, double High)[] values) =>
        VisibleRange.Find(Enumerable.Range(0, values.Length).Select(x => (double)x).ToArray(),
            HalfWidth, begin, end, x => values[x]);

    /// <summary>
    /// Checks the given range; the margin is a twentieth of the difference between the two values.
    /// </summary>
    private static void AssertCovers(double low, double high, (double Low, double High)? range)
    {
        Assert.IsNotNull(range);
        Assert.AreEqual(low - 0.05 * (high - low), range.Value.Low, 1e-9);
        Assert.AreEqual(high + 0.05 * (high - low), range.Value.High, 1e-9);
    }

    [TestMethod]
    public void OnlyTheItemsInTheFrameCount() =>
        AssertCovers(8, 14, Find(1.5, 3.5, (1, 100), (1, 100), (10, 14), (8, 12), (1, 100)));

    [TestMethod]
    public void ItemVisibleInPartCounts()
    {
        AssertCovers(5, 14, Find(1.3, 2.5, (1, 100), (5, 9), (10, 14), (1, 100)));
        AssertCovers(8, 20, Find(1.5, 2.7, (1, 100), (1, 100), (8, 9), (10, 20)));
    }

    [TestMethod]
    public void NeighborThatOnlyTouchesTheFrameDoesNotCount() =>
        // The frame of a chart ends in the middle between two items, but for the rounding of the numbers.
        AssertCovers(10, 14, Find(1.5 - 1e-9, 2.5 + 1e-9, (1, 100), (1, 100), (10, 14), (1, 100)));

    [TestMethod]
    public void FrameLargerThanTheDataCoversEverything() =>
        AssertCovers(1, 9, Find(-10, 10, (4, 9), (1, 3)));

    [TestMethod]
    public void TimesMayStepBackAsWhenTheClocksAreChanged()
    {
        // Arrange: the items at 2 and 3 are there twice
        double[] times = [0, 1, 2, 3, 2, 3, 4, 5];
        (double, double)[] values = [(1, 100), (1, 100), (10, 14), (11, 12), (8, 13), (12, 20), (1, 100), (1, 100)];

        // Act and assert
        AssertCovers(8, 20, VisibleRange.Find(times, HalfWidth, 1.5, 3.5, x => values[x]));
        AssertCovers(8, 14, VisibleRange.Find(times, HalfWidth, 1.5, 2.5, x => values[x]));
        AssertCovers(11, 20, VisibleRange.Find(times, HalfWidth, 2.5, 3.5, x => values[x]));
    }

    [TestMethod]
    public void MissingValuesAreLeftOut() =>
        AssertCovers(8, 14, Find(-0.5, 2.5, (10, 14), (double.NaN, double.NaN), (8, 12)));

    [TestMethod]
    public void NothingVisibleGivesNoRange()
    {
        Assert.IsNull(Find(-1, 1));
        Assert.IsNull(Find(5, 9, (1, 2), (3, 4)));
        Assert.IsNull(Find(-9, -5, (1, 2), (3, 4)));
        Assert.IsNull(Find(-1, 1, (double.NaN, double.NaN)));
        Assert.IsNull(Find(-1, 1, (0, 0)));
    }

    [TestMethod]
    public void SingleValueGetsSomeSpace()
    {
        // Act
        var range = Find(-1, 1, (100, 100));

        // Assert
        Assert.IsNotNull(range);
        Assert.IsTrue(range.Value.Low < 100 && range.Value.High > 100);
    }
}
