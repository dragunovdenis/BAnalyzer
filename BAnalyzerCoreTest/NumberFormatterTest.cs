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

using BAnalyzerCore.Utils;
using FluentAssertions;

namespace BAnalyzerCoreTest;

/// <summary>
/// Tests of <see cref="NumberFormatter"/>.
/// </summary>
[TestClass]
public class NumberFormatterTest
{
    [TestMethod]
    [DataRow(104321.55, 5, "104322")]
    [DataRow(48055.9, 5, "48056")]
    [DataRow(1530.18, 5, "1530.2")]
    [DataRow(100.0, 5, "100")]
    [DataRow(0.00051234567, 5, "0.00051235")]
    [DataRow(1.5, 5, "1.5")]
    [DataRow(123456.7, 4, "123457")]
    [DataRow(1234.56, 4, "1235")]
    [DataRow(0.0, 5, "0")]
    [DataRow(-12.3456, 4, "-12.35")]
    [DataRow(-1e-20, 5, "0")]
    public void FormatSignificant_NeverUsesTheScientificNotation(double value, int digits, string expected)
    {
        NumberFormatter.FormatSignificant(value, digits).Should().Be(expected);
    }

    [TestMethod]
    [DataRow(48774.75, "48774.75")]
    [DataRow(104321.55, "104321.55")]
    [DataRow(1234567.89, "1234567.89")]
    [DataRow(0.1242, "0.1242")]
    [DataRow(0.00000345, "0.00000345")]
    [DataRow(0.00000001, "0.00000001")]
    [DataRow(48123.12345678, "48123.12345678")]
    [DataRow(1234567.12345678, "1234567.12345678")]
    [DataRow(0.0000000002156, "0.0000000002156")]
    [DataRow(0.000000000000001, "0.000000000000001")]
    [DataRow(100.0, "100")]
    [DataRow(0.0, "0")]
    [DataRow(double.NaN, "NaN")]
    public void FormatExact_KeepsAllTheDigits(double value, string expected)
    {
        NumberFormatter.FormatExact(value).Should().Be(expected);
    }

    [TestMethod]
    public void FormatExact_ReturnsEveryPriceTheWayItIsWritten()
    {
        // Decimal numbers from a millionth to a million, with up to eight decimals.
        var random = new Random(1);

        for (var i = 0; i < 10000; i++)
        {
            var decimals = random.Next(0, 9);
            var price = decimal.Round((decimal)Math.Pow(10, random.NextDouble() * 12 - 6), decimals);

            NumberFormatter.FormatExact((double)price).Should().
                Be(price.ToString("0.########", System.Globalization.CultureInfo.InvariantCulture));
        }
    }
}
