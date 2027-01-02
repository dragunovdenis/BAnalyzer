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
using System.Text.RegularExpressions;

namespace BAnalyzerCore.Ollama;

/// <summary>
/// Where an outlook says the price is going.
/// </summary>
public enum VerdictDirection
{
    /// <summary>
    /// The price is expected to be higher at the end of the horizon than it is now.
    /// </summary>
    Up,

    /// <summary>
    /// The price is expected to be lower at the end of the horizon than it is now.
    /// </summary>
    Down,

    /// <summary>
    /// No lean either way.
    /// </summary>
    Sideways,
}

/// <summary>
/// The outlook of a model for a coin, in a form code can read.
/// </summary>
/// <param name="Symbol">The trading pair the outlook is for, in capitals, e.g. "BTCUSDT".</param>
/// <param name="Direction">Where the price is expected to go.</param>
/// <param name="Confidence">How sure the model is, from -1 (the price will certainly be lower at the end of
/// the horizon) through 0 (no lean) to +1 (it will certainly be higher). It agrees with
/// <paramref name="Direction"/>: above 0 for up, below 0 for down, and within
/// <see cref="VerdictFormat.SidewaysLimit"/> of 0 for sideways.</param>
/// <param name="Horizon">The length of time from the answer on that the outlook is for.</param>
/// <param name="HorizonText">The horizon in words, e.g. "7 days".</param>
public sealed record Verdict(string Symbol, VerdictDirection Direction, double Confidence, TimeSpan Horizon,
    string HorizonText)
{
    /// <summary>
    /// Returns the verdict in words, e.g. "BTCUSDT over 7 days: down, confidence -0.35". The confidence is
    /// written with all the digits a verdict can have, so that a weak one does not read as none.
    /// </summary>
    public string Describe() => string.Create(CultureInfo.InvariantCulture,
        $"{Symbol} over {HorizonText}: {Direction.ToString().ToLowerInvariant()}, ") +
        string.Create(CultureInfo.InvariantCulture, $"confidence {Confidence:+0.00#;-0.00#;0.00}");
}

/// <summary>
/// A line of an answer that is meant to be a verdict.
/// </summary>
/// <param name="Text">The line as the model wrote it.</param>
/// <param name="Verdict">The verdict of the line, or "null" if the line can't be used.</param>
/// <param name="Problem">Why the line can't be used, or "null" if it can.</param>
public sealed record VerdictLine(string Text, Verdict Verdict, string Problem);

/// <summary>
/// What an answer says apart from its verdicts, and its verdicts.
/// </summary>
/// <param name="Answer">The answer without the lines that are meant to be verdicts.</param>
/// <param name="Lines">The lines that are meant to be verdicts, in the order of the answer; a verdict that
/// is stated again is there once.</param>
public sealed record VerdictReading(string Answer, IReadOnlyList<VerdictLine> Lines)
{
    /// <summary>
    /// The verdicts that can be used.
    /// </summary>
    public IReadOnlyList<Verdict> Verdicts => Lines.Where(x => x.Verdict != null).Select(x => x.Verdict).ToArray();
}

/// <summary>
/// The form in which a model states its outlook so that code can read it, and the reader of that form.
/// </summary>
/// <remarks>
/// <para>
/// An answer to a question about the outlook of a coin ends with one line per coin:
/// "VERDICT: BTCUSDT; direction=down; confidence=-0.35; horizon=7 days". The model is told so by
/// <see cref="Instruction"/>, which belongs into its system prompt.
/// </para>
/// <para>
/// Models do not always follow a form, and they contradict themselves: an outlook that reads "up" with a
/// confidence of -0.8 has been published as an example of a trading agent. So the reader is lenient with
/// how a line is written (capitals, blanks, the decoration of "markdown", a minus sign of another kind) and
/// strict with what it says: a line that is not complete, not in its ranges or not consistent is reported
/// with the reason and gives no verdict. What a verdict line says is never guessed.
/// </para>
/// </remarks>
public static partial class VerdictFormat
{
    /// <summary>
    /// The word a verdict line begins with.
    /// </summary>
    public const string Marker = "VERDICT";

    /// <summary>
    /// The shortest horizon a verdict can have. A verdict is scored with the prices of whole minutes (see
    /// <see cref="VerdictScorer"/>), so its end price can be up to a minute early, which is too much of a
    /// shorter time.
    /// </summary>
    public static readonly TimeSpan MinHorizon = TimeSpan.FromMinutes(5);

    /// <summary>
    /// The longest horizon a verdict can have.
    /// </summary>
    public static readonly TimeSpan MaxHorizon = TimeSpan.FromDays(366);

    /// <summary>
    /// How far from 0 the confidence of a verdict "sideways" can be. A model that sees a weak lean and
    /// calls it sideways hedges; it does not contradict itself.
    /// </summary>
    public const double SidewaysLimit = 0.2;

    /// <summary>
    /// The number of days a month of a horizon counts for.
    /// </summary>
    private const int DaysPerMonth = 30;

    /// <summary>
    /// The number of days a year of a horizon counts for.
    /// </summary>
    private const int DaysPerYear = 365;

    /// <summary>
    /// The coins of the examples of <see cref="Instruction"/>. They are made up, so a line about one of
    /// them is an example that was copied, not an outlook.
    /// </summary>
    private static readonly string[] ExampleSymbols = ["AAAUSDT", "BBBUSDT", "CCCUSDT"];

    /// <summary>
    /// The names of the parts of a verdict that are written as "name=value".
    /// </summary>
    private static readonly string[] Keys = ["direction", "confidence", "horizon"];

    /// <summary>
    /// What a model has to be told to make it state its outlooks in the form this class reads.
    /// </summary>
    public const string Instruction =
        "Only when the user asks for an outlook, that is, where the price of a coin is likely to go, end the " +
        "answer with one line per coin (and per horizon, if the user asks about several) of exactly this form " +
        "and write nothing after it:\n" +
        "VERDICT: <symbol>; direction=<up|down|sideways>; confidence=<number>; horizon=<number> " +
        "<minutes|hours|days|weeks|months>\n" +
        "<symbol> is the trading pair as you pass it to the tools, for example BTCUSDT. The horizon is the " +
        "time from now the outlook is for, from 5 minutes to 12 months. The confidence is a signed number " +
        "from -1 to +1: +1 means that you are certain the price will be higher at the end of the horizon than " +
        "it is now, -1 that you are certain it will be lower, and 0 that you see no lean either way. Its sign " +
        "is the direction: above 0 for up, below 0 for down (write -0.4, not 0.4), and 0 or close to it (from " +
        "-0.2 to +0.2) for sideways. Three examples of the form, whose values mean nothing:\n" +
        "VERDICT: AAAUSDT; direction=up; confidence=0.6; horizon=12 hours\n" +
        "VERDICT: BBBUSDT; direction=down; confidence=-0.4; horizon=2 months\n" +
        "VERDICT: CCCUSDT; direction=sideways; confidence=0; horizon=5 days\n" +
        "The line is read by a program, so keep to the form, and let it say what your answer says. If you can " +
        "not form an outlook, for example because the data could not be fetched, write no VERDICT line and say " +
        "why. A question about what has happened, or about the market as it is now (a price, a high or a low, " +
        "an indicator, the order book), is not a question about an outlook: answer it without a VERDICT line, " +
        "also without one that says sideways.";

    /// <summary>
    /// Matches a line that begins with the marker, possibly decorated or as an item of a list, and gives
    /// what follows the marker.
    /// </summary>
    [GeneratedRegex(@"^[\s>*_`#+•-]*(\d+[.)][\s*_`]*)?VERDICT[\s*_`]*:(?<body>.*)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex LinePattern();

    /// <summary>
    /// Matches a confidence: a number with a sign, a decimal point and three decimals at most.
    /// </summary>
    [GeneratedRegex(@"^[+-]?(\d+(\.\d{1,3})?|\.\d{1,3})$", RegexOptions.CultureInvariant)]
    private static partial Regex ConfidencePattern();

    /// <summary>
    /// Matches a horizon: a number with two decimals at most and a unit of time.
    /// </summary>
    [GeneratedRegex(@"^(?<count>\d+(\.\d{1,2})?)\s*(?<unit>[a-z]+)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex HorizonPattern();

    /// <summary>
    /// Matches a trading pair in capitals, as it is ("BTCUSDT") or with its two halves apart ("BTC/USDT",
    /// "BTC-USDT", "BTC_USDT"), possibly with a dollar sign before it.
    /// </summary>
    [GeneratedRegex(@"^\$?(?<base>[A-Z0-9]+)([/_-](?<quote>[A-Z0-9]+))?$", RegexOptions.CultureInvariant)]
    private static partial Regex SymbolPattern();

    /// <summary>
    /// The shortest and the longest a trading pair can be.
    /// </summary>
    private const int MinSymbolLength = 3, MaxSymbolLength = 20;

    /// <summary>
    /// Takes the given answer of a model apart: the lines that are meant to be verdicts, each with its
    /// verdict or with what is wrong with it, and the rest of the answer. Nothing but those lines is taken
    /// out of the answer: a block of code a model has put its verdict into is left as an empty one.
    /// </summary>
    /// <param name="answer">The answer; "null" is an empty one.</param>
    public static VerdictReading Read(string answer)
    {
        var (kept, lines) = (new List<string>(), new List<VerdictLine>());

        foreach (var line in (answer ?? string.Empty).Replace("\r\n", "\n").Split('\n'))
        {
            var match = LinePattern().Match(line);
            var parts = match.Success ? Split(match.Groups["body"].Value) : null;

            // A sentence of the answer can begin with the word as well ("Verdict: no clear direction: the
            // market is ranging"). A line is meant to be a verdict if two of its parts are named like those
            // of one.
            if (parts == null || parts.Count(x => Keys.Contains(x.Key)) < 2)
            {
                kept.Add(line);
                continue;
            }

            var verdict = Parse(parts, out var problem);
            lines.Add(new VerdictLine(line.Trim(), verdict, problem));
        }

        foreach (var group in lines.Where(x => x.Verdict != null)
                     .GroupBy(x => (x.Verdict.Symbol, x.Verdict.Horizon)).Where(x => x.Count() > 1).ToArray())
        {
            // A verdict that is stated again, after the part about its coin and in a summary, say, is one.
            // "7 days" and "1 week" are one horizon in two wordings.
            var first = group.First().Verdict;

            if (group.All(x => x.Verdict with { HorizonText = first.HorizonText } == first))
            {
                foreach (var repeated in group.Skip(1))
                    lines.RemoveAt(lines.FindIndex(x => ReferenceEquals(x, repeated)));

                continue;
            }

            // Two outlooks for one coin over one horizon can't both be meant.
            foreach (var line in group)
                lines[lines.FindIndex(x => ReferenceEquals(x, line))] = line with
                {
                    Verdict = null,
                    Problem = $"There is more than one verdict for {line.Verdict.Symbol} over " +
                              $"{line.Verdict.HorizonText}.",
                };
        }

        return new VerdictReading(string.Join("\n", kept).TrimEnd(), lines);
    }

    /// <summary>
    /// Takes what follows the marker of a line apart: the name (in small letters; "null" for a part that
    /// has none) and the value of each part.
    /// </summary>
    private static List<(string Key, string Value)> Split(string body)
    {
        var result = new List<(string Key, string Value)>();

        foreach (var part in body.Split(';', '|').Select(x => x.Trim()).Where(x => x.Length > 0))
        {
            var separator = part.IndexOfAny(['=', ':']);

            result.Add(separator < 0
                ? (null, Clean(part))
                : (Clean(part[..separator]).ToLowerInvariant(), Clean(part[(separator + 1)..])));
        }

        return result;
    }

    /// <summary>
    /// Reads the given parts of a verdict line. Returns the verdict, or "null" and what is wrong with the line.
    /// </summary>
    private static Verdict Parse(List<(string Key, string Value)> parts, out string problem)
    {
        var fields = new Dictionary<string, string>();

        foreach (var (key, value) in parts)
        {
            // The part without a name is the coin, and there is one.
            if (key == null && fields.ContainsKey("symbol"))
                return Fail($"It has \"{value}\", which is not part of a verdict.", out problem);

            if (key != null && key != "symbol" && !Keys.Contains(key))
                return Fail($"It has \"{key}\", which is not part of a verdict.", out problem);

            if (!fields.TryAdd(key ?? "symbol", value))
                return Fail($"It has \"{key}\" twice.", out problem);
        }

        foreach (var key in Keys.Prepend("symbol"))
            if (!fields.TryGetValue(key, out var value) || value.Length == 0)
                return Fail($"It has no {key}.", out problem);

        // "BTC/USDT" and "BTC-USDT" are other ways of writing the pair.
        var pair = SymbolPattern().Match(fields["symbol"].ToUpperInvariant());
        var symbol = pair.Groups["base"].Value + pair.Groups["quote"].Value;

        if (!pair.Success || symbol.Length is < MinSymbolLength or > MaxSymbolLength)
            return Fail($"\"{fields["symbol"]}\" is not a trading pair such as BTCUSDT.", out problem);

        if (ExampleSymbols.Contains(symbol))
            return Fail("It is one of the examples of the form, not an outlook.", out problem);

        VerdictDirection? stated = fields["direction"].ToLowerInvariant() switch
        {
            "up" => VerdictDirection.Up,
            "down" => VerdictDirection.Down,
            "sideways" => VerdictDirection.Sideways,
            _ => null,
        };

        if (stated is not { } direction)
            return Fail($"The direction \"{fields["direction"]}\" is not up, down or sideways.", out problem);

        // Models write the minus sign of a text as readily as that of a program.
        var number = fields["confidence"].Replace('\u2212', '-').Replace('\u2013', '-').Replace('\u2011', '-');

        if (!ConfidencePattern().IsMatch(number) ||
            !double.TryParse(number, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture, out var confidence) || !(Math.Abs(confidence) <= 1))
            return Fail($"The confidence \"{fields["confidence"]}\" is not a number from -1 to +1 with three " +
                        "decimals at most.", out problem);

        if (!TryParseHorizon(fields["horizon"], out var horizon, out var horizonText))
            return Fail($"The horizon \"{fields["horizon"]}\" is not a time from {MinHorizon.TotalMinutes:0} " +
                        "minutes to a year in minutes, hours, days, weeks or months (with two decimals at " +
                        "most), such as 30 minutes, 12 hours, 7 days or 3 months.", out problem);

        // The direction and the number say the same thing twice, so that a contradiction shows. A weak lean
        // can be called sideways.
        var expected = confidence > 0 ? VerdictDirection.Up
            : confidence < 0 ? VerdictDirection.Down : VerdictDirection.Sideways;

        if (direction != expected && !(direction == VerdictDirection.Sideways && Math.Abs(confidence) <= SidewaysLimit))
            return Fail($"It contradicts itself: the direction is {Word(direction)}, and a confidence of " +
                        string.Create(CultureInfo.InvariantCulture, $"{confidence:+0.###;-0.###;0} means ") +
                        $"{Word(expected)}.", out problem);

        problem = null;
        return new Verdict(symbol, direction, confidence, horizon, horizonText);
    }

    /// <summary>
    /// Sets the given problem and returns no verdict.
    /// </summary>
    private static Verdict Fail(string reason, out string problem)
    {
        problem = reason;
        return null;
    }

    /// <summary>
    /// Returns the given direction as it is written in a verdict.
    /// </summary>
    private static string Word(VerdictDirection direction) => direction.ToString().ToLowerInvariant();

    /// <summary>
    /// Returns the given piece of a verdict line without the blanks and the decoration around it: the marks
    /// of "markdown", quotes, a full stop at the end and the angle brackets of the description of the form.
    /// A point at the beginning belongs to a number and stays.
    /// </summary>
    private static string Clean(string text)
    {
        static bool IsDecoration(char x) => char.IsWhiteSpace(x) || x is '*' or '_' or '`' or '"' or '\'';

        var (start, end) = (0, text.Length);

        for (var isChanged = true; isChanged;)
        {
            isChanged = false;

            while (start < end && IsDecoration(text[start]))
                start++;

            while (end > start && (IsDecoration(text[end - 1]) || text[end - 1] == '.'))
                end--;

            if (end - start > 1 && text[start] == '<' && text[end - 1] == '>')
                (start, end, isChanged) = (start + 1, end - 1, true);
        }

        return text[start..end];
    }

    /// <summary>
    /// Reads a horizon such as "7 days" or "12h". Returns "false" if the text is none, or if the time is
    /// shorter than <see cref="MinHorizon"/> or longer than <see cref="MaxHorizon"/>. A bare "m" is not
    /// taken for a unit: it can mean minutes as well as months.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="horizon">Gets the length of the horizon.</param>
    /// <param name="horizonText">Gets the horizon in words, e.g. "7 days".</param>
    public static bool TryParseHorizon(string text, out TimeSpan horizon, out string horizonText)
    {
        (horizon, horizonText) = (default, null);
        var match = HorizonPattern().Match(text);

        if (!match.Success || !double.TryParse(match.Groups["count"].Value, NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture, out var count))
            return false;

        // In seconds, which are whole numbers for every unit.
        var (seconds, unit) = match.Groups["unit"].Value.ToLowerInvariant() switch
        {
            "min" or "mins" or "minute" or "minutes" => (60, "minute"),
            "h" or "hr" or "hrs" or "hour" or "hours" => (3600, "hour"),
            "d" or "day" or "days" => (86400, "day"),
            "w" or "wk" or "wks" or "week" or "weeks" => (7 * 86400, "week"),
            "mo" or "month" or "months" => (DaysPerMonth * 86400, "month"),
            "y" or "yr" or "yrs" or "year" or "years" => (DaysPerYear * 86400, "year"),
            _ => (0, null),
        };

        if (unit == null || !(count * seconds <= MaxHorizon.TotalSeconds))
            return false;

        // To the second, so that "0.7 days" and "16.8 hours" are one horizon.
        horizon = TimeSpan.FromSeconds(Math.Round(count * seconds));

        if (horizon < MinHorizon)
            return false;

        horizonText = string.Create(CultureInfo.InvariantCulture, $"{count:0.##} {unit}") +
                      (count == 1 ? string.Empty : "s");
        return true;
    }
}
