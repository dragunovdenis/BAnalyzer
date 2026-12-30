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

using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace BAnalyzer.Controls;

/// <summary>
/// A text that tells what is going on or how an action has ended, if needed in a color of its own.
/// </summary>
public sealed class StatusLine : TextBlock
{
    /// <summary>
    /// Constructor.
    /// </summary>
    public StatusLine() => TextWrapping = TextWrapping.Wrap;

    /// <summary>
    /// Shows the given message ("null": none) in the given color ("null": that of the theme).
    /// </summary>
    public void Show(string message, Brush brush = null)
    {
        Text = message ?? string.Empty;
        TextColor.SetBrush(this, brush);
    }
}
