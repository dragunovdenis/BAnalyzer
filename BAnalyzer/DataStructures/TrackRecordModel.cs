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
using BAnalyzerCore.Ollama;
using BAnalyzerCore.Utils;

namespace BAnalyzer.DataStructures;

/// <summary>
/// A line of the track record: what the outlooks of a model have been worth, in words.
/// </summary>
/// <param name="Model">The model; "null" for all of them together.</param>
/// <param name="Name">The name that is shown.</param>
/// <param name="Outlooks">The number of outlooks that were recorded.</param>
/// <param name="Pending">The number of those that are not scored yet.</param>
/// <param name="TookSide">How many of the scored ones said "up" or "down".</param>
/// <param name="Right">How many of those were right.</param>
/// <param name="AlwaysUp">How many of those "up" every time would have got right.</param>
/// <param name="Sideways">How many of the judged "sideways" were right.</param>
/// <param name="Weak">How many of the "up" and "down" with a low confidence were right.</param>
/// <param name="Strong">How many of those with a high confidence were right.</param>
/// <param name="MeanGain">The mean change of the price in the direction that was named.</param>
/// <param name="Unusable">The number of outlooks that can't be scored and of lines that could not be used.</param>
/// <param name="ToolTip">What the line says, in sentences.</param>
public sealed record TrackRecordLine(string Model, string Name, string Outlooks, string Pending, string TookSide,
    string Right, string AlwaysUp, string Sideways, string Weak, string Strong, string MeanGain, string Unusable,
    string ToolTip);

/// <summary>
/// A line of the list of outlooks.
/// </summary>
/// <param name="Id">Identifier of the recorded outlook.</param>
/// <param name="Made">When the outlook was stated (local time).</param>
/// <param name="Model">The model that stated it.</param>
/// <param name="Symbol">The trading pair.</param>
/// <param name="Outlook">The direction and the confidence.</param>
/// <param name="Horizon">The horizon in words.</param>
/// <param name="Due">The end of the horizon (local time).</param>
/// <param name="Price">The price when the outlook was stated.</param>
/// <param name="PriceAtEnd">The price at the end of the horizon.</param>
/// <param name="Change">The change of the price over the horizon.</param>
/// <param name="Result">How the outlook has turned out, in words.</param>
/// <param name="Kind">How the outlook has turned out.</param>
/// <param name="ToolTip">The question, and what the result rests on.</param>
public sealed record OutlookLine(Guid Id, string Made, string Model, string Symbol, string Outlook, string Horizon,
    string Due, string Price, string PriceAtEnd, string Change, string Result, VerdictResult Kind, string ToolTip)
{
    /// <summary>
    /// "True" if the outlook was right.
    /// </summary>
    public bool IsRight => Kind == VerdictResult.Right;

    /// <summary>
    /// "True" if the outlook was wrong.
    /// </summary>
    public bool IsWrong => Kind == VerdictResult.Wrong;
}

/// <summary>
/// What the Track record view of the AI Helper shows: the journal of the outlooks of the models in words.
/// </summary>
public sealed class TrackRecordModel
{
    /// <summary>
    /// The number of outlooks below which a share of right ones says little, and is marked so.
    /// </summary>
    public const int FewOutlooks = 20;

    /// <summary>
    /// The name of the line of all the models together.
    /// </summary>
    public const string AllModels = "All models";

    private readonly IReadOnlyList<VerdictRecord> _records;
    private readonly DateTime _utcNow;
    private readonly bool _isScoring;

    /// <summary>
    /// Constructor.
    /// </summary>
    /// <param name="records">The recorded outlooks.</param>
    /// <param name="refused">The verdict lines that could not be used.</param>
    /// <param name="utcNow">The current time (UTC).</param>
    /// <param name="isScoring">"True" while the outlooks whose time has passed are being scored.</param>
    public TrackRecordModel(IReadOnlyList<VerdictRecord> records, IReadOnlyList<RefusedVerdict> refused,
        DateTime utcNow, bool isScoring = false)
    {
        _records = records ?? throw new ArgumentNullException(nameof(records));
        _utcNow = utcNow;
        _isScoring = isScoring;

        var track = VerdictTrackRecord.Create(records, refused ?? throw new ArgumentNullException(nameof(refused)));

        // The line of all the models says nothing new if there is one model, and nothing at all without any.
        Lines = (track.Count == 2 ? track.Skip(1) : track.Count > 2 ? track : []).Select(CreateLine).ToArray();
        Summary = Summarize(track[0], track.Count - 1);
    }

    /// <summary>
    /// The lines of the models, after that of all of them together if there are several.
    /// </summary>
    public IReadOnlyList<TrackRecordLine> Lines { get; }

    /// <summary>
    /// What the journal holds, in a sentence.
    /// </summary>
    public string Summary { get; }

    /// <summary>
    /// Returns the outlooks of the given model, or of all the models for "null", the newest first.
    /// </summary>
    public IReadOnlyList<OutlookLine> GetOutlooks(string model) => _records
        .Where(x => model == null || x.Model == model).OrderByDescending(x => x.MadeUtc).Select(CreateLine)
        .ToArray();

    /// <summary>
    /// Returns what the journal holds, in a sentence.
    /// </summary>
    private static string Summarize(VerdictTrackRecord all, int models)
    {
        if (all.Verdicts == 0)
            return "No outlook is recorded yet. Ask the helper where it sees the price of a coin going: every " +
                   "outlook it states is recorded here and scored when its time has passed." +
                   (all.Refused > 0 ? $" Lines that could not be used so far: {all.Refused}." : string.Empty);

        var scored = all.Committed + all.Sideways;

        return $"{Count(all.Verdicts, "outlook")} of {Count(models, "model")}: {scored} scored, {all.Pending} " +
               "pending" + (all.Unscorable > 0 ? $", {all.Unscorable} that can't be scored" : string.Empty) + ".";
    }

    /// <summary>
    /// Returns the given number with the given word in singular or plural.
    /// </summary>
    private static string Count(int count, string word) => count == 1 ? $"1 {word}" : $"{count} {word}s";

    /// <summary>
    /// Returns how many of how many, with the share in percent; few of them are marked instead, because
    /// their share says little.
    /// </summary>
    internal static string Share(int part, int whole) => whole <= 0 ? BacktestFormat.NoFigure
        : whole < FewOutlooks ? $"{part} of {whole} (few)"
        : string.Create(CultureInfo.InvariantCulture, $"{part} of {whole} ({100.0 * part / whole:0} %)");

    /// <summary>
    /// Returns the line of the given track record.
    /// </summary>
    private static TrackRecordLine CreateLine(VerdictTrackRecord x)
    {
        var scored = x.Committed + x.Sideways;
        var unusable = x.Unscorable + x.Refused;

        var toolTip = scored == 0
            ? "None of the outlooks is scored yet."
            : $"Of {Count(scored, "scored outlook")}, {x.Committed} said \"up\" or \"down\" and {x.CommittedRight} " +
              $"of them were right. The price was higher after {x.AlwaysUpRight} of them: that many \"up\" every " +
              "time would have got right." +
              (x.MeanFollowedReturn is { } followed && x.MeanReturn is { } mean
                  ? $" On average the price went {BacktestFormat.FormatPercent(followed)} in the direction " +
                    $"that was named, and changed by {BacktestFormat.FormatPercent(mean)}."
                  : string.Empty) +
              (x.Sideways > x.SidewaysJudged
                  ? $" {x.Sideways - x.SidewaysJudged} of the \"sideways\" could not be judged: the coin had too " +
                    "little history to say what it usually moves."
                  : string.Empty);

        if (unusable > 0)
            toolTip += $"\nNot usable: {Count(x.Refused, "refused verdict line")} and " +
                       $"{Count(x.Unscorable, "outlook")} that can't be scored.";

        return new TrackRecordLine(x.Model, x.Model ?? AllModels, x.Verdicts.ToString(CultureInfo.InvariantCulture),
            x.Pending.ToString(CultureInfo.InvariantCulture), Share(x.Committed, scored),
            Share(x.CommittedRight, x.Committed), Share(x.AlwaysUpRight, x.Committed),
            Share(x.SidewaysRight, x.SidewaysJudged), Share(x.WeakRight, x.Weak), Share(x.StrongRight, x.Strong),
            x.MeanFollowedReturn is { } gain ? BacktestFormat.FormatPercent(gain) : BacktestFormat.NoFigure,
            unusable > 0 ? unusable.ToString(CultureInfo.InvariantCulture) : BacktestFormat.NoFigure, toolTip);
    }

    /// <summary>
    /// Returns the direction and the confidence of the given outlook, e.g. "up (+0.35)".
    /// </summary>
    internal static string FormatOutlook(VerdictRecord x) => string.Create(CultureInfo.InvariantCulture,
        $"{x.Direction.ToString().ToLowerInvariant()} ({x.Confidence:+0.###;-0.###;0})");

    /// <summary>
    /// Returns how the given outlook has turned out, in words.
    /// </summary>
    internal static string FormatResult(VerdictRecord x, DateTime utcNow, bool isScoring) => x.Result switch
    {
        VerdictResult.Right => "✔ right",
        VerdictResult.Wrong => "✘ wrong",
        VerdictResult.Unjudged => "not judged",
        VerdictResult.Unscorable => "can't be scored",
        _ => x.DueUtc > utcNow ? "pending" : isScoring ? "being scored" : "waiting for prices",
    };

    /// <summary>
    /// Returns the line of the given outlook.
    /// </summary>
    private OutlookLine CreateLine(VerdictRecord x)
    {
        static string Price(double? price) => price is { } value
            ? NumberFormatter.FormatSignificant(value, 6) : BacktestFormat.NoFigure;

        var kind = x.Result;

        var reason = kind switch
        {
            VerdictResult.Unscorable => x.Problem,
            VerdictResult.Unjudged => $"{x.Symbol} had too little history to say what it usually moves in " +
                                      $"{x.HorizonText}, so \"sideways\" can't be judged.",
            VerdictResult.Pending when x.DueUtc <= _utcNow && _isScoring =>
                "Its time has passed; the prices are being fetched.",
            VerdictResult.Pending when x.DueUtc <= _utcNow =>
                "Its time has passed, but the prices could not be fetched yet. It is tried again every " +
                "quarter of an hour, and when the view is opened.",
            VerdictResult.Pending => "Its time has not passed yet.",
            _ when x is { Direction: VerdictDirection.Sideways, UsualMove: { } usual } =>
                $"{x.Symbol} usually moved by {Percent(usual)} in {x.HorizonText}. \"Sideways\" is right below " +
                $"half of that: {Percent(usual * VerdictRecord.SidewaysShare)}.",
            _ => null,
        };

        var question = string.IsNullOrEmpty(x.Question) ? null : "Question: " + x.Question;

        return new OutlookLine(x.Id, BacktestFormat.FormatMoment(x.MadeUtc.ToLocalTime()), x.Model, x.Symbol,
            FormatOutlook(x), x.HorizonText, BacktestFormat.FormatMoment(x.DueUtc.ToLocalTime()), Price(x.Price),
            Price(x.PriceAtEnd),
            x.Return is { } change ? BacktestFormat.FormatPercent(change) : BacktestFormat.NoFigure,
            FormatResult(x, _utcNow, _isScoring), kind,
            string.Join("\n", new[] { question, reason }.Where(y => y != null)));
    }

    /// <summary>
    /// Formats the given fraction as percent without a sign.
    /// </summary>
    private static string Percent(double fraction) =>
        (fraction * 100).ToString("0.00", CultureInfo.InvariantCulture) + " %";
}
