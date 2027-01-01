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

using System.Globalization;

namespace BAnalyzer.Utils;

/// <summary>
/// How the Backtester writes dates, counts and figures.
/// </summary>
internal static class BacktestFormat
{
    /// <summary>
    /// The format of the dates of the period.
    /// </summary>
    public const string DateFormat = "yyyy-MM-dd";

    /// <summary>
    /// Shown instead of a figure that can't be calculated.
    /// </summary>
    public const string NoFigure = "–";

    /// <summary>
    /// Parses a day entered as year-month-day (UTC).
    /// </summary>
    public static bool TryParseDate(string text, out DateTime date) => DateTime.TryParseExact(text?.Trim(),
        DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
        out date);

    /// <summary>
    /// Formats a day as year-month-day.
    /// </summary>
    public static string FormatDate(DateTime date) => date.ToString(DateFormat, CultureInfo.InvariantCulture);

    /// <summary>
    /// Formats a moment with minutes.
    /// </summary>
    public static string FormatMoment(DateTime time) =>
        time.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

    /// <summary>
    /// Formats a count with separators of thousands.
    /// </summary>
    public static string FormatCount(int count) => count.ToString("N0", CultureInfo.InvariantCulture);

    /// <summary>
    /// Formats the given fraction as percent with its sign; a value that is not finite gives a dash.
    /// </summary>
    public static string FormatPercent(double fraction) => double.IsFinite(fraction)
        ? (fraction * 100).ToString("+0.00;-0.00;0.00", CultureInfo.InvariantCulture) + " %" : NoFigure;

    /// <summary>
    /// Formats the given ratio with two decimals; a value that is missing or not finite gives a dash.
    /// </summary>
    public static string FormatRatio(double? ratio) => ratio == null || !double.IsFinite(ratio.Value)
        ? NoFigure : ratio.Value.ToString("0.00", CultureInfo.InvariantCulture);
}
