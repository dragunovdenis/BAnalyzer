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
/// Limits the end of the visible time frame of a chart to the available data.
/// </summary>
public static class TimeFrameLimits
{
    /// <summary>
    /// Returns the given end of a time frame moved, if needed, so that the whole frame lies within the data.
    /// <see cref="double.PositiveInfinity"/> means "at the newest data" and makes the frame follow the data added later.
    /// </summary>
    /// <param name="frameEnd">End of the time frame.</param>
    /// <param name="frameDuration">Duration of the time frame.</param>
    /// <param name="dataBegin">Beginning of the available data.</param>
    /// <param name="dataEnd">End of the available data.</param>
    /// <param name="endsWithNewest">"True" if there is nothing newer than the available data;
    /// "false" if newer data exists but has not been loaded.</param>
    public static double LimitEnd(double frameEnd, double frameDuration, double dataBegin, double dataEnd, bool endsWithNewest)
    {
        var result = Math.Max(frameEnd, dataBegin + frameDuration);

        if (result < dataEnd)
            return result;

        return endsWithNewest ? double.PositiveInfinity : dataEnd;
    }
}
