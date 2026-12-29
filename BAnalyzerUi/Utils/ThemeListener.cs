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
using ScottPlot.WPF;

namespace BAnalyzer.Utils;

/// <summary>
/// Tells controls that draw with the colors of the theme themselves (such as those with charts) that the theme
/// has changed. Everything else follows the theme through its dynamic resources.
/// </summary>
public static class ThemeListener
{
    /// <summary>
    /// What is to be done when the theme changes.
    /// </summary>
    private static readonly DependencyProperty ActionProperty = DependencyProperty.RegisterAttached("Action",
        typeof(Action), typeof(ThemeListener));

    /// <summary>
    /// Follows a color of the theme: each theme has its own brush, so the value changes with the theme.
    /// </summary>
    private static readonly DependencyProperty BrushProperty = DependencyProperty.RegisterAttached("Brush",
        typeof(object), typeof(ThemeListener), new PropertyMetadata(OnBrushChanged));

    /// <summary>
    /// Calls the given action at once if a theme is loaded, and then whenever the theme changes, for as long as
    /// the element is in use (also while it is hidden). An element can have one action.
    /// </summary>
    /// <param name="element">The element.</param>
    /// <param name="onThemeChanged">The action, usually one that draws the charts of the element again.</param>
    /// <param name="plots">The charts that go on showing the same part of their axes, e.g. what the user has
    /// zoomed to, although the action scales them.</param>
    public static void Attach(FrameworkElement element, Action onThemeChanged, params WpfPlot[] plots)
    {
        element.SetValue(ActionProperty, () =>
        {
            var limits = plots.Select(x => x.Plot.Axes.GetLimits()).ToArray();
            onThemeChanged();

            for (var i = 0; i < plots.Length; i++)
            {
                if (!limits[i].HasArea) // nothing has been shown yet
                    continue;

                plots[i].Plot.Axes.SetLimits(limits[i]);
                plots[i].Refresh();
            }
        });
        element.SetResourceReference(BrushProperty, "BackgroundColor");
    }

    /// <summary>
    /// Handles the change of the followed color.
    /// </summary>
    private static void OnBrushChanged(DependencyObject element, DependencyPropertyChangedEventArgs e)
    {
        // There is no color for a moment while one theme is replaced by the other.
        if (e.NewValue != null)
            (element.GetValue(ActionProperty) as Action)?.Invoke();
    }
}
