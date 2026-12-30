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
/// Checks the text of the boxes a symbol is selected or typed in.
/// </summary>
public static class SymbolInput
{
    /// <summary>
    /// Says what is wrong with the given text or returns "null" if it is that of the selected symbol. A text that
    /// matches no symbol leaves the symbol selected before, which is not what the box shows. The text is quoted as it
    /// is, because a blank can be what keeps it from matching.
    /// </summary>
    /// <param name="text">The text in the box.</param>
    /// <param name="selectedSymbol">The selected symbol; "null" if there is none.</param>
    public static string GetProblem(string text, string selectedSymbol) =>
        string.Equals(text?.Trim() ?? string.Empty, selectedSymbol, StringComparison.OrdinalIgnoreCase) ? null :
            $"\"{text}\" is not in the list of symbols: select one of them.";
}
