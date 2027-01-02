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
/// Direction a marker on the price chart stands for; it gives the marker its shape and its place.
/// </summary>
public enum AnnotationDirection
{
    /// <summary>The price is expected to rise: a triangle that points up, below the candle.</summary>
    Up,

    /// <summary>The price is expected to fall: a triangle that points down, above the candle.</summary>
    Down,

    /// <summary>The price is expected to stay about the same: a diamond above the candle.</summary>
    Sideways,

    /// <summary>Several predictions contradict each other: a circle above the candle.</summary>
    Mixed,
}

/// <summary>
/// A direction-prediction marker on the price chart.
/// </summary>
/// <param name="Time">UTC time point of the marker (e.g. the middle of the predicted candle).</param>
/// <param name="Price">Price level of the marker.</param>
/// <param name="Direction">Direction that is predicted.</param>
/// <param name="Outcome">Outcome of the prediction (defines the color of the marker).</param>
/// <param name="ToolTip">Text appended to the info-tip of the candle the marker belongs to.</param>
public sealed record ChartAnnotation(DateTime Time, double Price, AnnotationDirection Direction,
    AnnotationOutcome Outcome, string ToolTip)
{
    /// <summary>
    /// Short text next to the marker, on the side away from the candle; "null" if there is none.
    /// </summary>
    public string Label { get; init; }

    /// <summary>
    /// Size of the marker in pixels.
    /// </summary>
    public float Size { get; init; } = 9;

    /// <summary>
    /// "True" if the marker is placed below its candle, "false" if it is above it.
    /// </summary>
    public bool IsBelow => Direction == AnnotationDirection.Up;

    /// <summary>
    /// Returns the moment in the middle of the given <paramref name="candle"/>, where its markers are placed.
    /// </summary>
    public static DateTime GetMiddle(KLine candle) =>
        candle.OpenTime + (candle.CloseTime - candle.OpenTime) / 2;

    /// <summary>
    /// Returns the marker of a prediction of the given <paramref name="candle"/>, placed in the middle of the
    /// candle below it (for an "up" prediction) or above it (for a "down" one).
    /// </summary>
    public static ChartAnnotation ForCandle(KLine candle, bool predictsUp, AnnotationOutcome outcome, string toolTip)
    {
        var offset = 0.3 * (candle.HighPrice - candle.LowPrice) + 1e-4 * candle.ClosePrice;
        return new ChartAnnotation(GetMiddle(candle),
            predictsUp ? candle.LowPrice - offset : candle.HighPrice + offset,
            predictsUp ? AnnotationDirection.Up : AnnotationDirection.Down, outcome, toolTip);
    }
}
