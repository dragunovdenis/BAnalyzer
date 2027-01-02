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
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using BAnalyzer.DataStructures;
using BAnalyzer.Interfaces;
using BAnalyzer.Utils;
using ScottPlot;
using ScottPlot.Plottables;
using ScottPlot.WPF;

namespace BAnalyzer.Controls;

/// <summary>
/// Interaction logic for ExchangeChartControl.xaml
/// </summary>
public partial class ExchangeChartControl : ISynchronizableChart
{
    private bool _showVolumePlot = true;

    /// <summary>
    /// If "true" volume plot is visible.
    /// </summary>
    public bool ShowVolumePlot
    {
        get => _showVolumePlot;
        set => SetField(ref _showVolumePlot, value);
    }

    /// <summary>
    /// If "true" the axes of the price and of the volume cover the visible candle-sticks, and are adjusted when
    /// the chart is scrolled. If "false" they cover all the candle-sticks of the chart, also the hidden ones.
    /// </summary>
    public bool FitToVisible { get; set; }

    private string _infoTipString;

    /// <summary>
    /// Field bound to the info-popup.
    /// </summary>
    public string InfoTipString
    {
        get => _infoTipString;
        private set => SetField(ref _infoTipString, value);
    }

    private CandlestickPlot _candlestickPlot;
    private BarPlot _volumePlot;
        
    private ChartData _chartData;

    /// <summary>
    /// Notifies change of dependency property.
    /// </summary>
    private static void OnDependencyPropertyChanged(DependencyObject obj, DependencyPropertyChangedEventArgs args)
    {
        if (obj is ExchangeChartControl chartControl)
            chartControl.OnPropertyChanged(args.Property.Name);
    }

    /// <summary>
    /// Dependency property.
    /// </summary>
    public static readonly DependencyProperty ShowFocusTimeMarkerProperty =
        DependencyProperty.Register(nameof(ShowFocusTimeMarker), typeof(bool),
            typeof(ExchangeChartControl), new PropertyMetadata(OnDependencyPropertyChanged));

    /// <summary>
    /// Determines whether the focus time marker should be visible.
    /// </summary>
    public bool ShowFocusTimeMarker
    {
        get => (bool)GetValue(ShowFocusTimeMarkerProperty);
        set => SetValue(ShowFocusTimeMarkerProperty, value);
    }

    /// <inheritdoc/>
    public bool UpdateInFocusTimeNoBroadcast(double newValue)
    {
        if (SetField(ref _inFocusTime, newValue))
        {
            BuildMainChartTimeMarker();
            MainPlot.Refresh();
            BuildVolumeChartTimeMarker();
            VolPlot.Refresh();
            return true;
        }

        return false;
    }

    /// <inheritdoc/>
    public event Action<object, double> BroadcastInFocusTimeEvent;

    private double _inFocusTime;

    /// <inheritdoc/>
    public double InFocusTime
    {
        get => _inFocusTime;

        set
        {
            if (UpdateInFocusTimeNoBroadcast(value))
                BroadcastInFocusTimeEvent?.Invoke(this, InFocusTime);
        }
    }

    private VerticalLine _mainChartTimeMarker;
    private HorizontalLine _mainChartPriceMarker;
    private VerticalLine _volumeChartTimeMarker;
    
    private double _focusPrice = double.NaN;

    /// <summary>
    /// Current focus price.
    /// </summary>
    private double FocusPrice
    {
        set
        {
            if (SetField(ref _focusPrice, value))
            {
                BuildMainChartPriceMarker();
                MainPlot.Refresh();
            }
        }
    }

    /// <inheritdoc/>
    public event Action<object, double> BroadcastFrameEndEvent;

    /// <summary>
    /// Dependency property.
    /// </summary>
    public static readonly DependencyProperty TimeFrameEndLocalTimeProperty =
        DependencyProperty.Register(nameof(TimeFrameEndLocalTime), typeof(double), typeof(ExchangeChartControl),
            new PropertyMetadata(defaultValue: double.PositiveInfinity, OnDependencyPropertyChanged));

    /// <inheritdoc/>
    public double TimeFrameEndLocalTime
    {
        get => (double)GetValue(TimeFrameEndLocalTimeProperty);
        set
        {
            if (UpdateTimeFrameEndNoBroadcast(value))
                BroadcastFrameEndEvent?.Invoke(this, RegularizeTimeFrameEnd(TimeFrameEndLocalTime));
        }
    }

    /// <inheritdoc/>
    public bool UpdateTimeFrameEndNoBroadcast(double newValue)
    {
        if (!TimeFrameEndLocalTime.Equals(newValue))
        {
            SetValue(TimeFrameEndLocalTimeProperty, newValue);
            SetAxesLimits();
            return true;
        }

        return false;
    }

    /// <summary>
    /// Sets color to the given axis line.
    /// </summary>
    private static void SetColor(AxisLine line)
    {
        if (line == null) return;
        
        line.LineStyle.Color = ScottPlotPalette.ForegroundColor;
        line.LabelStyle.ForeColor = ScottPlotPalette.ForegroundColor;
        line.LabelStyle.BackgroundColor = new Color(0, 0, 0, 0);
    }

    /// <summary>
    /// Builds time marker on the main chart.
    /// </summary>
    private void BuildMainChartTimeMarker()
    {
        if (!ShowFocusTimeMarker)
        {
            MainPlot.Plot.PlottableList.Remove(_mainChartTimeMarker);
            _mainChartTimeMarker = null;
            return;
        }

        if (_mainChartTimeMarker != null)
        {
            _mainChartTimeMarker.X = InFocusTime;

            var dt = DateTime.FromOADate(InFocusTime);
            _mainChartTimeMarker.LabelText = $"{dt.ToShortDateString()}/{dt.ToShortTimeString()}";

            if (!MainPlot.Plot.PlottableList.Contains(_mainChartTimeMarker))
                MainPlot.Plot.PlottableList.Add(_mainChartTimeMarker);

            return;
        }

        _mainChartTimeMarker = MainPlot.Plot.Add.VerticalLine(InFocusTime);
        _mainChartTimeMarker.Axes.XAxis = MainPlot.Plot.Axes.Bottom;
        _mainChartTimeMarker.IsVisible = true;
        _mainChartTimeMarker.Axes.XAxis = MainPlot.Plot.Axes.Bottom;
        _mainChartTimeMarker.LabelOppositeAxis = true;
        _mainChartTimeMarker.LineWidth = 1;
        _mainChartTimeMarker.LabelOffsetY = 9;
        SetColor(_mainChartTimeMarker);
    }

    /// <summary>
    /// Builds price marker on the main chart.
    /// </summary>
    private void BuildMainChartPriceMarker()
    {
        if (double.IsNaN(_focusPrice))
        {
            MainPlot.Plot.PlottableList.Remove(_mainChartPriceMarker);
            _mainChartPriceMarker = null;
            return;
        }

        if (_mainChartPriceMarker != null)
        {
            _mainChartPriceMarker.Y = _focusPrice;
            _mainChartPriceMarker.LabelText = $"{DataFormatter.FloatToCompact(_focusPrice)} USDT";
            if (!MainPlot.Plot.PlottableList.Contains(_mainChartPriceMarker))
                MainPlot.Plot.PlottableList.Add(_mainChartPriceMarker);

            return;
        }

        _mainChartPriceMarker = MainPlot.Plot.Add.HorizontalLine(_focusPrice);
        _mainChartPriceMarker.Axes.YAxis = MainPlot.Plot.Axes.Right;
        _mainChartPriceMarker.LineWidth = 1;
        SetColor(_mainChartPriceMarker);
    }

    /// <summary>
    /// Builds focus markers on the main chart.
    /// </summary>
    private void ProcessMarkersOnMainChart()
    {
        BuildMainChartTimeMarker();
        BuildMainChartPriceMarker();
    }

    /// <summary>
    /// Builds focus marker on the volume chart.
    /// </summary>
    private void BuildVolumeChartTimeMarker()
    {
        if (_volumeChartTimeMarker != null)
        {
            _volumeChartTimeMarker.X = InFocusTime;
            if (!VolPlot.Plot.PlottableList.Contains(_volumeChartTimeMarker))
                VolPlot.Plot.PlottableList.Add(_volumeChartTimeMarker);
            
            return;
        }

        if (!ShowFocusTimeMarker)
            return;

        _volumeChartTimeMarker = VolPlot.Plot.Add.VerticalLine(InFocusTime);
        _volumeChartTimeMarker.LineWidth = 1;
        SetColor(_volumeChartTimeMarker);
    }

    private readonly Color _indicatorColor = Color.FromColor(System.Drawing.Color.Blue).WithAlpha(0.25);

    /// <summary>
    /// Builds candle-sticks chart based on the given data.
    /// </summary>
    private CandlestickPlot BuildCandleSticks(ChartData chartData)
    {
        MainPlot.Plot.Clear();

        if (chartData == null || chartData.Sticks.Length == 0)
        {
            MainPlot.Refresh();
            return null;
        }

        var result = MainPlot.Plot.Add.Candlestick(chartData.Sticks);
        result.Axes.YAxis = MainPlot.Plot.Axes.Right;
        MainPlot.Plot.Axes.AutoScale();

        var timeline = chartData.Times;

        foreach (var changePt in chartData.PriceIndicatorPoints)
            MainPlot.Plot.Add.HorizontalSpan(timeline[Math.Max(changePt - 1, 0)],
                timeline[Math.Min(changePt + 1, timeline.Count - 1)], color: _indicatorColor);

        BuildAnnotations();
        ProcessMarkersOnMainChart();
        
        return result;
    }

    /// <summary>
    /// Width of the lines of the annotation markers that are only outlined.
    /// </summary>
    private const float AnnotationLineWidth = 2;

    /// <summary>
    /// Size of the labels next to the annotation markers.
    /// </summary>
    private const float AnnotationLabelSize = 12;

    /// <summary>
    /// Distance of the labels from the middle of the annotation markers, as a part of the size of the markers.
    /// </summary>
    private const float AnnotationLabelDistance = 0.6f;

    private IReadOnlyList<ChartAnnotation> _annotations = [];

    /// <summary>
    /// Sets the prediction markers displayed on the price chart (replaces the previous ones).
    /// </summary>
    public void SetAnnotations(IReadOnlyList<ChartAnnotation> annotations)
    {
        _annotations = annotations ?? [];
        UpdatePlots(_chartData);
    }

    /// <summary>
    /// Returns color of the markers of the given outcome.
    /// </summary>
    private static Color GetAnnotationColor(AnnotationOutcome outcome) => outcome switch
    {
        AnnotationOutcome.Hit => Colors.DeepSkyBlue,
        AnnotationOutcome.Miss => Colors.Orange,
        _ => Colors.Gray,
    };

    /// <summary>
    /// Returns shape of the markers of the given direction; those without an outcome yet are only outlined.
    /// </summary>
    private static MarkerShape GetAnnotationShape(AnnotationDirection direction, bool isPending) => direction switch
    {
        AnnotationDirection.Up => isPending ? MarkerShape.OpenTriangleUp : MarkerShape.FilledTriangleUp,
        AnnotationDirection.Down => isPending ? MarkerShape.OpenTriangleDown : MarkerShape.FilledTriangleDown,
        AnnotationDirection.Sideways => isPending ? MarkerShape.OpenDiamond : MarkerShape.FilledDiamond,
        _ => isPending ? MarkerShape.OpenCircle : MarkerShape.FilledCircle,
    };

    /// <summary>
    /// Returns position of the given annotation on the time axis.
    /// </summary>
    private static double GetPlotTime(ChartAnnotation annotation) => annotation.Time.ToLocalTime().ToOADate();

    /// <summary>
    /// Returns index of the candle-stick whose annotation is at the given point, or "-1" if there is none.
    /// </summary>
    private int GetAnnotatedStickId(double time, double price)
    {
        if (_annotations.Count == 0)
            return -1;

        var (xAxis, yAxis) = (MainPlot.Plot.Axes.Bottom, MainPlot.Plot.Axes.Right);
        var pointer = MainPlot.Plot.GetPixel(new Coordinates(time, price), xAxis, yAxis);

        foreach (var annotation in _annotations)
        {
            var position = new Coordinates(GetPlotTime(annotation), annotation.Price);
            var pixel = MainPlot.Plot.GetPixel(position, xAxis, yAxis);

            if (Math.Abs(pixel.X - pointer.X) <= annotation.Size && Math.Abs(pixel.Y - pointer.Y) <= annotation.Size)
                return _chartData.GetStickId(position.X);
        }

        return -1;
    }

    /// <summary>
    /// Adds the annotation markers to the main plot.
    /// </summary>
    private void BuildAnnotations()
    {
        if (_annotations.Count == 0)
            return;

        foreach (var group in _annotations.GroupBy(x => (x.Direction, x.Outcome, x.Size)))
        {
            var markers = MainPlot.Plot.Add.Markers(group.Select(GetPlotTime).ToArray(),
                group.Select(x => x.Price).ToArray(),
                GetAnnotationShape(group.Key.Direction, group.Key.Outcome == AnnotationOutcome.Pending),
                group.Key.Size, GetAnnotationColor(group.Key.Outcome));
            markers.Axes.YAxis = MainPlot.Plot.Axes.Right;
            markers.MarkerStyle.LineWidth = AnnotationLineWidth;
        }

        foreach (var annotation in _annotations.Where(x => !string.IsNullOrEmpty(x.Label)))
        {
            var label = MainPlot.Plot.Add.Text(annotation.Label, GetPlotTime(annotation), annotation.Price);
            label.Axes.YAxis = MainPlot.Plot.Axes.Right;
            label.LabelFontColor = GetAnnotationColor(annotation.Outcome);
            label.LabelFontSize = AnnotationLabelSize;
            label.LabelAlignment = annotation.IsBelow ? Alignment.UpperCenter : Alignment.LowerCenter;
            label.OffsetY = (annotation.IsBelow ? AnnotationLabelDistance : -AnnotationLabelDistance) * annotation.Size;
        }

        MainPlot.Plot.Axes.AutoScale();
    }

    /// <summary>
    /// Returns tool-tips of the annotations that belong to the given candle-stick.
    /// </summary>
    private string GetAnnotationToolTip(OHLC stick)
    {
        if (_annotations.Count == 0)
            return null;

        var halfSpan = 0.5 * stick.TimeSpan.TotalDays;
        var center = stick.DateTime.ToOADate();
        var tips = _annotations.Where(x => Math.Abs(GetPlotTime(x) - center) < halfSpan)
            .Select(x => x.ToolTip).Where(x => !string.IsNullOrEmpty(x)).ToArray();

        return tips.Length > 0 ? string.Join("\n", tips) : null;
    }

    /// <summary>
    /// Builds volume bar chart based on the given data.
    /// </summary>
    private BarPlot BuildVolumeChart(ChartData chartData)
    {
        if (!ShowVolumePlot)
            return null;

        VolPlot.Plot.Clear();

        if (chartData?.TradeVolumeData == null)
        {
            VolPlot.Refresh();
            return null;
        }

        var sticks = chartData.Sticks;
        var result = VolPlot.Plot.Add.Bars(sticks.Select(x => x.DateTime.ToOADate()).ToList(),
            chartData.TradeVolumeData);
        result.Axes.YAxis = VolPlot.Plot.Axes.Right;

        var startTimeOa = chartData.MinStickTime;
        var endTimeOa = chartData.MaxStickTime;
        var barWidth = ((endTimeOa - startTimeOa) / result.Bars.Count()) * 0.8;

        var barId = 0;
        foreach (var bar in result.Bars)
        {
            bar.Size = barWidth;
            var stick = sticks[barId++];
            bar.FillColor = stick.IsGreen()
                ? Color.FromColor(System.Drawing.Color.DarkCyan)
                : Color.FromColor(System.Drawing.Color.Red);

            bar.LineWidth = 0;
        }

        var timeline = chartData.Times;

        foreach (var changePt in chartData.VolumeIndicatorPoints)
            VolPlot.Plot.Add.HorizontalSpan(timeline[Math.Max(changePt - 1, 0)],
                timeline[Math.Min(changePt + 1, timeline.Count - 1)], color: _indicatorColor);

        ScottPlot.TickGenerators.NumericAutomatic volumeTicksGenerator = new()
        {
            LabelFormatter = DataFormatter.FloatToCompact
        };

        VolPlot.Plot.Axes.Right.TickGenerator = volumeTicksGenerator;

        ScottPlot.TickGenerators.NumericAutomatic voidTicksGenerator = new()
        {
            LabelFormatter = _ => ""
        };

        VolPlot.Plot.Axes.Bottom.TickGenerator = voidTicksGenerator;
        VolPlot.Plot.Axes.AutoScale();

        BuildVolumeChartTimeMarker();

        return result;
    }

    /// <summary>
    /// Returns value of the end of time frame clamped to its "conservative" limits.
    /// </summary>
    private double RegularizeTimeFrameEnd(double notRegularizedTimeFrameEnd)
    {
        if (_chartData == null)
            return notRegularizedTimeFrameEnd;

        return TimeFrameLimits.LimitEnd(notRegularizedTimeFrameEnd, _chartData.TimeFrameDurationOad,
            _chartData.MinStickTime, _chartData.MaxStickTime, _chartData.EndsWithNewest || _chartData.MaxStickTimeIsNow);
    }

    /// <summary>
    /// Set axes limits for both plots.
    /// </summary>
    private void SetAxesLimits()
    {
        if (_chartData == null)
            return;

        var localFrameEnd = double.IsPositiveInfinity(TimeFrameEndLocalTime) ? _chartData.MaxStickTime : TimeFrameEndLocalTime;

        var localFrameBegin = localFrameEnd - _chartData.TimeFrameDurationOad;

        if (FitToVisible)
            FitValueAxes(localFrameBegin, localFrameEnd);

        VolPlot.Plot.Axes.SetLimitsX(localFrameBegin, localFrameEnd);
        VolPlot.Refresh();

        MainPlot.Plot.Axes.SetLimitsX(localFrameBegin, localFrameEnd);
        MainPlot.Refresh();
    }

    /// <summary>
    /// Fits the axes of the price and of the volume to what is visible in the given time frame.
    /// </summary>
    private void FitValueAxes(double frameBegin, double frameEnd)
    {
        if (_chartData.FindPriceRange(frameBegin, frameEnd) is { } prices)
            MainPlot.Plot.Axes.SetLimitsY(prices.Low, prices.High, MainPlot.Plot.Axes.Right);

        if (ShowVolumePlot && _chartData.FindVolumeRange(frameBegin, frameEnd) is { } volumes)
            VolPlot.Plot.Axes.SetLimitsY(volumes.Low, volumes.High, VolPlot.Plot.Axes.Right);
    }

    /// <summary>
    /// Updates plots based on the given chart data and shows the given annotations instead of the previous ones.
    /// </summary>
    public void UpdatePlots(ChartData chartData, IReadOnlyList<ChartAnnotation> annotations)
    {
        _annotations = annotations ?? [];
        UpdatePlots(chartData);
    }

    /// <summary>
    /// Updates plots based on the current chart data.
    /// </summary>
    public void UpdatePlots(ChartData chartData)
    {
        _chartData = chartData;
        ScottPlotPalette.LoadColors();
        _candlestickPlot = BuildCandleSticks(_chartData);
        _volumePlot = BuildVolumeChart(_chartData);

        if (!PlotDragInProgress)
            TimeFrameEndLocalTime = RegularizeTimeFrameEnd(TimeFrameEndLocalTime);

        SetAxesLimits();
        ApplyColorPalettes();
    }
        
    /// <summary>
    /// Constructor.
    /// </summary>
    public ExchangeChartControl()
    {
        InitializeComponent();
        InitializePlots();
        ThemeListener.Attach(this, () => UpdatePlots(_chartData));
    }

    /// <summary>
    /// Applies current color palette to all the plots.
    /// </summary>
    private void ApplyColorPalettes()
    {
        ScottPlotPalette.Apply(MainPlot.Plot);
        ScottPlotPalette.Apply(VolPlot.Plot);
        SetColor(_mainChartPriceMarker);
        SetColor(_mainChartTimeMarker);
        SetColor(_volumeChartTimeMarker);
        MainPlot.Refresh();
        VolPlot.Refresh();
    }

    /// <summary>
    /// Mouse-move event handler for the main plot.
    /// </summary>
    private void MainPlot_MouseMove(object sender, MouseEventArgs e)
    {
        DisplayTipInfo(InfoTip, MainPlot, _candlestickPlot, _chartData,
            (t, p) => _chartData.GetStickId(t, p) is var id and >= 0 ? id : GetAnnotatedStickId(t, p), e,
            showBelowPointer: true);
    }

    /// <summary>
    /// Mouse-move event handle for the volume plot.
    /// </summary>
    private void VolPlot_MouseMove(object sender, MouseEventArgs e)
    {
        DisplayTipInfo(InfoTip, VolPlot, _volumePlot, _chartData,
            (t, p) => _chartData.GetVolumeBarId(t, p), e, showBelowPointer: false);
    }

    /// <summary>
    /// Visualizes tip information of the corresponding popup control.
    /// </summary>
    private void DisplayTipInfo(Popup popup, WpfPlot plot, IPlottable chart, ChartData data,
        Func<double, double, int> stickIdExtractor, MouseEventArgs e, bool showBelowPointer)
    {
        if (chart == null || data == null)
        {
            popup.IsOpen = false;
            return;
        }

        var pixel = plot.GetPlotPixelPosition(e);
        var dataPt = plot.Plot.GetCoordinates(pixel, xAxis: chart.Axes.XAxis, yAxis: chart.Axes.YAxis);

        if (_startDragPixel.HasValue)
        {
            var start = _startDragPixel.Value;
            var offset = new PixelOffset(start.X - pixel.X, 0);
            MainPlot.Plot.Axes.Pan(offset);
            VolPlot.Plot.Axes.Pan(offset);
            _startDragPixel = pixel;
            TimeFrameEndLocalTime = plot.Plot.Axes.GetLimits().Right;
        }

        // The price is read anew, because scrolling can have changed the price axis.
        if (plot == MainPlot)
            FocusPrice = plot.Plot.GetCoordinates(pixel, xAxis: chart.Axes.XAxis, yAxis: chart.Axes.YAxis).Y;

        InFocusTime = dataPt.X;

       var stickId = stickIdExtractor(dataPt.X, dataPt.Y);

        if (stickId < 0)
        {
            popup.IsOpen = false;
            return;
        }

        var stick = data.Sticks[stickId];
        var volume = data.TradeVolumeData != null ? DataFormatter.FloatToCompact(data.TradeVolumeData[stickId]) : "N/A";

        InfoTipString = $"{stick.DateTime.ToShortDateString()}/{stick.DateTime.ToShortTimeString()}\n" +
                        $"O: {stick.Open:0.#####} USDT\n" +
                        $"C: {stick.Close:0.#####} USDT\n" +
                        $"L: {stick.Low:0.#####} USDT\n" +
                        $"H: {stick.High:0.#####} USDT\n" +
                        $"V: {volume} USDT";

        var annotationTip = GetAnnotationToolTip(stick);

        if (annotationTip != null)
            InfoTipString += "\n" + annotationTip;

        var position = e.GetPosition(plot);
        popup.PlacementTarget = plot;
        popup.HorizontalOffset = position.X + 20;
        popup.VerticalOffset = position.Y + (showBelowPointer ? 20 : -110);

        if (!popup.IsOpen) popup.IsOpen = true;
    }

    /// <summary>
    /// Initializes plot controls.
    /// </summary>
    private void InitializePlots()
    {
        MainPlot.UserInputProcessor.Disable();
        MainPlot.Plot.Axes.Left.SetTicks([], []);
        MainPlot.Plot.Axes.DateTimeTicksBottom();

        VolPlot.UserInputProcessor.Disable();
        VolPlot.Plot.Axes.Left.SetTicks([], []);
        VolPlot.Plot.Axes.Bottom.SetTicks([], []);

        var padding = new PixelPadding(40, 70, 40, 12);
        MainPlot.Plot.Layout.Fixed(padding);
        padding.Top = 0;
        padding.Bottom = 10;
        VolPlot.Plot.Layout.Fixed(padding);
    }

    private Pixel? _startDragPixel = null;

    /// <summary>
    /// "True" if the plot dragging is in progress.
    /// </summary>
    private bool PlotDragInProgress => _startDragPixel.HasValue;

    /// <summary>
    /// Mouse leave event handler of the main plot.
    /// </summary>
    private void MainPlot_OnMouseLeave(object sender, MouseEventArgs e)
    {
        FocusPrice = double.NaN;
        InfoTip.IsOpen = false;
        _startDragPixel = null;
    }

    /// <summary>
    /// Mouse leave event handler of the volume plot.
    /// </summary>
    private void VolumePlot_OnMouseLeave(object sender, MouseEventArgs e)
    {
        InfoTip.IsOpen = false;
        _startDragPixel = null;
    }

    /// <summary>
    /// Shared "mouse down" event handler for the two plots.
    /// </summary>
    private void Plots_OnMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left)
            _startDragPixel = MainPlot.GetPlotPixelPosition(e);
    }

    /// <summary>
    /// Shared "mouse up" event handler for the two plots.
    /// </summary>
    private void Plots_OnMouseUp(object sender, MouseButtonEventArgs e)
    {
        _startDragPixel = null;
        TimeFrameEndLocalTime = RegularizeTimeFrameEnd(TimeFrameEndLocalTime);
        SetAxesLimits();
    }
}