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

using BAnalyzer.Utils;
using BAnalyzerCore.DataStructures;
using ScottPlot;

namespace BAnalyzer.DataStructures;

/// <summary>
/// Sticks and price data struct.
/// </summary>
public class ChartData
{
    /// <summary>
    /// Constructor.
    /// </summary>
    public ChartData(OHLC[] sticks, IList<double> tradeVolumeData,
        IList<int> priceIndicatorPoints, IList<int> volumeIndicatorPoints, double timeFrameDurationOad)
    {
        Sticks = sticks;
        TradeVolumeData = tradeVolumeData;
        PriceIndicatorPoints = priceIndicatorPoints;
        VolumeIndicatorPoints = volumeIndicatorPoints;
        _times = sticks.Select(x => x.DateTime.ToOADate()).ToArray();
        TimeFrameDurationOad = timeFrameDurationOad;

        if (Sticks.Length == 0)
            return;

        var halfGranularity = 0.5 * Sticks[0].TimeSpan.TotalDays;

        MinStickTime = _times[0] - halfGranularity;
        MaxStickTime = _times[^1] + halfGranularity;

        MaxStickTimeIsNow = MaxStickTime + halfGranularity > DateTime.Now.ToOADate();
    }

    /// <summary>
    /// Constructor.
    /// </summary>
    public ChartData(IList<KLine> candleStickData,
        IList<int> priceIndicatorPoints, IList<int> volumeIndicatorPoints, double timeFrameDurationOad) :
        this(candleStickData.ToScottPlotCandleSticks(), ToTradeVolumes(candleStickData),
            priceIndicatorPoints, volumeIndicatorPoints, timeFrameDurationOad)
    {}

    /// <summary>
    /// If "true" indicates that the time of the last item
    /// in the collection of "sticks" should be regarded as "now".
    /// </summary>
    public bool MaxStickTimeIsNow { get; }

    /// <summary>
    /// Set to "true" if the data always reaches up to the newest candle-stick its owner has, however old that is.
    /// A chart that shows the end of such data follows the candle-sticks added later. Leave it "false" if only
    /// a part of the history around the visible time frame is loaded.
    /// </summary>
    public bool EndsWithNewest { get; init; }

    /// <summary>
    /// Converter.
    /// </summary>
    public static IList<double> ToTradeVolumes(IList<KLine> candleStickData) =>
        candleStickData.Select(x => x.QuoteVolume).ToArray();

    /// <summary>
    /// Sticks.
    /// </summary>
    public OHLC[] Sticks { get; }

    /// <summary>
    /// Trade volume data for each stick.
    /// </summary>
    public IList<double> TradeVolumeData { get; }

    /// <summary>
    /// Array of stick times in OLEA format.
    /// </summary>
    private readonly double[] _times;

    /// <summary>
    /// Minimal time of the series of candlesticks.
    /// </summary>
    public double MinStickTime { get; } = double.PositiveInfinity;

    /// <summary>
    /// Maximal time of the series of candlesticks.
    /// </summary>
    public double MaxStickTime { get; } = double.NegativeInfinity;

    /// <summary>
    /// Collection of OAD time values for each candle-stick.
    /// </summary>
    public IReadOnlyList<double> Times => _times;

    /// <summary>
    /// Indicator points calculate with respect to price.
    /// </summary>
    public IList<int> PriceIndicatorPoints { get; }

    /// <summary>
    /// Indicator points calculate with respect to trade volume.
    /// </summary>
    public IList<int> VolumeIndicatorPoints { get; }

    /// <summary>
    /// Duration of the displayed time frame in OLE automation Date format.
    /// </summary>
    public double TimeFrameDurationOad { get; }

    /// <summary>
    /// Returns "true" if the current instance was qualified as "valid".
    /// </summary>
    public bool IsValid => Sticks is { Length: > 0 };

    /// <summary>
    /// Returns an "invalid" instance.
    /// </summary>
    public static ChartData CreateInvalid => new([], [], [], 0);

    /// <summary>
    /// Part of its time span a candle-stick covers on a chart; bars of the volume are as wide or, if there are
    /// gaps between the candle-sticks, wider.
    /// </summary>
    private const double DrawnWidth = 0.8;

    /// <summary>
    /// Returns the range of the prices visible in the given time frame including some free space,
    /// or "null" if there are none. Candle-sticks missing on the exchange, whose prices are zero, are left out.
    /// </summary>
    public (double Low, double High)? FindPriceRange(double frameBegin, double frameEnd) =>
        FindRange(frameBegin, frameEnd,
            i => Sticks[i].Low > 0 ? (Sticks[i].Low, Sticks[i].High) : (double.NaN, double.NaN));

    /// <summary>
    /// Returns the range from zero to the highest trade volume visible in the given time frame including
    /// some free space, or "null" if there is no volume.
    /// </summary>
    public (double Low, double High)? FindVolumeRange(double frameBegin, double frameEnd) =>
        TradeVolumeData == null ? null : FindRange(frameBegin, frameEnd, i => (0, TradeVolumeData[i]));

    /// <summary>
    /// Returns the range of the given values of the candle-sticks visible in the given time frame.
    /// </summary>
    private (double Low, double High)? FindRange(double frameBegin, double frameEnd,
        Func<int, (double Low, double High)> getValues) => !IsValid ? null :
        VisibleRange.Find(_times, 0.5 * DrawnWidth * Sticks[0].TimeSpan.TotalDays, frameBegin, frameEnd, getValues);

    /// <summary>
    /// Returns index of a stick that corresponds to the given time-point
    /// in OLE Automation date equivalent format or "-1" if the given time
    /// point falls outside the time-frame of the chart.
    /// </summary>
    internal int GetStickId(double timeOa)
    {
        if (MinStickTime > timeOa || MaxStickTime < timeOa)
            return -1;

        var id = Array.BinarySearch(_times, timeOa);

        if (id >= 0)
            return id;

        var idInverted = ~id;

        if (idInverted == 0)
            return 0;

        if (idInverted == _times.Length)
            return _times.Length - 1;

        return _times[idInverted] - timeOa < timeOa - _times[idInverted - 1] ? idInverted : idInverted - 1;
    }

    /// <summary>
    /// Returns index of a stick that corresponds to the given time-point
    /// in OLE Automation date equivalent format and the given price or "-1"
    /// if such a stick can't be found.
    /// </summary>
    public int GetStickId(double timeOa, double price)
    {
        var preliminaryId = GetStickId(timeOa);

        if (preliminaryId < 0)
            return -1;

        var stick = Sticks[preliminaryId];

        return (stick.Low <= price && stick.High >= price) ? preliminaryId : -1;
    }

    /// <summary>
    /// Returns index of trade volume bar (which coincides with the index of the corresponding stick)
    /// that corresponds to the given time-point in OLE Automation date equivalent format and the given price or "-1"
    /// if such a stick can't be found.
    /// </summary>
    public int GetVolumeBarId(double timeOa, double price)
    {
        if (price <= 0)
            return -1;

        var preliminaryId = GetStickId(timeOa);

        if (preliminaryId < 0)
            return -1;

        var volume = TradeVolumeData[preliminaryId];

        return volume >= price ? preliminaryId : -1;
    }
}