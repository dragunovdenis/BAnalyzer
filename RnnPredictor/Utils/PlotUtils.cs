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
using ScottPlot;
using ScottPlot.WPF;

namespace RnnPredictor.Utils;

/// <summary>
/// Helpers shared by the ScottPlot plots of the application.
/// </summary>
public static class PlotUtils
{
    /// <summary>
    /// Clears the plot of the given <paramref name="control"/>, applies the current theme to it
    /// (including the title and the legend) and sets the given title and axis labels.
    /// </summary>
    public static Plot Prepare(WpfPlot control, string title, string xLabel, string yLabel)
    {
        var plot = control.Plot;
        plot.Clear();
        ScottPlotPalette.Apply(plot);
        plot.Title(title);
        plot.XLabel(xLabel);
        plot.YLabel(yLabel);
        plot.Axes.Title.Label.ForeColor = ScottPlotPalette.ForegroundColor;
        plot.Legend.BackgroundColor = ScottPlotPalette.BackgroundColor;
        plot.Legend.FontColor = ScottPlotPalette.ForegroundColor;
        return plot;
    }
}
