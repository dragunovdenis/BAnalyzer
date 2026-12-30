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

namespace BAnalyzerCore.Utils;

/// <summary>
/// Converts numbers to texts in the invariant culture.
/// </summary>
public static class NumberFormatter
{
    /// <summary>
    /// The number of significant digits a "double" represents exactly.
    /// </summary>
    private const int ExactDigits = 15;

    /// <summary>
    /// Formats the given price with all the digits reported by the exchange (up to 15 significant
    /// ones and up to 15 decimals, which is more than the prices have), without trailing zeros.
    /// </summary>
    public static string FormatExact(double price) => FormatSignificant(price, ExactDigits);

    /// <summary>
    /// Formats the given value with (at least) the given number of significant
    /// digits, in the invariant culture and never in the scientific notation
    /// (which is the way a model reads it most reliably).
    /// </summary>
    /// <remarks>
    /// The standard "G" format does limit the significant digits, but it
    /// switches to the scientific notation as soon as the integer part does
    /// not fit into them ("1.0432E+05" for a price of 104321.55), which is
    /// both longer and less precise than the number itself. Here the integer
    /// part is always reported in full; only the fraction is rounded.
    /// </remarks>
    public static string FormatSignificant(double value, int digits)
    {
        var c = CultureInfo.InvariantCulture;

        if (value == 0 || double.IsNaN(value) || double.IsInfinity(value))
            return value.ToString(c);

        // Position of the leading digit: 0 for 1..9, 2 for 100..999, -1 for 0.1..0.9.
        var magnitude = (int)Math.Floor(Math.Log10(Math.Abs(value)));

        // The "F" format accepts a limited number of decimals; a value that
        // needs more of them is too small to matter in this context.
        var decimals = Math.Clamp(digits - 1 - magnitude, 0, 15);
        var text = value.ToString("F" + decimals.ToString(c), c);

        // The trailing zeros of a fraction carry no information.
        if (text.Contains('.'))
            text = text.TrimEnd('0').TrimEnd('.');

        // A value too small for the decimals at hand must not turn into a "negative zero".
        return text == "-0" ? "0" : text;
    }
}
