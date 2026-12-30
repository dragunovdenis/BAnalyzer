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

namespace BAnalyzer.Utils;

/// <summary>
/// Finds the range a value axis has to cover, so that everything visible in the time frame of a chart fits into it.
/// </summary>
public static class VisibleRange
{
    /// <summary>
    /// Free space above and below the values, relative to the difference between the highest and the lowest one.
    /// </summary>
    private const double Margin = 0.05;

    /// <summary>
    /// Free space above and below a single value, relative to that value.
    /// </summary>
    private const double SingleValueMargin = 0.001;

    /// <summary>
    /// Returns the range of the values visible in the given time frame including some free space,
    /// or "null" if there are none.
    /// </summary>
    /// <param name="times">Times of the items (the middle of each) in any order: local times step back
    /// when the clocks are changed in autumn.</param>
    /// <param name="halfWidth">Half of the width of an item, in the units of <paramref name="times"/>.</param>
    /// <param name="frameBegin">Beginning of the time frame.</param>
    /// <param name="frameEnd">End of the time frame.</param>
    /// <param name="getValues">Returns the lowest and the highest value of the item with the given index;
    /// items without values ("NaN") are left out.</param>
    public static (double Low, double High)? Find(double[] times, double halfWidth, double frameBegin, double frameEnd,
        Func<int, (double Low, double High)> getValues)
    {
        var low = double.PositiveInfinity;
        var high = double.NegativeInfinity;

        for (var i = 0; i < times.Length; i++)
        {
            if (times[i] < frameBegin - halfWidth || times[i] > frameEnd + halfWidth)
                continue;

            var (itemLow, itemHigh) = getValues(i);

            if (itemLow < low) low = itemLow;
            if (itemHigh > high) high = itemHigh;
        }

        if (!double.IsFinite(low) || !double.IsFinite(high))
            return null;

        var margin = high > low ? Margin * (high - low) : SingleValueMargin * Math.Abs(high);

        return margin > 0 ? (low - margin, high + margin) : null;
    }
}
