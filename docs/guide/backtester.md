# Backtester

[← Back to the overview](../../README.md)

**Tools → Backtester** replays the price history of a coin through trading bots: simple trading rules whose parameters you can
change and, if you have one, a network trained with [RnnPredictor](rnn-predictor.md). It shows what each of them would have made.
No real money is involved, and nothing is traded.

## Run a backtest

1. Select the exchange, the coin and the candle size. Every bot decides once per candle.
2. Enter the first day of the period under **From**, as year-month-day. Leave **To** empty to test up to now.
3. Enter the **Fee** that is charged on every purchase and sale.
4. Press **Run**. The first run for a coin downloads its history, which takes a moment; later runs only fetch what is new.

The **?** buttons next to the inputs, the bots and the results explain what each of them means.

## The bots

A bot is a trading rule. It holds either the coin or USDT, with everything it has. The list starts with these five:

| Bot | Holds the coin |
|---|---|
| Buy and hold | Always. It is the yardstick for the others, and it stays in the list. |
| SMA(20) | While the price is above its average of the last 20 candles. |
| SMA(20/50) crossover | While the average of the last 20 candles is above the average of the last 50. |
| MACD(12,26,9) | While the MACD line is above its signal line. |
| Bollinger(20,2) | From a close below the lower Bollinger band until a close above the upper one. |

A sixth kind, **RNN**, follows a network trained with RnnPredictor; see [Testing a network](#testing-a-network).

### Changing the list

* **Add:** choose a kind of bot in the list next to the button and press **Add**. Its parameters open at once.
* **Edit:** change the parameters of a bot, for example the period of an average.
* **Copy:** add a second bot of the same kind, to change one parameter and see the two side by side, such as SMA(20) next to
  SMA(50).
* **X:** remove a bot.
* **Defaults:** go back to the five bots above, after a question.

Up to 12 bots can be tested at once, and the list is remembered. The dot before a name has the color of that bot's curve in the
chart, and a bot keeps its color for as long as it is in the list. After a change of the list the table and the chart still show
the last run, and a note above the list says so: press **Run** again.

Every parameter has a **?** next to it in the window that opens with **Edit**. It says what the parameter is, what a smaller and a
larger value do, and which values are allowed and usual. The **?** next to a bot in the list explains its rule and the markets it
does well and badly in.

## Tuning and checking

The parameters can be changed until the result looks good. But the best of many tries looks good on the history it was picked on
even if none of them has any skill. So the period is split:

* **Check the last … %** sets the share of the period, at its end, that is set aside for checking (30 % by default; 0 does not
  split). The days before it are the tuning part.
* The columns **Tuning part** and **Check part** show the return and the Sharpe ratio of every bot for the two parts. The chart
  marks where the check part begins with a dashed line.
* Change the parameters by the tuning part only, and look at the check part once, when you are done. A setting that is good in
  the tuning part and bad in the check part was fitted to the past.

The bots run through the whole period without interruption; only the figures are split.

## How it is calculated

* A bot decides after a candle has closed and trades at that closing price. The position then earns the return of the next
  candle, so a decision never uses a price that was not known when it was made.
* The fee is taken from what is received, as in the [Trade Simulator](trade-simulator.md). What is held at the end is valued at the
  last price without a fee.
* Nothing is traded at a candle without trading (a gap in the history).
* The indicators need some candles before they have a value. Every bot gets as many candles from before the period as it needs,
  and no more, so the result of a bot does not depend on the other bots in the list. A bot that keeps what it has between two
  signals, like Bollinger, starts without the coin: the first candle it decides on is the last one before the period.
* If the history does not go back that far, the test says which bots had too little of it: such a bot holds USDT, or decides
  less reliably, until it has seen enough candles. A bot that would not have seen enough by the end of the period is marked
  with ⚠ and not tested.
* **Return**, **Sharpe ratio** and the full days are calculated as in the Trade Simulator: from the value of the account at the end
  of each UTC day.
* **Trades** counts purchases and sales. **In the market** is the share of the candles the coin was held during.
* The chart shows the return of each bot over time.

## Rising, flat and falling months

A bot that keeps up with a rising market may do nothing for a falling one. So the calendar months of the period are sorted by
what the price did in them: a month is **rising** if the price gained 10 % or more in it, **falling** if it lost 10 % or more, and
**flat** otherwise. The three columns show the return and the Sharpe ratio of each bot over the months of each kind, and the
headers show how many such months there were.

A month at the beginning or at the end of the period counts with the days that belong to the period only: nine days that lost 20 %
make a falling month.

## Testing a network

Add a bot of the kind **RNN**. Its **Network** list offers the networks that RnnPredictor has trained for the selected exchange, coin
and candle size. They are read from `RnnPredictorData\Models` next to the program. The bot holds the coin after each candle for which
the network gives the next one a probability of closing higher above **Hold above P(up)**. The name of the bot shows when its
network was saved, as the entries of the list do, so two networks can be told apart.

A network is tested only on candles it was not trained on. Each entry of the list shows the day from which that is the case, and the
button **Test from …** above the bots moves **From** there. If the period starts earlier, or the network belongs to another coin or
candle size, the other bots are still tested and the network is marked with ⚠.

Keep in mind:

* **Fees decide.** A network that changes its mind every few candles pays the fee every time. Look at **Trades**. With a higher
  **Hold above P(up)** the network holds the coin only when it is more confident. The default, 0.55, is the one RnnPredictor uses
  in its own backtest, so the two agree.
* **Do not tune on the test.** A threshold that was picked because it gives the best result for the tested period makes that
  result too good. Pick it beforehand, or judge it by the check part.
* **Missing predictions.** The network needs an unbroken stretch of candles before each prediction, of its auxiliary coin too. After
  a candle it has no prediction for it holds USDT, and a warning says how often that happened. If it has no prediction at all, it is
  marked with ⚠ instead of being shown with a return of zero.
* The settings RnnPredictor trains with were themselves chosen on past data, so even this test is slightly optimistic.
* A result of a few months, on one coin, says little about the future.

## Good to know

* The history is kept in `BacktestData\Cache` next to the program's settings. It is separate from the cache of RnnPredictor, so the
  two programs can run at the same time.
* If the exchange can't be reached, the backtest uses the history it has and says so. It leaves out the last candle it has stored,
  which may have been stored before it closed.
* All dates and days are UTC, the chart included.
* Candle sizes from 15 minutes to a day are offered.
