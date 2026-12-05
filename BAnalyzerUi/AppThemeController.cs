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

namespace BAnalyzer;

/// <summary>
/// Controller to manage application themes
/// </summary>
public static class AppThemeController
{
    private static ResourceDictionary _themeDictionary;

    /// <summary>
    /// Applies theme defined by its uri.
    /// </summary>
    private static void ApplyTheme(Uri newUri)
    {
        if (_themeDictionary != null)
            Application.Current.Resources.MergedDictionaries.Remove(_themeDictionary);

        _themeDictionary = new ResourceDictionary { Source = newUri };
        Application.Current.Resources.MergedDictionaries.Add(_themeDictionary);
    }

    /// <summary>
    /// Applies the built-in dark or light theme.
    /// </summary>
    public static void ApplyTheme(bool darkMode) =>
        ApplyTheme(new Uri(darkMode ? "pack://application:,,,/BAnalyzerUi;component/Themes/Dark.xaml"
            : "pack://application:,,,/BAnalyzerUi;component/Themes/Light.xaml", UriKind.Absolute));
}