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

using BAnalyzer.DataStructures;
using BAnalyzerCore.Bots;

namespace BAnalyzer.Utils;

/// <summary>
/// Explanations shown by the "?" buttons of the backtester.
/// </summary>
public static class BacktestHelp
{
    /// <summary>
    /// Heading of the sections that help to choose a value.
    /// </summary>
    private const string Choose = "How to choose";

    /// <summary>
    /// Heading of the sections that help to read a result.
    /// </summary>
    private const string Read = "How to read it";

    /// <summary>The explanation of a bot whose kind this version of the program does not know.</summary>
    public static HelpTopic UnknownBot { get; } = new("Unknown kind of bot",
        "This bot was stored by another version of the program, and this version does not know its kind. " +
        "It can't be tested or edited.",
        new HelpSection("What to do", "Remove it from the list with \"X\"."));

    /// <summary>
    /// Returns the explanation of the given kind of bot.
    /// </summary>
    public static HelpTopic ForPreset(BotPreset preset)
    {
        ArgumentNullException.ThrowIfNull(preset);

        var sections = new List<HelpSection>
        {
            new("Where it does well", preset.Help.WorksWhen),
            new("Where it does badly", preset.Help.FailsWhen),
        };

        if (preset.Parameters.Count > 0)
            sections.Add(new HelpSection("Parameters",
                string.Join(", ", preset.Parameters.Select(x => x.Label)) +
                ". Each of them has a \"?\" of its own next to its input; \"Edit\" in the list of bots " +
                "opens the inputs."));

        return new HelpTopic($"{preset.Name} bot", preset.Help.Meaning, sections.ToArray());
    }

    /// <summary>
    /// Returns the explanation of the given parameter of the given kind of bot.
    /// </summary>
    public static HelpTopic ForParameter(BotPreset preset, BotParameter parameter)
    {
        ArgumentNullException.ThrowIfNull(preset);
        ArgumentNullException.ThrowIfNull(parameter);

        var sections = new List<HelpSection>
        {
            new(parameter.Kind == BotParameterKind.Network ? "Good to know" : Choose, parameter.Help.HowToChoose),
        };

        if (parameter.IsNumeric)
            sections.Add(new HelpSection("Values",
                $"Default: {parameter.Default}.\nAllowed: " +
                (parameter.AllowedNote ?? parameter.DescribeRange() +
                    (parameter.Kind == BotParameterKind.Integer ? ", whole numbers." : ".")) +
                (parameter.Help.Typical != null ? $"\nTypical: {parameter.Help.Typical}" : string.Empty)));
        else if (parameter.Kind == BotParameterKind.Choice)
            sections.Add(new HelpSection("Values",
                $"Default: {parameter.GetChoiceLabel(parameter.Default)}.\n" +
                $"Choices: {string.Join("; ", parameter.Choices.Select(x => x.Label))}."));

        return new HelpTopic($"{preset.Name}: {parameter.Label}", parameter.Help.Meaning, sections.ToArray());
    }

    /// <summary>Exchange, coin and candle size selectors.</summary>
    public static HelpTopic Market { get; } = new("Exchange, coin and candle size",
        "What is tested: the price history of the selected coin on the selected exchange. The candle size is the " +
        "time span of one candle, e.g. one hour. A bot decides once per candle, after it has closed; a bot on " +
        "the price itself, like a grid, has orders waiting at its levels and trades within the candle.",
        new HelpSection("How to choose the candle size",
            "Shorter candles: more decisions and more trades, so the fees weigh more. A bot that changes " +
            "its mind every few candles can lose to the fees alone.\n" +
            "Longer candles: fewer trades, but also fewer decisions to judge the bot by.\n" +
            "The periods of the bots count candles, so the same bot is a different one on another candle size.\n" +
            "Sizes from 15 minutes to a day are offered."),
        new HelpSection("The history",
            "The first backtest of a coin downloads its candles, which takes a moment. They are kept in the " +
            "folder BacktestData next to the settings of the program, and later backtests only fetch what is new."));

    /// <summary>The beginning and the end of the tested period.</summary>
    public static HelpTopic Period { get; } = new("Period",
        "The days to test, as year-month-day, in UTC. \"From\" is the first day. \"To\" is the last day; leave it " +
        "empty to test up to the last closed candle.",
        new HelpSection(Choose,
            "A longer period contains more kinds of market, so the result depends less on luck. A period in which " +
            "the price only rose makes almost any bot look good.\n" +
            "If the coin was listed later than \"From\", the test starts with its first candles and says so.\n" +
            "If the exchange can't be reached, the test uses the candles it has stored, without the last one, " +
            "which may have been stored before it closed."),
        new HelpSection("Before the period",
            "The indicators need some candles before they have a value. Those are taken from before \"From\", " +
            "so that a bot can decide from the first candle of the period on. Every bot gets exactly as many " +
            "of them as it needs, so its result does not depend on the other bots in the list.\n" +
            "If the history does not go back that far (a coin that was listed shortly before \"From\", or a " +
            "bot with very long periods), the test says so: such a bot holds USDT, or decides less reliably, " +
            "until it has seen enough candles.\n" +
            "A bot that would not have seen enough of them by the end of the period is marked " +
            "with ⚠ and not tested."));

    /// <summary>The fee.</summary>
    public static HelpTopic Fee { get; } = new("Fee",
        "The share of every purchase and every sale that goes to the exchange, in percent. It is taken from what is " +
        "received, as in the Trade Simulator.",
        new HelpSection(Choose,
            "Exchanges charge about 0.1 % for a spot trade. Enter 0 to see what a bot would make without " +
            "fees, and compare: the difference is what trading often costs."),
        new HelpSection("Why it matters",
            "A bot that trades 1,000 times with all its money at 0.1 % keeps about 37 % of it before any gain " +
            "or loss; a bot with several steps pays the fee on the part it moves. " +
            "Look at the number of trades next to the return."),
        new HelpSection("Values", "Default: 0.1.\nAllowed: 0 to 10."));

    /// <summary>The part of the period that is set aside for checking.</summary>
    public static HelpTopic Check { get; } = new("Check the last … %",
        "The share of the period, at its end, that is set aside for checking. The days before it are the tuning " +
        "part. The table shows the return and the Sharpe ratio of every bot for the two parts, next to those of " +
        "the whole period, and the chart marks where the check part begins.",
        new HelpSection("Why",
            "The parameters of the bots can be changed, and it is tempting to change them until the result looks " +
            "good. But the best of many tries looks good on the history it was picked on even if none of them " +
            "has any skill: with enough tries one is lucky. The check part is history the tuning has not used, " +
            "so a bot can't have been fitted to it."),
        new HelpSection("How to use it",
            "Change the parameters by the columns of the tuning part only, by hand or with \"Optimize\", which " +
            "searches for them on that part. When you are done, look at the check part once. A setting that is " +
            "good in the tuning part and bad in the check part was fitted to the past and is not worth more " +
            "than its check result.\n" +
            "Nothing stops you from tuning by the check columns as well. If you do, they stop being a check, " +
            "and only a new stretch of history can tell you what the bot is worth."),
        new HelpSection("Good to know",
            "The bots run through the whole period without interruption; only the figures are split. The two " +
            "returns together give the return of the whole period.\n" +
            "The split is made by days, so at least one day goes to each part. A short check part says little: " +
            "it may happen to be a rising or a falling stretch."),
        new HelpSection("Values",
            "Default: 30.\nAllowed: 0 to 90, whole numbers. 0 does not split the period.\nTypical: 20 to 40."));

    /// <summary>The search for the parameters of the bots.</summary>
    public static HelpTopic Optimize { get; } = new("Optimize",
        "Searches, for every bot of the list, for the parameters that give the highest return in the tuning part " +
        "of the period, after fees. Nothing is changed by the search: it ends with a view of what was found, " +
        "and you decide what to take over.",
        new HelpSection("What is searched",
            "Only numbers: periods, widths, levels. What a bot is stays as it is: its kind, its choices, its " +
            "network and the number of its steps.\n" +
            "A period is tried up to a fifth of the number of candles of the tuning part. Beyond that a bot " +
            "makes a handful of trades, and its return is luck.\n" +
            "The parameters a bot has are one of the tries, so what is found is never worse in the tuning part.\n" +
            "\"Buy and hold\" has nothing to search, and a bot that can't be tested is left out; the result " +
            "says why."),
        new HelpSection("How it searches",
            "Up to 4,000 different sets of values are tried per bot, each with a replay of the bot like that of " +
            "\"Run\". A bot with fewer possible sets is tried completely, which gives the best one without " +
            "doubt. For the others the search looks over the whole range, refines around the best places and " +
            "ends with single steps: it finds good values, not provably the best ones.\n" +
            "The same search gives the same result every time."),
        new HelpSection("How long it takes",
            "A second or two with daily candles, a few seconds with hourly candles over two years, and longer " +
            "the smaller the candles and the longer the period are. The bots are searched at the same time. " +
            "The status line says how far the search is.\n" +
            "\"Cancel\" stops it. A cancelled search changes nothing and shows no result.\n" +
            "The list of bots can't be changed while the search runs."),
        new HelpSection("The check part",
            "The search never looks at the part that \"Check the last … %\" sets aside, so that part shows what " +
            "the found parameters are worth.\n" +
            "With 0 % nothing is set aside. The search is then fitted to the whole period, nothing shows what " +
            "the result is worth, and the program asks before it starts."),
        new HelpSection(Read,
            "The best of thousands of tries looks good on the history it was picked on, to a large part by " +
            "luck. The \"?\" of the result view says how to read what was found."));

    /// <summary>The view of what an optimization has found.</summary>
    public static HelpTopic OptimizationResult { get; } = new("Optimization result",
        "Each bot has a line that shows what it makes with the parameters it has. Below it, marked with →, is " +
        "what it makes with the parameters the search has found. A bot without such a line was not optimized, " +
        "or nothing better was found for it; its line says which. Nothing is changed until you press " +
        "\"Apply\", \"Copy\" or \"Apply all\".",
        new HelpSection("The columns",
            "Tuning part: the return of the part of the period the search has maximized, after fees.\n" +
            "Check part: the return of the part the search has not seen.\n" +
            "Trades: the number of purchases and sales of the tuning part.\n" +
            "The note of a found bot says how much the search knows. \"All … sets of values tried\": the result " +
            "is the best there is for the tuning part. \"No single step improves it\": a good result, not " +
            "provably the best. \"The tries ran out\": the search stopped before it knew that much."),
        new HelpSection(Read,
            "The tuning return of a found bot is not a forecast. It is the best of thousands of tries, and the " +
            "best of thousands of tries is good by luck to a large part.\n" +
            "The check part is the fair figure. A bot that gains much in the tuning part and loses in the check " +
            "part was fitted to the past.\n" +
            "The check part wears out. If you optimize, look at the check part, change the period or the list " +
            "and optimize again, the check part becomes a second tuning part. Look at it once.\n" +
            "Compare with \"Buy and hold\" in the check part, not with zero.\n" +
            "The view does not rank the bots and does not recommend one."),
        new HelpSection("The marks",
            "⚠ next to a check return: the found parameters do worse in the check part than those the bot has. " +
            "The gain of the tuning part did not carry over.\n" +
            $"(few) next to a number of trades: fewer than {OptimizationResultModel.FewTrades} purchases and " +
            "sales in the tuning part. A return made by so few of them says little, however large it is.\n" +
            "⚠ before a name: the bot could not be tested; point at the name to see why."),
        new HelpSection("Taking it over",
            "Apply: the found parameters replace those of the bot. It keeps its place in the list and its " +
            "color.\n" +
            "Copy: a bot with the found parameters is added below the present one, and both stay. It can't be " +
            $"done when the list is full ({BotCatalog.MaxBots} bots).\n" +
            "Apply all: applies what was found for every bot, except where it is applied or added already and " +
            "where the check part got worse (⚠). It asks first and names the number of bots.\n" +
            "Close: if something was applied or added, the backtest of the new list starts at once, so that " +
            "the table and the chart show the bots of the list."));

    /// <summary>The list of bots.</summary>
    public static HelpTopic Bots { get; } = new("Bots",
        "The trading rules that are tested. A bot watches one number (the price, an average, an index, the " +
        "forecast of a network) and moves its money into the coin and back when that number passes the levels " +
        "of the bot. It decides after a candle has closed and trades at that closing price, so it never uses " +
        "a price that was not known yet.",
        new HelpSection("Kinds of bots",
            "Buy and hold: buys at the start and keeps the coin; the yardstick.\n" +
            "SMA, SMA crossover, MACD: trend followers; they hold the coin while the price is rising by their " +
            "measure.\n" +
            "Bollinger, RSI: bets on a return; they buy after a fall that went far and sell after a rise.\n" +
            "Grid: buys a part of the money at each of several price levels and sells it one level higher.\n" +
            "RNN: follows a network trained with RnnPredictor.\n" +
            "Custom: the general bot all the others are made of, with everything open."),
        new HelpSection("Steps",
            "Most bots are all in the coin or all in USDT. A grid and a custom bot can have several steps: the " +
            "money is divided into as many equal parts, and each step moves its part at its own level. What a " +
            "part gains or loses stays with that part.\n" +
            "A bot on the price itself (a grid) does not wait for the close: its orders wait at the levels and " +
            "are filled when a candle touches them, at the level, or at the opening price of a candle that " +
            "opens beyond it, once per step and candle at most. The smaller the candles, the more accurate " +
            "that is."),
        new HelpSection("Changing the list",
            "Add: choose a kind of bot in the list next to the button and press \"Add\". A bot with parameters " +
            "opens them at once.\n" +
            "Edit: change the parameters of a bot.\n" +
            "Copy: add a second bot of the same kind with the same parameters, to change one of them and see the " +
            "two side by side, e.g. SMA(20) next to SMA(50).\n" +
            "▶: start a bot with these parameters in the Trade Simulator, where it trades from now on with " +
            "pretend money.\n" +
            "X: remove the bot. \"Buy and hold\" stays: it is what the others are compared with.\n" +
            "Defaults: back to the five bots the list starts with, after a question.\n" +
            $"Up to {BotCatalog.MaxBots} bots can be tested at once. The list is remembered."),
        new HelpSection("What each bot does",
            "The \"?\" next to a bot explains its rule, and where it does well and badly. The \"?\" next to " +
            "each parameter, in \"Edit\", explains the parameter and how to choose it."),
        new HelpSection("Good to know",
            "The dot before the name has the color of the bot's curve in the chart. A bot keeps its color " +
            "for as long as it is in the list.\n" +
            "Nothing is traded at a candle without trading (a gap in the history). What is held at the end is " +
            "valued at the last price, without a fee.\n" +
            "After a change of the list the table and the chart still show the last run, and a note above the " +
            "list says so: press \"Run\" to test the new list."));

    /// <summary>The figures of the results.</summary>
    public static HelpTopic Figures { get; } = new("Return, Sharpe ratio, trades",
        "What each bot made, after fees.",
        new HelpSection("Return", "The change of the value of the account from the start to the end of the period."),
        new HelpSection("Sharpe ratio",
            "The mean daily return divided by its deviation and multiplied by √365, with a risk-free rate of zero. " +
            "It compares the gain with the swings it came with: of two bots with the same return, the one " +
            "with the higher ratio got there more steadily. It is calculated as in the Trade Simulator, from the " +
            "value of the account at the end of each UTC day the period covers completely."),
        new HelpSection("Tuning part and Check part",
            "The return and, after the slash, the Sharpe ratio over the two parts of the period (see the \"?\" " +
            "of \"Check the last … %\"). The columns are hidden when the period is not split."),
        new HelpSection("Trades",
            "The number of purchases and sales, of all the steps of a bot together. Each of them cost the fee on " +
            "the part of the money it moved."),
        new HelpSection("In the market",
            "The share of the time the money was in the coin. For a bot with several steps it is the average " +
            "share of the parts that were in the coin."),
        new HelpSection(Read,
            "Compare every bot with \"Buy and hold\". A bot that lost less in a falling market did " +
            "something useful even with a negative return.\n" +
            "A bot marked with ⚠ was not tested; hover over its name, or read the line above the table, for " +
            "the reason.\n" +
            "Past results say little about the future."));

    /// <summary>The columns of the months.</summary>
    public static HelpTopic Months { get; } = new("Rising, flat and falling months",
        "A bot that keeps up with a rising market may do nothing for a falling one. So the calendar months of " +
        "the period are sorted by what the price did in them, and each bot gets figures for each kind.",
        new HelpSection("The kinds",
            "Rising: the price gained 10 % or more within the month.\n" +
            "Falling: it lost 10 % or more.\n" +
            "Flat: it changed by less.\n" +
            "The number in the header of a column is the number of such months in the period."),
        new HelpSection(Read,
            "Each cell shows the return of the bot over the months of that kind, and after the slash its " +
            "Sharpe ratio over those months.\n" +
            "A dash means that the period has no month of that kind. A month at the edge of the period counts " +
            "with the days that belong to the period."));

    /// <summary>The chart.</summary>
    public static HelpTopic Chart { get; } = new("Chart",
        "The return of each bot over time, in percent: the value of its account at the end of each day, " +
        "compared with the start. The days and the time axis are UTC.",
        new HelpSection(Read,
            "The thick line is \"Buy and hold\", that is, the price itself. A flat stretch of another line is a time " +
            "the bot held USDT.\n" +
            "The dashed vertical line is where the check part of the period begins.\n" +
            "Look at where the lines part: that is where a bot avoided a fall, or missed a rise."));
}
