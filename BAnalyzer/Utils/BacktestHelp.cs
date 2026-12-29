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

    /// <summary>Exchange, coin and candle size selectors.</summary>
    public static HelpTopic Market { get; } = new("Exchange, coin and candle size",
        "What is tested: the price history of the selected coin on the selected exchange. The candle size is the " +
        "time span of one candle, e.g. one hour. Every strategy decides once per candle, after it has closed.",
        new HelpSection("How to choose the candle size",
            "Shorter candles: more decisions and more trades, so the fees weigh more. A strategy that changes " +
            "its mind every few candles can lose to the fees alone.\n" +
            "Longer candles: fewer trades, but also fewer decisions to judge the strategy by.\n" +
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
            "the price only rose makes almost any strategy look good.\n" +
            "If the coin was listed later than \"From\", the test starts with its first candles and says so.\n" +
            "If the exchange can't be reached, the test uses the candles it has stored, without the last one, " +
            "which may have been stored before it closed."),
        new HelpSection("Before the period",
            "The indicators need some candles before they have a value. Those are taken from before \"From\", " +
            "so every strategy can decide from the first candle of the period on."));

    /// <summary>The fee.</summary>
    public static HelpTopic Fee { get; } = new("Fee",
        "The share of every purchase and every sale that goes to the exchange, in percent. It is taken from what is " +
        "received, as in the Trade Simulator.",
        new HelpSection(Choose,
            "Exchanges charge about 0.1 % for a spot trade. Enter 0 to see what a strategy would make without " +
            "fees, and compare: the difference is what trading often costs."),
        new HelpSection("Why it matters",
            "A strategy that trades 1,000 times at 0.1 % keeps about 37 % of its money before any gain or loss. " +
            "Look at the number of trades next to the return."));

    /// <summary>The list of networks.</summary>
    public static HelpTopic Network { get; } = new("Network",
        "A neural network trained with RnnPredictor can be tested as one more strategy. The list shows the networks " +
        "trained for the selected exchange, coin and candle size; they are read from the folder " +
        "RnnPredictorData\\Models next to the program.",
        new HelpSection("An honest test",
            "A network has seen a part of the history while it was trained, and would look better on that part " +
            "than it is. So it is tested only on the candles after its training and validation data. Each entry " +
            "of the list shows the day from which that is the case, and the button next to it moves \"From\" there.\n" +
            "If the period starts earlier, the other strategies are still tested and the network is marked with ⚠."),
        new HelpSection(Read,
            "After each candle the network gives the probability that the next candle closes higher. It holds the " +
            "coin while that probability is above \"P(up) >\".\n" +
            "The settings a network is trained with were themselves chosen on past data, so even this test is " +
            "slightly optimistic. A result of a few months on one coin says little about the future."),
        new HelpSection("Missing predictions",
            "The network needs an unbroken stretch of candles before each prediction, of its auxiliary coin too. " +
            "After a candle it has no prediction for it holds USDT, and a warning says how often that happened. " +
            "If it has no prediction at all, it is marked with ⚠ and not tested."));

    /// <summary>The probability the network has to exceed.</summary>
    public static HelpTopic Threshold { get; } = new("P(up) >",
        "The network holds the coin after a candle only if it gives the next candle a probability of closing " +
        "higher above this value (from 0.5 to 0.99).",
        new HelpSection(Choose,
            "0.5 follows every prediction of \"up\", however weak. That means many trades, and many fees.\n" +
            "A higher value keeps only the predictions the network is more confident about: fewer trades and " +
            "less time in the market. Too high a value leaves no trades at all.\n" +
            "The default, 0.55, is the one RnnPredictor uses in its own backtest, so the two agree."),
        new HelpSection("Do not tune it on the test",
            "A value that was picked because it gives the best result for the tested period makes that result " +
            "too good. Pick it beforehand, or on another period."));

    /// <summary>The strategies.</summary>
    public static HelpTopic Strategies { get; } = new("Strategies",
        "Every strategy holds either the coin or USDT, with everything it has. It decides after a candle has closed " +
        "and trades at that closing price, so it never uses a price that was not known yet.",
        new HelpSection("Buy and hold", "Buys at the start and never sells. It is the yardstick for the others."),
        new HelpSection("SMA(20)", "Holds the coin while the price is above its average of the last 20 candles."),
        new HelpSection("SMA(20/50) crossover",
            "Holds the coin while the average of the last 20 candles is above the average of the last 50."),
        new HelpSection("MACD(12,26,9)", "Holds the coin while the MACD line is above its signal line."),
        new HelpSection("Bollinger(20,2)",
            "Buys when the price closes below the lower Bollinger band and sells when it closes above the upper " +
            "one. It starts without the coin."),
        new HelpSection("RNN",
            "Holds the coin while the selected network predicts \"up\" (see the help of \"Network\")."),
        new HelpSection("Good to know",
            "Nothing is traded at a candle without trading (a gap in the history). What is held at the end is " +
            "valued at the last price, without a fee. Hover over the name of a strategy to see its rule."));

    /// <summary>The figures of the results.</summary>
    public static HelpTopic Figures { get; } = new("Return, Sharpe ratio, trades",
        "What each strategy made over the whole period, after fees.",
        new HelpSection("Return", "The change of the value of the account from the start to the end of the period."),
        new HelpSection("Sharpe ratio",
            "The mean daily return divided by its deviation and multiplied by √365, with a risk-free rate of zero. " +
            "It compares the gain with the swings it came with: of two strategies with the same return, the one " +
            "with the higher ratio got there more steadily. It is calculated as in the Trade Simulator, from the " +
            "value of the account at the end of each UTC day the period covers completely."),
        new HelpSection("Trades", "The number of purchases and sales. Each of them cost the fee."),
        new HelpSection("In the market", "The share of the candles the coin was held during."),
        new HelpSection(Read,
            "Compare every strategy with \"Buy and hold\". A strategy that lost less in a falling market did " +
            "something useful even with a negative return.\n" +
            "Past results say little about the future, and the parameters of these strategies are the " +
            "conventional ones, not tuned to the coin."));

    /// <summary>The columns of the months.</summary>
    public static HelpTopic Months { get; } = new("Rising, flat and falling months",
        "A strategy that keeps up with a rising market may do nothing for a falling one. So the calendar months of " +
        "the period are sorted by what the price did in them, and each strategy gets figures for each kind.",
        new HelpSection("The kinds",
            "Rising: the price gained 10 % or more within the month.\n" +
            "Falling: it lost 10 % or more.\n" +
            "Flat: it changed by less.\n" +
            "The number in the header of a column is the number of such months in the period."),
        new HelpSection(Read,
            "Each cell shows the return of the strategy over the months of that kind, and after the slash its " +
            "Sharpe ratio over those months.\n" +
            "A dash means that the period has no month of that kind. A month at the edge of the period counts " +
            "with the days that belong to the period."));

    /// <summary>The chart.</summary>
    public static HelpTopic Chart { get; } = new("Chart",
        "The return of each strategy over time, in percent: the value of its account at the end of each day, " +
        "compared with the start. The days and the time axis are UTC.",
        new HelpSection(Read,
            "The thick line is \"Buy and hold\", that is, the price itself. A flat stretch of another line is a time " +
            "the strategy held USDT.\n" +
            "Look at where the lines part: that is where a strategy avoided a fall, or missed a rise."));
}
