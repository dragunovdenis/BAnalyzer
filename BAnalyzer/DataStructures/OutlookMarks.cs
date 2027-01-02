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

using System.Globalization;
using BAnalyzer.Utils;
using BAnalyzerCore.DataStructures;
using BAnalyzerCore.Ollama;

namespace BAnalyzer.DataStructures;

/// <summary>
/// The outlooks of the AI Helper as marks on a price chart.
/// </summary>
/// <remarks>
/// Several models are asked the same at about the same moment, so a mark stands for all the outlooks of one
/// regular run, and shows what most of them said. A run is marked where the first of them was stated, also if some
/// questions were asked again later in the day. An outlook that answered a question of the user has a mark of its
/// own. What falls into the same candle shares one mark.
/// </remarks>
public static class OutlookMarks
{
    /// <summary>
    /// The most outlooks that are listed in the text of a mark.
    /// </summary>
    internal const int MaxListed = 12;

    /// <summary>
    /// The size of a mark in pixels.
    /// </summary>
    private const float Size = 12;

    /// <summary>
    /// The number of candles to each side of its own a mark is kept clear of: as many as its label is wide.
    /// </summary>
    private const int Neighbours = 2;

    /// <summary>
    /// The distance of a mark from the candles, as a part of the range of the prices of the chart.
    /// </summary>
    private const double Distance = 0.04;

    /// <summary>
    /// Returns the horizons of the recorded outlooks for the given coin, the shortest first. Horizons that
    /// differ by the word only, such as a year and twelve months, are one.
    /// </summary>
    /// <param name="records">The recorded outlooks.</param>
    /// <param name="symbol">The trading pair.</param>
    /// <param name="selected">A horizon that is returned in any case, or zero.</param>
    public static IReadOnlyList<OutlookHorizon> GetHorizons(IReadOnlyList<VerdictRecord> records, string symbol,
        TimeSpan selected)
    {
        ArgumentNullException.ThrowIfNull(records);
        var result = new List<OutlookHorizon>();

        if (selected > TimeSpan.Zero)
            result.Add(CreateHorizon(selected));

        foreach (var length in records.Where(x => IsOf(x, symbol)).Select(x => x.Horizon).Distinct().Order())
            if (length > TimeSpan.Zero && !result.Any(x => x.Matches(length)))
                result.Add(CreateHorizon(length));

        return result.OrderBy(x => x.Length).ToArray();
    }

    /// <summary>
    /// Returns the marks of the outlooks for the given coin and horizon that were stated while the given
    /// candles were open.
    /// </summary>
    /// <param name="records">The recorded outlooks.</param>
    /// <param name="symbol">The trading pair of the chart.</param>
    /// <param name="horizon">The horizon.</param>
    /// <param name="candles">The candles of the chart.</param>
    /// <param name="granularity">The size of the candles.</param>
    /// <param name="utcNow">The current time (UTC).</param>
    public static IReadOnlyList<ChartAnnotation> Create(IReadOnlyList<VerdictRecord> records, string symbol,
        TimeSpan horizon, IEnumerable<KLine> candles, TimeGranularity granularity, DateTime utcNow)
    {
        ArgumentNullException.ThrowIfNull(records);
        ArgumentNullException.ThrowIfNull(candles);

        var wanted = CreateHorizon(horizon);
        var outlooks = records.Where(x => IsOf(x, symbol) && wanted.Matches(x.Horizon)).ToArray();

        if (outlooks.Length == 0)
            return [];

        var sticks = candles.Where(x => x != null && !x.IsInvalid()).OrderBy(x => x.OpenTime).ToArray();

        if (sticks.Length == 0)
            return [];

        var times = sticks.Select(x => x.OpenTime).ToArray();
        var distance = Distance * (sticks.Max(x => x.HighPrice) - sticks.Min(x => x.LowPrice));
        var begins = outlooks.Where(x => x.IsRegular).GroupBy(x => x.RegularDay)
            .ToDictionary(x => x.Key.Value, x => x.Min(y => y.MadeUtc));

        return outlooks
            .GroupBy(x => FindCandle(times, granularity, x.RegularDay is { } day ? begins[day] : x.MadeUtc))
            .Where(x => x.Key >= 0).OrderBy(x => x.Key)
            .Select(x => CreateMark(x.OrderBy(y => y.MadeUtc).ToArray(), sticks, x.Key, distance, wanted, utcNow))
            .ToArray();
    }

    /// <summary>
    /// Returns "true" if the given outlook is for the given coin.
    /// </summary>
    private static bool IsOf(VerdictRecord record, string symbol) =>
        string.Equals(record.Symbol, symbol, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Returns the given horizon with its length in words. They are made from the length, because models put the
    /// same length in different words.
    /// </summary>
    internal static OutlookHorizon CreateHorizon(TimeSpan length)
    {
        var (count, unit) = length >= TimeSpan.FromDays(2) && length.Ticks % TimeSpan.TicksPerDay == 0
            ? (length.TotalDays, "day")
            : length.Ticks % TimeSpan.TicksPerHour == 0
                ? (length.TotalHours, "hour")
                : (length.TotalMinutes, "minute");

        return new OutlookHorizon(length, string.Create(CultureInfo.InvariantCulture,
            $"{count:0.#} {unit}{(count == 1 ? string.Empty : "s")}"));
    }

    /// <summary>
    /// Returns the index of the candle that was open at the given moment, or -1 if there is none.
    /// </summary>
    private static int FindCandle(DateTime[] openTimes, TimeGranularity granularity, DateTime time)
    {
        var index = Array.BinarySearch(openTimes, time);

        if (index < 0)
            index = ~index - 1;

        return index >= 0 && time < granularity.GetNextOpenTime(openTimes[index]) ? index : -1;
    }

    /// <summary>
    /// Returns the mark of the given outlooks at the candle with the given index.
    /// </summary>
    private static ChartAnnotation CreateMark(IReadOnlyList<VerdictRecord> outlooks, KLine[] candles, int index,
        double distance, OutlookHorizon horizon, DateTime utcNow)
    {
        var sides = outlooks.GroupBy(x => x.Direction).OrderByDescending(x => x.Count()).ThenBy(x => x.Key)
            .Select(x => x.ToArray()).ToArray();
        var isMixed = sides.Length > 1 && sides[0].Length == sides[1].Length;

        var direction = isMixed ? AnnotationDirection.Mixed : sides[0][0].Direction switch
        {
            VerdictDirection.Up => AnnotationDirection.Up,
            VerdictDirection.Down => AnnotationDirection.Down,
            _ => AnnotationDirection.Sideways,
        };

        var lines = outlooks.Take(MaxListed).Select(x => Describe(x, utcNow)).ToList();
        lines.Insert(0, $"Outlooks for {horizon.Text}: " + string.Join(", ",
            sides.Select(x => $"{x.Length} {x[0].Direction.ToString().ToLowerInvariant()}")));

        if (outlooks.Count > MaxListed)
            lines.Add($"… and {outlooks.Count - MaxListed} more");

        var mark = new ChartAnnotation(ChartAnnotation.GetMiddle(candles[index]), 0, direction,
            isMixed ? AnnotationOutcome.Tie : GetOutcome(sides[0]), string.Join("\n", lines))
        {
            Label = outlooks.Count > 1 ? $"{sides[0].Length}/{outlooks.Count}" : null, Size = Size,
        };

        var around = candles[Math.Max(index - Neighbours, 0)..Math.Min(index + Neighbours + 1, candles.Length)];

        return mark with
        {
            Price = mark.IsBelow ? around.Min(x => x.LowPrice) - distance : around.Max(x => x.HighPrice) + distance,
        };
    }

    /// <summary>
    /// Returns how the given outlooks, which all name the same direction, have turned out: each of them was
    /// stated at its own price, so they need not agree, and most of them count.
    /// </summary>
    private static AnnotationOutcome GetOutcome(IReadOnlyList<VerdictRecord> outlooks)
    {
        var right = outlooks.Count(x => x.Result == VerdictResult.Right);
        var wrong = outlooks.Count(x => x.Result == VerdictResult.Wrong);

        return right > wrong ? AnnotationOutcome.Hit
            : wrong > right ? AnnotationOutcome.Miss
            : right == 0 && outlooks.Any(x => x.Result == VerdictResult.Pending) ? AnnotationOutcome.Pending
            : AnnotationOutcome.Tie;
    }

    /// <summary>
    /// Returns the given outlook and how it has turned out, in a line.
    /// </summary>
    private static string Describe(VerdictRecord x, DateTime utcNow) =>
        $"{BacktestFormat.FormatMoment(x.MadeUtc.ToLocalTime())}  {TrackRecordModel.FormatOutlook(x)}  {x.Model}: " +
        TrackRecordModel.FormatResult(x, utcNow, isScoring: false) +
        (x.Return is { } change ? ", " + BacktestFormat.FormatPercent(change) : string.Empty);
}
