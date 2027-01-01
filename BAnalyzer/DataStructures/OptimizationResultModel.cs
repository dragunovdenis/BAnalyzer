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

using BAnalyzerCore.Backtest;
using BAnalyzerCore.Bots;
using static BAnalyzer.Utils.BacktestFormat;

namespace BAnalyzer.DataStructures;

/// <summary>
/// A line of the result of an optimization: a bot as it is, or what the search has found for it.
/// </summary>
/// <param name="Bot">Index of the bot in the list.</param>
/// <param name="IsFound">"True" if the line is what the search has found for the bot.</param>
/// <param name="Name">The name of the bot.</param>
/// <param name="ToolTip">The rule of the bot, or why it was not tested.</param>
/// <param name="Tuning">The return of the part of the period the parameters were tuned on.</param>
/// <param name="Check">The return of the part of the period that was set aside for checking.</param>
/// <param name="CheckToolTip">What the mark next to the return of the check part means, or "null".</param>
/// <param name="Trades">The number of purchases and sales of the part the parameters were tuned on.</param>
/// <param name="TradesToolTip">What the mark next to the number of trades means, or "null".</param>
/// <param name="Note">What is to be said about the line, or "null".</param>
/// <param name="HasActions">"True" if the found parameters can be taken over, or could be.</param>
/// <param name="CanApply">"True" if the found parameters can replace those of the bot.</param>
/// <param name="CanCopy">"True" if a bot with the found parameters can be added to the list.</param>
/// <param name="CopyToolTip">What "Copy" does, or why it can't be done.</param>
public sealed record OptimizationLine(int Bot, bool IsFound, string Name, string ToolTip, string Tuning, string Check,
    string CheckToolTip, string Trades, string TradesToolTip, string Note, bool HasActions, bool CanApply,
    bool CanCopy, string CopyToolTip);

/// <summary>
/// A bot of the list the result view leaves behind.
/// </summary>
/// <param name="Definition">What the bot is.</param>
/// <param name="Source">Index of the bot of the list before it is, or comes from.</param>
/// <param name="IsAdded">"True" if the bot was added next to the one it comes from.</param>
public sealed record OptimizedEntry(BotDefinition Definition, int Source, bool IsAdded);

/// <summary>
/// What the result view of an optimization shows, and what it does to the list of bots.
/// </summary>
/// <remarks>
/// The view does not change the list: it remembers which of the found bots are to replace their bot and which
/// are to be added next to it, and hands out the list that results (<see cref="GetBots"/>).
/// </remarks>
public sealed class OptimizationResultModel
{
    /// <summary>
    /// A result that was made with fewer purchases and sales than this in the part it was tuned on is marked:
    /// so few of them say little about the rule.
    /// </summary>
    public const int FewTrades = 10;

    /// <summary>
    /// What is done with what the search has found for a bot.
    /// </summary>
    private enum Use
    {
        /// <summary>
        /// Nothing (yet).
        /// </summary>
        None,

        /// <summary>
        /// It replaces the parameters of the bot.
        /// </summary>
        Applied,

        /// <summary>
        /// It is added to the list next to the bot.
        /// </summary>
        Copied,
    }

    /// <summary>
    /// The outcome that is shown.
    /// </summary>
    private readonly OptimizationOutcome _outcome;

    /// <summary>
    /// The largest number of bots the list can hold.
    /// </summary>
    private readonly int _maxBots;

    /// <summary>
    /// What is done with what was found, for each bot.
    /// </summary>
    private readonly Use[] _uses;

    /// <summary>
    /// Constructor.
    /// </summary>
    /// <param name="outcome">The outcome of an optimization that was made.</param>
    /// <param name="maxBots">The largest number of bots the list can hold.</param>
    public OptimizationResultModel(OptimizationOutcome outcome, int maxBots)
    {
        ArgumentNullException.ThrowIfNull(outcome);

        if (outcome.Bots == null || outcome.Before == null || outcome.After == null ||
            outcome.Before.Bots.Count != outcome.Bots.Count || outcome.After.Bots.Count != outcome.Bots.Count)
            throw new ArgumentException("The optimization was not made.", nameof(outcome));

        _outcome = outcome;
        _maxBots = maxBots;
        _uses = new Use[outcome.Bots.Count];
    }

    /// <summary>
    /// "True" if a part of the period was set aside for checking.
    /// </summary>
    public bool IsSplit => _outcome.After.CheckBegin != null;

    /// <summary>
    /// What to keep in mind about the results, or "null".
    /// </summary>
    public string Warning => _outcome.Warning;

    /// <summary>
    /// Says which part of the period the parameters were tuned on and which one they were not.
    /// </summary>
    public string PartsText => _outcome.After.CheckBegin is { } checkBegin
        ? $"Tuning part: {FormatDate(_outcome.After.Begin)} to {FormatDate(checkBegin.AddDays(-1))}. " +
          $"Check part: {FormatDate(checkBegin)} to {FormatDate(_outcome.After.End)}; the search has not seen it."
        : $"The whole period was tuned on, {FormatDate(_outcome.After.Begin)} to " +
          $"{FormatDate(_outcome.After.End)}: no part of it was set aside, so nothing shows what the results " +
          "are worth.";

    /// <summary>
    /// The heading of the returns the search has maximized.
    /// </summary>
    public string TuningHeader => IsSplit ? "Tuning part" : "Whole period";

    /// <summary>
    /// The heading of the numbers of trades.
    /// </summary>
    public string TradesHeader => IsSplit ? "Trades, tuning part" : "Trades";

    /// <summary>
    /// "True" if something was applied or added, so that the list of bots is another one now.
    /// </summary>
    public bool HasChanges => _uses.Any(x => x != Use.None);

    /// <summary>
    /// The number of bots the search has found other parameters for.
    /// </summary>
    public int FoundCount => Enumerable.Range(0, _uses.Length).Count(IsChanged);

    /// <summary>
    /// The number of bots "Apply all" would apply: those with found parameters that are not used yet and
    /// whose check part is not worse than it was.
    /// </summary>
    public int ApplyAllCount => Enumerable.Range(0, _uses.Length).Count(IsForApplyAll);

    /// <summary>
    /// The number of bots the list has with what was added.
    /// </summary>
    private int BotCount => _uses.Length + _uses.Count(x => x == Use.Copied);

    /// <summary>
    /// Returns the figures of the tuned part of the given result: those of the whole period if it is not split.
    /// </summary>
    private static LineFigures GetTuned(BotResult result) => !result.IsAvailable ? null
        : new LineFigures((result.Tuning ?? result.Total).TotalReturn, result.Check?.TotalReturn,
            result.TuningTrades ?? result.Trades);

    /// <summary>
    /// The figures of a line.
    /// </summary>
    /// <param name="Tuning">The return of the tuned part.</param>
    /// <param name="Check">The return of the check part, or "null" if there is none.</param>
    /// <param name="Trades">The number of trades of the tuned part.</param>
    private sealed record LineFigures(double Tuning, double? Check, int Trades);

    /// <summary>
    /// Returns "true" if the search has found other parameters for the bot with the given index.
    /// </summary>
    private bool IsChanged(int bot) => _outcome.Bots[bot].SkippedBecause == null && _outcome.Bots[bot].IsChanged &&
                                       _outcome.After.Bots[bot].IsAvailable;

    /// <summary>
    /// Returns "true" if the found parameters of the bot with the given index do worse in the check part than
    /// those the bot has: the gain of the tuning part did not carry over. Two returns that are shown as the
    /// same figure are not called different.
    /// </summary>
    private bool IsCheckWorse(int bot)
    {
        if (!IsChanged(bot))
            return false;

        var (before, after) = (GetTuned(_outcome.Before.Bots[bot])?.Check, GetTuned(_outcome.After.Bots[bot])?.Check);

        return after < before && FormatPercent(after.Value) != FormatPercent(before.Value);
    }

    /// <summary>
    /// Returns "true" if "Apply all" applies what was found for the bot with the given index.
    /// </summary>
    private bool IsForApplyAll(int bot) => IsChanged(bot) && _uses[bot] == Use.None && !IsCheckWorse(bot);

    /// <summary>
    /// The lines to show, in the order of the list: each bot as it is and, below it, what was found for it.
    /// </summary>
    public IReadOnlyList<OptimizationLine> Lines
    {
        get
        {
            var result = new List<OptimizationLine>();

            for (var i = 0; i < _uses.Length; i++)
            {
                result.Add(CreatePresentLine(i));

                if (IsChanged(i))
                    result.Add(CreateFoundLine(i));
            }

            return result;
        }
    }

    /// <summary>
    /// Returns the line of the bot with the given index as it is.
    /// </summary>
    private OptimizationLine CreatePresentLine(int bot)
    {
        var (found, result) = (_outcome.Bots[bot], _outcome.Before.Bots[bot]);
        var figures = GetTuned(result);
        var tries = FormatCount(found.Tries);

        // What was found is said in the line below; here is why there is none.
        var note = IsChanged(bot) ? null
            : found.SkippedBecause ?? (found.IsComplete
                ? $"All {tries} sets of values tried: these are the best."
                : $"{tries} tries: nothing better found.");

        return new OptimizationLine(bot, false, figures != null ? result.Name : "⚠ " + result.Name,
            figures != null ? $"{result.Name}\n{result.Rule}" : result.Problem,
            figures != null ? FormatPercent(figures.Tuning) : NoFigure,
            figures?.Check != null ? FormatPercent(figures.Check.Value) : NoFigure, null,
            figures != null ? FormatCount(figures.Trades) : NoFigure, null, note, false, false, false, null);
    }

    /// <summary>
    /// Returns the line of what was found for the bot with the given index.
    /// </summary>
    private OptimizationLine CreateFoundLine(int bot)
    {
        var (found, result) = (_outcome.Bots[bot], _outcome.After.Bots[bot]);
        var figures = GetTuned(result);
        var tries = FormatCount(found.Tries);
        var isCheckWorse = IsCheckWorse(bot);
        var hasFewTrades = figures.Trades < FewTrades;
        var isFull = BotCount >= _maxBots;

        var note = _uses[bot] switch
        {
            Use.Applied => "✔ Applied.",
            Use.Copied => "✔ Added as a copy.",
            _ => found.IsComplete ? $"All {tries} sets of values tried: the best."
                : found.IsLocalBest ? $"{tries} tries: no single step improves it."
                : $"{tries} tries: the tries ran out.",
        };

        return new OptimizationLine(bot, true, "→ " + result.Name, $"{result.Name}\n{result.Rule}",
            FormatPercent(figures.Tuning),
            figures.Check != null ? FormatPercent(figures.Check.Value) + (isCheckWorse ? " ⚠" : string.Empty)
                : NoFigure,
            isCheckWorse
                ? "Worse than with the present parameters: the gain of the tuning part did not carry over to the " +
                  "part the search has not seen."
                : null,
            FormatCount(figures.Trades) + (hasFewTrades ? " (few)" : string.Empty),
            hasFewTrades
                ? $"Fewer than {FewTrades} purchases and sales: a return made by so few of them says little, " +
                  "however large it is."
                : null,
            note, true, _uses[bot] == Use.None, _uses[bot] == Use.None && !isFull,
            isFull && _uses[bot] == Use.None
                ? $"No more than {_maxBots} bots can be tested at once"
                : "Add a bot with these parameters below the present one, and keep both");
    }

    /// <summary>
    /// Lets what was found for the bot with the given index replace the parameters of the bot.
    /// Returns "false" if that can't be done (any more).
    /// </summary>
    public bool Apply(int bot) => Set(bot, Use.Applied);

    /// <summary>
    /// Lets what was found for the bot with the given index be added to the list, below the bot.
    /// Returns "false" if that can't be done (any more), also because the list is full.
    /// </summary>
    public bool Copy(int bot) => BotCount < _maxBots && Set(bot, Use.Copied);

    /// <summary>
    /// Uses what was found for the bot with the given index in the given way, if it is not used yet.
    /// </summary>
    private bool Set(int bot, Use use)
    {
        if (bot < 0 || bot >= _uses.Length || !IsChanged(bot) || _uses[bot] != Use.None)
            return false;

        _uses[bot] = use;
        return true;
    }

    /// <summary>
    /// Applies what was found for every bot it can be applied to without a warning (see
    /// <see cref="ApplyAllCount"/>) and returns the number of those bots.
    /// </summary>
    public int ApplyAll()
    {
        var bots = Enumerable.Range(0, _uses.Length).Where(IsForApplyAll).ToArray();

        foreach (var bot in bots)
            _uses[bot] = Use.Applied;

        return bots.Length;
    }

    /// <summary>
    /// Returns the list of bots as the view leaves it: every bot with the parameters it has or those that
    /// were applied, and the bots that were added right below the one they come from.
    /// </summary>
    public IReadOnlyList<OptimizedEntry> GetBots()
    {
        var result = new List<OptimizedEntry>();

        for (var i = 0; i < _uses.Length; i++)
        {
            var found = _outcome.Bots[i];
            result.Add(new OptimizedEntry((_uses[i] == Use.Applied ? found.Optimized : found.Original).Clone(), i,
                false));

            if (_uses[i] == Use.Copied)
                result.Add(new OptimizedEntry(found.Optimized.Clone(), i, true));
        }

        return result;
    }
}
