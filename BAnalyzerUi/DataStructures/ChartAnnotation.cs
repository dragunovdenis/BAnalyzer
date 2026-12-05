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

using BAnalyzerCore.DataStructures;

namespace BAnalyzer.DataStructures;

/// <summary>
/// Outcome of a direction prediction displayed on a chart.
/// </summary>
public enum AnnotationOutcome
{
    /// <summary>The predicted candle is not closed yet.</summary>
    Pending,

    /// <summary>The direction was predicted correctly.</summary>
    Hit,

    /// <summary>The direction was predicted incorrectly.</summary>
    Miss,

    /// <summary>The candle closed (almost) flat.</summary>
    Tie,
}

/// <summary>
/// A direction-prediction marker on the price chart.
/// </summary>
/// <param name="Time">UTC time point of the marker (e.g. the middle of the predicted candle).</param>
/// <param name="Price">Price level of the marker.</param>
/// <param name="PredictsUp">"True" for an "up" marker, "false" for a "down" one.</param>
/// <param name="Outcome">Outcome of the prediction (defines the color of the marker).</param>
/// <param name="ToolTip">Text appended to the info-tip of the candle the marker belongs to.</param>
public sealed record ChartAnnotation(DateTime Time, double Price, bool PredictsUp, AnnotationOutcome Outcome, string ToolTip)
{
    /// <summary>
    /// Returns the marker of a prediction of the given <paramref name="candle"/>, placed in the middle of the
    /// candle below it (for an "up" prediction) or above it (for a "down" one).
    /// </summary>
    public static ChartAnnotation ForCandle(KLine candle, bool predictsUp, AnnotationOutcome outcome, string toolTip)
    {
        var offset = 0.3 * (candle.HighPrice - candle.LowPrice) + 1e-4 * candle.ClosePrice;
        return new ChartAnnotation(candle.OpenTime + (candle.CloseTime - candle.OpenTime) / 2,
            predictsUp ? candle.LowPrice - offset : candle.HighPrice + offset, predictsUp, outcome, toolTip);
    }
}
