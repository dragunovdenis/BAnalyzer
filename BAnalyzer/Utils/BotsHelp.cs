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
/// The explanations behind the "?" buttons of the bots of the Trade Simulator.
/// </summary>
public static class BotsHelp
{
    /// <summary>
    /// What a bot does differently from its backtest.
    /// </summary>
    private static readonly HelpSection Differences = new("Not the same as a backtest",
        "The rule is the same, the surroundings are not:\n" +
        "Price: a backtest trades at the closing price of a candle, or exactly at a level. A running bot trades at " +
        "the price a moment later, a few seconds after the candle has closed or the level was reached.\n" +
        "A grid can trade a level more than once within a candle here; a backtest counts one change per candle.\n" +
        "Interruptions: a backtest has none. A bot only runs while BAnalyzer does.");

    /// <summary>
    /// What happens to a bot while the application is not running.
    /// </summary>
    private static readonly HelpSection Interruptions = new("While BAnalyzer is closed",
        "The bots stand still. When BAnalyzer runs again, a bot looks at the market as it is then and brings its " +
        "steps to what its rule asks for at that moment, at the price of that moment. The trades it would have made " +
        "in between are not made up afterwards. The journal says how long the bot was not following the market.");

    /// <summary>The list of the bots.</summary>
    public static HelpTopic Bots { get; } = new("Bots in the Trade Simulator",
        "A bot trades by its rule, on its own, with pretend money: nothing here can place a real order. Every bot " +
        "has an account of its own, apart from yours and from those of the other bots. Select an account at the top, " +
        "or a bot in the list, to see what it holds, how it does and what it has traded.",
        new HelpSection("The list",
            "Value: what the account of the bot is worth now.\n" +
            "Return: the change of that value since the start, after fees.\n" +
            "Holding: what buying the coin at the start of the bot and keeping it would have made, with the same " +
            "fee. A bot that does not do better than that has not earned its trades.\n" +
            "Trades: the number of purchases and sales.\n" +
            "⚠ next to the state: something keeps the bot from deciding at the moment. It goes on by itself " +
            "when that is over."),
        new HelpSection("Buttons",
            "Start a bot…: choose a market, a kind of bot and its money. The Backtester can start a bot " +
            "of its list too, with \"▶\".\n" +
            "Pause: the bot does nothing until \"Resume\"; what it holds stays as it is.\n" +
            "Stop…: ends the bot for good, with or without selling what it holds. Its account stays.\n" +
            "Delete…: removes the bot, its account and its journal.\n" +
            "The parameters of a bot do not change while it exists: to change one, stop it and start another.\n" +
            $"Up to {BotRunner.MaxRunning} bots can run at the same time."),
        new HelpSection("When a bot trades",
            "Most bots decide once per candle, a few seconds after it has closed. A new one makes its first decision " +
            "when the current candle closes, which can take a day on daily candles.\n" +
            "A bot on the price itself (a grid, buy and hold) looks at the price every few seconds."),
        Interruptions, Differences);

    /// <summary>The journal of a bot.</summary>
    public static HelpTopic Journal { get; } = new("Journal",
        "What the bot has done and why, the newest first: every trade with the value of the indicator that caused " +
        "it, the pauses, the orders its account has refused, and the stretches of time it was not following " +
        "the market.",
        new HelpSection("Why the gaps matter",
            "A bot that was interrupted has missed trades, good and bad ones. Its result is then not the result of " +
            "its rule, and can't be compared with a backtest over the same time."),
        new HelpSection("Length",
            $"The journal keeps the last {RunningBot.MaxJournalLength:N0} records. The trades themselves are all " +
            "kept in the account."));

    /// <summary>The window that starts a bot.</summary>
    public static HelpTopic Start { get; } = new("Start a bot",
        "The bot gets an account of its own with the money you enter and trades in it by its rule while BAnalyzer is " +
        "running. It is pretend money: nothing here can place a real order.",
        new HelpSection("When it begins",
            "A bot that decides on candles makes its first decision when the current candle closes. A bot on the " +
            "price itself (a grid, buy and hold) begins within a few seconds; levels in percent refer to the price " +
            "of that moment."),
        Interruptions, Differences,
        new HelpSection("Test it first",
            "The Backtester shows what the same bot would have made on the past. Past results say little about the " +
            "future, and a bot that was tuned until it looked good says even less."));

    /// <summary>The market of a new bot.</summary>
    public static HelpTopic Market { get; } = new("Exchange, coin and candle size",
        "Where the bot trades, and how often it decides: once per candle, after it has closed. A bot on the price " +
        "itself does not use the candles.",
        new HelpSection("How to choose",
            "The periods of a bot count candles, so the same bot is a different one on another candle size. Use the " +
            "size it was tested on.\n" +
            "Small candles mean more decisions, more trades and more fees. On daily candles a bot decides once a " +
            "day, just after midnight UTC, and BAnalyzer has to be running some time after that.\n" +
            "A network only fits the exchange, the coin and the candle size it was trained for."));

    /// <summary>The money of a new bot.</summary>
    public static HelpTopic Capital { get; } = new("Capital",
        "The pretend money (USDT) the bot gets. It appears in the account of the bot, as a deposit does; nothing is " +
        "taken from your own simulated account. Nothing can be added or taken out later.",
        new HelpSection("How to choose",
            "The return in percent does not depend on it. A bot with several steps divides it into as many equal " +
            "parts, so a grid with 10 grids and 1,000 USDT trades 100 USDT at a time."),
        new HelpSection("Values", $"Allowed: from {BotRunner.MinCapital:N0} USDT."));

    /// <summary>The fee of a new bot.</summary>
    public static HelpTopic Fee { get; } = new("Fee",
        "The share of every purchase and every sale of the bot that goes to the exchange, in percent. It is taken " +
        "from what is received and does not change while the bot exists.",
        new HelpSection("How to choose",
            "Exchanges charge about 0.1 % for a spot trade. Use the fee the bot was tested with, or the results " +
            "can't be compared."),
        new HelpSection("Values", "Default: 0.1.\nAllowed: 0 to 10."));
}
