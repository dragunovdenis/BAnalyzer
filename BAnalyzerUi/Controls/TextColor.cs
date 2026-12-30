//Copyright (c) 2024 Denys Dragunov, dragunovdenis@gmail.com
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
/// Lets a text have a color of its own or, with "null", the color it has without it (that of its style or of its
/// surroundings), which follows the theme.
/// </summary>
public static class TextColor
{
    /// <summary>
    /// Attached property.
    /// </summary>
    public static readonly DependencyProperty BrushProperty = DependencyProperty.RegisterAttached("Brush",
        typeof(Brush), typeof(TextColor), new PropertyMetadata(OnBrushChanged));

    /// <summary>
    /// Returns the color of its own the given text has; "null" if it has none.
    /// </summary>
    public static Brush GetBrush(TextBlock text) => (Brush)text.GetValue(BrushProperty);

    /// <summary>
    /// Gives the given text a color of its own or, with "null", takes it away.
    /// </summary>
    public static void SetBrush(TextBlock text, Brush value) => text.SetValue(BrushProperty, value);

    /// <summary>
    /// Applies the color.
    /// </summary>
    private static void OnBrushChanged(DependencyObject text, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue != null)
            text.SetValue(TextBlock.ForegroundProperty, e.NewValue);
        else
            text.ClearValue(TextBlock.ForegroundProperty);
    }
}
