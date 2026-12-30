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

using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace BAnalyzer.Controls;

/// <summary>
/// A box a symbol is selected or typed in.
/// </summary>
public sealed class SymbolComboBox : ComboBox
{
    /// <summary>
    /// Constructor.
    /// </summary>
    public SymbolComboBox()
    {
        IsEditable = true;
        IsTextSearchEnabled = true;
    }

    /// <summary>
    /// Completes the name of the selected symbol. The base class does not do it if the symbol was selected already,
    /// although only a part of its name may be in the box (e.g. "SOL" after the rest has been deleted). A text that
    /// matches no symbol stays: then nothing is selected in the list, while <see cref="Selector.SelectedItem"/> can
    /// still be the symbol selected before.
    /// </summary>
    protected override void OnDropDownClosed(EventArgs e)
    {
        if (SelectedIndex >= 0 && SelectedItem is string symbol && Text != symbol)
        {
            Text = symbol;
            // As after any other choice, so that typing replaces the name.
            (GetTemplateChild("PART_EditableTextBox") as TextBox)?.SelectAll();
        }

        base.OnDropDownClosed(e);
    }
}
