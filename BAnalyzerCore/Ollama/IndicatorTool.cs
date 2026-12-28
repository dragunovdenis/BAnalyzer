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
using System.Text;
using BAnalyzerCore.Clients;
using BAnalyzerCore.DataStructures;
using BAnalyzerCore.TechnicalAnalysis;

namespace BAnalyzerCore.Ollama;

/// <summary>
/// Serves the requests for the technical indicators that a model issues on its own.
/// </summary>
/// <remarks>
/// A model can request the candles and work the indicators out by itself, but
/// that is the worst of both worlds: the candles take thousands of tokens of
/// its context, and the arithmetic on them is exactly what the language models
/// are bad at. Here the indicators are calculated by the application and
/// reported in a few lines, each with the signal its textbook rule gives.
/// </remarks>
public sealed class IndicatorTool : ITool
{
    /// <summary>
    /// Name of the tool exposed to the models.
    /// </summary>
    public const string ToolName = "get_indicators";

    /// <summary>
    /// The number of the closed candles the indicators are calculated from.
    /// The exponential averages "remember" everything they have seen, so the
    /// history must be several times longer than the longest period for the
    /// values to agree with what the charting software shows.
    /// </summary>
    public const int HistoryLength = 250;

    /// <summary>
    /// The smallest number of the closed candles worth reporting anything for.
    /// </summary>
    public const int MinHistoryLength = RsiPeriod + 1;

    private const int ShortPeriod = 20;
    private const int LongPeriod = 50;
    private const int MacdFastPeriod = 12;
    private const int MacdSlowPeriod = 26;
    private const int MacdSignalPeriod = 9;
    private const int BandPeriod = 20;
    private const double BandWidth = 2;
    private const int RsiPeriod = 14;

    /// <summary>
    /// The level of the relative strength index above which an asset is
    /// conventionally regarded as "overbought".
    /// </summary>
    private const double RsiOverbought = 70;

    /// <summary>
    /// The level of the relative strength index below which an asset is
    /// conventionally regarded as "oversold".
    /// </summary>
    private const double RsiOversold = 30;

    private const string Bullish = "bullish";
    private const string Bearish = "bearish";
    private const string Overbought = "overbought";
    private const string Oversold = "oversold";
    private const string Neutral = "neutral";

    /// <summary>
    /// The part of the price below which a difference between two values is
    /// regarded as a rounding error rather than as a difference.
    /// </summary>
    private const double RelativeTolerance = 1e-9;

    /// <summary>
    /// How long ago a candle must have closed to be regarded as closed. The
    /// decision is made by the clock of this computer, which is not the one
    /// of the exchange; the margin covers the usual difference between them.
    /// </summary>
    private static readonly TimeSpan ClockTolerance = TimeSpan.FromSeconds(2);

    private const string SymbolParameterName = "symbol";
    private const string GranularityParameterName = "granularity";

    private readonly IClientCached _client;
    private readonly Func<DateTime> _utcNow;

    /// <summary>
    /// Constructor.
    /// </summary>
    public IndicatorTool(IClientCached client) : this(client, () => DateTime.UtcNow) { }

    /// <summary>
    /// Constructor allowing to substitute the source of the current time (used in tests).
    /// </summary>
    internal IndicatorTool(IClientCached client, Func<DateTime> utcNow)
    {
        _client = client;
        _utcNow = utcNow;
    }

    /// <summary>
    /// Returns the declaration of the tool to be offered to a model, or "null"
    /// if the exchange does not report any granularity to choose from.
    /// </summary>
    public ToolDefinition GetDefinition()
    {
        var granularities = _client?.Granularities?
            .Where(x => x.IsValid).Select(x => x.Name).ToArray();

        if (granularities == null || granularities.Length == 0)
            return null;

        return new ToolDefinition(ToolName,
            "Returns the technical indicators of a crypto trading pair, calculated by the application from the " +
            "closed candles of the given granularity. There are three trend rules: the close against the " +
            $"simple moving average of {ShortPeriod} candles, that average against the one of {LongPeriod} " +
            $"candles, and MACD ({MacdFastPeriod}, {MacdSlowPeriod}, {MacdSignalPeriod}) against its signal " +
            $"line; each of them reads \"{Bullish}\", \"{Bearish}\" or \"{Neutral}\". And there are two " +
            $"overbought/oversold rules: Bollinger Bands ({BandPeriod}, " +
            $"{BandWidth.ToString(CultureInfo.InvariantCulture)}) and RSI ({RsiPeriod}); each of them reads " +
            $"\"{Overbought}\", \"{Oversold}\" or \"{Neutral}\". Call it for a technical analysis and whenever " +
            "the trend, the momentum or an overbought/oversold condition of an asset is in question. It is far " +
            $"cheaper and more exact than requesting the candles with \"{CandleTool.ToolName}\" and " +
            "calculating the indicators yourself. Call it for several granularities to compare the time " +
            "frames. The readings are mechanical rules applied to the past prices, not forecasts, and the " +
            "two groups answer different questions, so they must not be added up into a single score.",
            [
                new ToolParameter(SymbolParameterName, "string",
                    "Trading pair to calculate the indicators for, for example \"BTCUSDT\" or \"ETHUSDT\"."),
                new ToolParameter(GranularityParameterName, "string",
                    "Duration of a single candle the indicators are calculated from.", granularities)
            ]);
    }

    /// <inheritdoc/>
    public async Task<ToolCallResult> ExecuteAsync(ToolCall call, ToolBudget budget, CancellationToken ct)
    {
        var symbol = ToolArguments.ReadString(call.Arguments, SymbolParameterName)?.Trim().ToUpperInvariant();

        if (string.IsNullOrEmpty(symbol))
            return ToolCallResult.Failure($"The {SymbolParameterName} argument is missing.",
                "Indicators request without a symbol");

        var granularity = ResolveGranularity(ToolArguments.ReadString(call.Arguments, GranularityParameterName));

        if (!granularity.IsValid)
            return ToolCallResult.Failure(
                $"The {GranularityParameterName} argument is missing or not supported. Supported values are: " +
                $"{string.Join(", ", _client.Granularities.Where(x => x.IsValid).Select(x => x.Name))}.",
                "Indicators request with an unsupported granularity");

        var now = _utcNow();

        // A couple of candles more than needed: the last one is still forming
        // and does not take part in the calculation.
        var begin = now - granularity.Span * (HistoryLength + 2);

        var (sticks, success) = await _client.GetKLinesAsync(symbol, granularity,
            begin, now, ensureLatestData: true).ConfigureAwait(false);

        ct.ThrowIfCancellationRequested();

        if (!success || sticks == null)
            return ToolCallResult.Failure($"No data could be retrieved for \"{symbol}\". The trading pair may not exist " +
                                          "on the exchange; try a different one.", $"No data for {symbol}");

        var valid = sticks.Where(x => x != null && !x.IsInvalid()).OrderBy(x => x.OpenTime).ToArray();

        // An indicator that includes the candle still forming changes with
        // every trade, and so does its reading. The closed candles alone give
        // the values that stay the same until the next candle closes.
        var closed = valid.Where(x => granularity.GetNextOpenTime(x.OpenTime) <= now - ClockTolerance)
            .TakeLast(HistoryLength).ToArray();

        if (closed.Length < MinHistoryLength)
            return ToolCallResult.Failure(
                $"There is not enough history of \"{symbol}\" at the \"{granularity.Name}\" granularity to " +
                $"calculate the indicators: {closed.Length} closed candles, while at least {MinHistoryLength} " +
                "are needed. Try a finer granularity.", $"Not enough history of {symbol}");

        var forming = valid[^1].OpenTime > closed[^1].OpenTime ? valid[^1] : null;
        var summary = $"{symbol}: indicators of {granularity.Name} candles";

        // The full report is given if there is room for it, the short one
        // otherwise: unlike the candles, the indicators can't be "asked for
        // less of", so it is up to the tool to fit them in.
        var content = Render(symbol, granularity, closed, forming, compact: false);

        if (budget.Fits(content))
            return new ToolCallResult(content, summary, true);

        content = Render(symbol, granularity, closed, forming, compact: true);

        if (budget.Fits(content))
            return new ToolCallResult(content, $"{summary} (shortened to fit the context)", true);

        return ToolCallResult.Failure(
            "The context of the conversation is almost full, so the indicators were not returned. " +
            "Answer with the data you already have.", $"{symbol}: no room left in the context");
    }

    /// <summary>
    /// Formats the given price (or a difference of prices) for the model.
    /// </summary>
    private static string Format(double value) => ToolArguments.FormatSignificant(value, 5);

    /// <summary>
    /// Formats the given fraction as a percentage with the given number of decimals.
    /// </summary>
    /// <remarks>
    /// The standard "P" format puts a space before the sign in the invariant
    /// culture, which is one more token for no information.
    /// </remarks>
    private static string FormatPercent(double fraction, int decimals) =>
        (fraction * 100).ToString("F" + decimals.ToString(CultureInfo.InvariantCulture),
            CultureInfo.InvariantCulture) + "%";

    /// <summary>
    /// Describes for how long the relation given by the streak has held.
    /// </summary>
    private static string Describe(Streak streak) => streak.CrossObserved
        ? $"for the last {streak.Length} candle{(streak.Length == 1 ? "" : "s")}"
        : $"for all the {streak.Length} candles that can be compared";

    /// <summary>
    /// Converts the sign of a comparison into the reading of a trend rule:
    /// being above is a sign of strength.
    /// </summary>
    private static string TrendReading(int sign) => sign > 0 ? Bullish : sign < 0 ? Bearish : Neutral;

    /// <summary>
    /// Renders the indicators of the given closed candles as one line per indicator.
    /// </summary>
    /// <param name="symbol">The trading pair.</param>
    /// <param name="granularity">Duration of a single candle.</param>
    /// <param name="closed">The closed candles, oldest first.</param>
    /// <param name="forming">The candle that is still forming or "null" if there is none.</param>
    /// <param name="compact">
    /// Whether to leave out everything but the values and the readings.
    /// </param>
    private static string Render(string symbol, TimeGranularity granularity, IReadOnlyList<KLine> closed,
        KLine forming, bool compact)
    {
        var c = CultureInfo.InvariantCulture;
        var builder = new StringBuilder();
        var closes = closed.Select(x => x.ClosePrice).ToArray();
        var close = closes[^1];
        var lastOpen = closed[^1].OpenTime.ToString("yyyy-MM-dd HH:mm", c);

        // The averages of equal prices differ by the rounding errors of their
        // calculation. Whatever is smaller than this is not a difference.
        var tolerance = Math.Abs(close) * RelativeTolerance;

        var trend = new List<string>();
        var excess = new List<string>();

        // Appends the line of an indicator and takes its reading into account.
        void Report(List<string> group, string name, string values, string details, string reading)
        {
            builder.AppendLine(compact ? $"{name}: {values} -> {reading}" : $"{name}: {values}; {details} -> {reading}");
            group.Add(reading);
        }

        // Appends the line of an indicator that can't be calculated yet.
        void ReportMissing(string name, int required) =>
            builder.AppendLine($"{name}: not enough history ({required} closed candles are needed)");

        if (compact)
            builder.AppendLine($"{symbol}: indicators of {closed.Count} closed {granularity.Name} candles, the " +
                               $"last opened at {lastOpen} UTC. Last close: {Format(close)}.");
        else
        {
            builder.AppendLine($"{symbol}: technical indicators of {granularity.Name} candles, calculated from the " +
                               $"closing prices of {closed.Count} closed candles; the last of them opened at " +
                               $"{lastOpen} UTC.");

            builder.AppendLine($"Last close: {Format(close)}." + (forming == null ? string.Empty :
                $" Price of the candle still forming: {Format(forming.ClosePrice)}."));
        }

        var shortAverage = TechnicalIndicators.Sma(closes, ShortPeriod);
        var longAverage = TechnicalIndicators.Sma(closes, LongPeriod);

        // The price against its moving average.
        var shortName = $"SMA({ShortPeriod})";

        if (double.IsNaN(shortAverage[^1])) ReportMissing(shortName, ShortPeriod);
        else
        {
            var streak = TechnicalIndicators.LastStreak(closes, shortAverage, tolerance);
            var distance = FormatPercent(Math.Abs(close / shortAverage[^1] - 1), 2);

            Report(trend, shortName, Format(shortAverage[^1]), streak.Sign == 0
                    ? "the close is equal to it"
                    : $"the close is {distance} {(streak.Sign > 0 ? "above" : "below")} it, on that side " +
                      Describe(streak),
                TrendReading(streak.Sign));
        }

        // The crossover of the short and the long moving averages.
        var crossName = $"SMA({ShortPeriod}) vs SMA({LongPeriod})";

        if (double.IsNaN(longAverage[^1])) ReportMissing(crossName, LongPeriod);
        else
        {
            var streak = TechnicalIndicators.LastStreak(shortAverage, longAverage, tolerance);

            Report(trend, crossName, $"{Format(shortAverage[^1])} vs {Format(longAverage[^1])}", streak.Sign == 0
                    ? "the averages are equal"
                    : $"the short average is {(streak.Sign > 0 ? "above" : "below")} the long one " +
                      Describe(streak),
                TrendReading(streak.Sign));
        }

        // The MACD line against its signal line.
        var macdName = $"MACD({MacdFastPeriod},{MacdSlowPeriod},{MacdSignalPeriod})";
        var macd = TechnicalIndicators.Macd(closes, MacdFastPeriod, MacdSlowPeriod, MacdSignalPeriod);

        if (double.IsNaN(macd.Signal[^1])) ReportMissing(macdName, MacdSlowPeriod + MacdSignalPeriod - 1);
        else
        {
            // What is left of a rounding error is reported as the zero it stands for.
            string Clean(double value) => Format(Math.Abs(value) <= tolerance ? 0 : value);

            var streak = TechnicalIndicators.LastStreak(macd.Line, macd.Signal, tolerance);

            Report(trend, macdName,
                $"line {Clean(macd.Line[^1])}, signal line {Clean(macd.Signal[^1])}, " +
                $"histogram {Clean(macd.Histogram[^1])}",
                streak.Sign == 0
                    ? "the line is equal to the signal line"
                    : $"the line is {(streak.Sign > 0 ? "above" : "below")} the signal line {Describe(streak)}",
                TrendReading(streak.Sign));
        }

        // The price within the Bollinger Bands. Unlike the above, this is not
        // a statement about the direction: leaving the band is an excess.
        var bandName = $"Bollinger Bands({BandPeriod},{BandWidth.ToString(c)})";
        var bands = TechnicalIndicators.BollingerBands(closes, BandPeriod, BandWidth);

        if (double.IsNaN(bands.Middle[^1])) ReportMissing(bandName, BandPeriod);
        else
        {
            var lower = bands.Lower[^1];
            var upper = bands.Upper[^1];
            var values = $"lower {Format(lower)}, middle {Format(bands.Middle[^1])}, upper {Format(upper)}";

            if (upper - lower <= tolerance)
                Report(excess, bandName, values, "the band has no width, because the price has not moved", Neutral);
            else if (close > upper + tolerance)
                Report(excess, bandName, values, "the close is above the upper band", Overbought);
            else if (close < lower - tolerance)
                Report(excess, bandName, values, "the close is below the lower band", Oversold);
            else
                Report(excess, bandName, values,
                    $"the close is inside the band, {FormatPercent((close - lower) / (upper - lower), 0)} of the " +
                    "way from the lower to the upper one", Neutral);
        }

        // The relative strength index. It is judged by the value that is
        // shown, so that the reading can't contradict the number next to it.
        var rsiName = $"RSI({RsiPeriod})";
        var rsi = Math.Round(TechnicalIndicators.Rsi(closes, RsiPeriod)[^1], 1);
        var rsiValue = rsi.ToString("F1", c);

        if (double.IsNaN(rsi)) ReportMissing(rsiName, RsiPeriod + 1);
        else if (rsi > RsiOverbought)
            Report(excess, rsiName, rsiValue, $"above {RsiOverbought.ToString(c)}", Overbought);
        else if (rsi < RsiOversold)
            Report(excess, rsiName, rsiValue, $"below {RsiOversold.ToString(c)}", Oversold);
        else
            Report(excess, rsiName, rsiValue,
                $"between {RsiOversold.ToString(c)} and {RsiOverbought.ToString(c)}", Neutral);

        // The tallies are kept apart on purpose: a strong trend is at once
        // "bullish" by the trend rules and "overbought" by the other ones,
        // and a single score would present that as a contradiction.
        string Tally(List<string> group, params string[] readings) =>
            string.Join(", ", readings.Select(x => $"{group.Count(y => y == x)} {x}"));

        if (compact)
            builder.Append("Mechanical rules applied to the past prices, not forecasts.");
        else
            builder.Append($"Trend rules: {Tally(trend, Bullish, Bearish, Neutral)}. " +
                           $"Overbought/oversold rules: {Tally(excess, Overbought, Oversold, Neutral)}. " +
                           "The two groups answer different questions and must not be added up. All of them " +
                           "are mechanical rules applied to the past prices, not forecasts.");

        return builder.ToString();
    }

    /// <summary>
    /// Returns the granularity with the given <paramref name="name"/> or an
    /// invalid one if the exchange does not support it.
    /// </summary>
    private TimeGranularity ResolveGranularity(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || _client.Granularities == null)
            return TimeGranularity.Invalid;

        return _client.Granularities.FirstOrDefault(x => x.IsValid &&
            string.Equals(x.Name, name.Trim(), StringComparison.OrdinalIgnoreCase), TimeGranularity.Invalid);
    }
}
