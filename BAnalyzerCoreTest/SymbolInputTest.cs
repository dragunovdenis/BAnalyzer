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
public class SymbolInputTest
{
    [TestMethod]
    [DataRow("BTCUSDT")]
    [DataRow("btcusdt")]
    [DataRow(" BTCUSDT ")]
    public void AcceptsTheTextOfTheSelectedSymbol(string text) =>
        Assert.IsNull(SymbolInput.GetProblem(text, "BTCUSDT"));

    [TestMethod]
    [DataRow("XYZUSDT", "XRPUSDT", "XYZUSDT", DisplayName = "Typed, XRP was selected on the way")]
    [DataRow("SOLUSD", "SOLUSDT", "SOLUSD", DisplayName = "Not complete")]
    [DataRow("xyz", null, "xyz", DisplayName = "Nothing is selected")]
    [DataRow("SOLUSDT ", "ETHUSDT", "SOLUSDT ", DisplayName = "Pasted with a blank, which the message shows")]
    [DataRow("", "BTCUSDT", "", DisplayName = "Empty")]
    [DataRow(null, null, "", DisplayName = "No text, nothing is selected")]
    public void RefusesAnyOtherText(string text, string selectedSymbol, string shown) =>
        Assert.AreEqual($"\"{shown}\" is not in the list of symbols: select one of them.",
            SymbolInput.GetProblem(text, selectedSymbol));
}
