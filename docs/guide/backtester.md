# Backtester

[← Back to the overview](../../README.md)

**Tools → Backtester** replays the price history of a coin through trading bots: simple trading rules whose parameters you can
change and, if you have one, a network trained with [RnnPredictor](rnn-predictor.md). It shows what each of them would have made.
No real money is involved, and nothing is traded.

![Six bots over two years of Bitcoin prices](../../Image/BAnalyzer_backtester.png)

## Run a backtest

1. Select the exchange, the coin and the candle size. A bot decides once per candle; a grid trades at its levels within it.
2. Enter the first day of the period under **From**, as year-month-day. Leave **To** empty to test up to now.
3. Enter the **Fee** that is charged on every purchase and sale.
4. Press **Run**. The first run for a coin downloads its history, which takes a moment; later runs only fetch what is new.

The **?** buttons next to the inputs, the bots and the results explain what each of them means.

## The bots

A bot is a trading rule. It watches one number (the price, an average, an index, the forecast of a network) and moves its money
into the coin and back when that number passes the levels of the bot. The list starts with these five:

| Bot | Holds the coin |
|---|---|
| Buy and hold | Always. It is the yardstick for the others, and it stays in the list. |
| SMA(20) | While the price is above its average of the last 20 candles. |
| SMA(20/50) crossover | While the average of the last 20 candles is above the average of the last 50. |
| MACD(12,26,9) | While the MACD line is above its signal line. |
| Bollinger(20,2) | From a close below the lower Bollinger band until a close above the upper one. |

These kinds can be added:

| Kind | What it does |
|---|---|
| SMA, SMA crossover, MACD, Bollinger | As above, with the periods and the width you choose. |
| RSI | Buys when the RSI closes below one level (30) and sells when it closes above another (70). |
| Grid | Buys a part of the money at each of several price levels and sells it one level higher; see [Grid](#grid). |
| RNN | Follows a network trained with RnnPredictor; see [Testing a network](#testing-a-network). |
| Custom | The general bot, with everything open; see [The general bot](#the-general-bot). |

### Changing the list

* **Add:** choose a kind of bot in the list next to the button and press **Add**. Its parameters open at once.
* **Edit:** change the parameters of a bot, for example the period of an average.
* **Copy:** add a second bot of the same kind, to change one parameter and see the two side by side, such as SMA(20) next to
  SMA(50).
* **▶:** start a bot with these parameters in the [Trade Simulator](trade-simulator.md#bots), where it trades from now on with
  pretend money.
* **X:** remove a bot.
* **Defaults:** go back to the five bots above, after a question.

Up to 12 bots can be tested at once, and the list is remembered. The dot before a name has the color of that bot's curve in the
chart, and a bot keeps its color for as long as it is in the list. After a change of the list the table and the chart still show
the last run, and a note above the list says so: press **Run** again.

Every parameter has a **?** next to it in the window that opens with **Edit**. It says what the parameter is, what a smaller and a
larger value do, and which values are allowed and usual. The **?** next to a bot in the list explains its rule and the markets it
does well and badly in.

## The general bot

All the bots are one bot with different settings. It has:

* an **indicator**: the number it watches. It is the price itself, the price against its average, the short average against the
  long one, the MACD line against its signal line, the place of the price in its Bollinger band, the RSI, or the probability of
  "up" of a network;
* a **direction**. *Buy what rises* (a trend follower): a step buys when the indicator is above its buy level and sells when the
  indicator is at or below its sell level. *Buy what fell* (a bet on a return): a step buys when the indicator is below its buy
  level and sells when it is above its sell level;
* one or more **steps**. The money is divided into as many equal parts as there are steps, and each step moves its part into the
  coin and back at its own two levels. What a part gains or loses stays with that part. While the indicator has no value, every
  step is in USDT.

So "SMA(20)" is one step that buys what rises, on the price against its average, with both levels at 0. "Bollinger(20,2)" is one
step that buys what fell, on the place in the band, buying below 0 (the lower band) and selling above 1 (the upper one).

The kind **Custom** leaves all of this open. Three things it is for:

* **A trend follower that does not trade at every crossing.** With a *sell distance* above 0 the sell level lies below the buy
  level: the bot buys above the level and sells only when the indicator has fallen clearly below it. The kind **RNN** has this
  built in: **Buy above P(up)** 0.55 with **Sell at or below P(up)** 0.50 keeps the coin until the network has changed its mind.
* **Buying in portions.** Several steps with buy levels between a *first* and a *last* one: a quarter of the money at an RSI of
  35, 30, 25 and 20 instead of everything at 30.
* **A ladder of orders on the price**, of which the grid is the best known.

Every setting that can be changed is one more way to fit the past by luck, and Custom has many. Judge such a bot by the check
part of the period (see below), and try it on another period and another coin.

### Grid

A grid divides the range between a lower and an upper bound into grids, and the money into as many parts. Each part buys when
the price comes down to the lower level of its grid and sells when it comes up to the upper one. At the start, the parts whose
grid lies above the price buy at once.

* The bounds are given in **percent from the price at the start** (-20 and 20 by default) or as **prices**. Percent places the
  grid by a rule that could have been followed when the test began. Prices read off the chart of the tested period are hindsight
  and make almost any grid look good.
* The levels are at **equal steps** or at **equal percentages** from each other.
* Below the lower bound everything is in the coin, and the bot just holds. Above the upper bound everything is in USDT.

A grid does not wait for the close of a candle. Its orders wait at the levels and are filled when a candle touches them: at the
level, or at the opening price of a candle that opens beyond it. A candle that touches both levels of a grid does not tell which
came first, so one change per grid and candle is counted. How far to trust the result:

* It depends on the candle size and is the more accurate the smaller the candles. With levels closer than the usual size of a
  candle the test misses round trips.
* Every touch of a level counts as a fill, which is kinder than the market.
* A grid earns in a market that moves sideways within its range, falls behind "Buy and hold" in a strong rise, and is left
  holding the coin in a fall below its range. The columns for rising, flat and falling months show that.

## Tuning and checking

The parameters can be changed until the result looks good. But the best of many tries looks good on the history it was picked on
even if none of them has any skill. So the period is split:

* **Check the last … %** sets the share of the period, at its end, that is set aside for checking (30 % by default; 0 does not
  split). The days before it are the tuning part.
* The columns **Tuning part** and **Check part** show the return and the Sharpe ratio of every bot for the two parts. The chart
  marks where the check part begins with a dashed line.
* Change the parameters by the tuning part only, by hand or with **Optimize** (see below), and look at the check part once, when
  you are done. A setting that is good in the tuning part and bad in the check part was fitted to the past.

The bots run through the whole period without interruption; only the figures are split.

## Optimizing the parameters

**Optimize**, next to **Run**, searches for the parameters of every bot in the list that give the highest return in the tuning
part, after fees. It never looks at the check part. While it runs, the button reads **Cancel**, the status line says how far the
search is, and the list of bots can't be changed. A cancelled search changes nothing and shows no result.

![What the search has found for five bots](../../Image/BAnalyzer_optimizer.png)

The result shows each bot as it is and, below it and marked with **→**, the bot with the parameters that were found:

* **Tuning part** is the return the search has maximized, **Check part** the return of the part it has not seen, and **Trades**
  the number of purchases and sales of the tuning part.
* The note of a found bot says how much the search knows. *All … sets of values tried* means that the result is the best there is
  for the tuning part. *No single step improves it* means a good result that is not provably the best: up to 4,000 sets of values are
  tried per bot, and most bots have more.
* **⚠** next to a check return: the found parameters do worse in the check part than those the bot has. The gain of the tuning
  part did not carry over.
* **(few)** next to a number of trades: fewer than 10 purchases and sales. A return made by so few of them says little, however
  large it is.
* A bot without a second line was not optimized ("Buy and hold" has nothing to search), or nothing better was found for it.

Nothing is changed until you take something over:

* **Apply** replaces the parameters of the bot, which keeps its place and its color.
* **Copy** adds the found bot below the present one, so that both are tested. It can't be done when the list is full.
* **Apply all** applies what was found for every bot except those with a **⚠**, after a question.
* When the result is closed after something was applied or added, the backtest of the new list starts at once.

What is searched: the numbers of a bot, which are its periods, widths and levels. What a bot is stays as it is: its kind, its
choices, its network and the number of its steps. A period is tried up to a fifth of the number of candles of the tuning part;
beyond that a bot makes a handful of trades. The parameters a bot has are one of the tries, so what is found is never worse in
the tuning part.

How to read it:

* **The tuning return of a found bot is not a forecast.** It is the best of thousands of tries, and the best of thousands of
  tries is good by luck to a large part. In the picture, every found bot gains in the tuning part, and only two of the five gain
  in the check part.
* **The check part is the fair figure**, and "Buy and hold" in the check part is what to compare it with.
* **The check part wears out.** If you optimize, look at the check part, change the period or the list and optimize again, the
  check part becomes a second tuning part. Look at it once.
* With **Check the last** at 0 nothing is set aside. The search is then fitted to the whole period and nothing shows what the
  result is worth; the program asks before it starts.

A search takes a second or two with daily candles and a few seconds with hourly candles over two years; it takes longer the
smaller the candles and the longer the period are.

## How it is calculated

* A bot decides after a candle has closed and trades at that closing price. What it bought then earns the return of the next
  candle, so a decision never uses a price that was not known when it was made. A bot on the price itself (a grid) trades at its
  levels instead, which were fixed before the candle began.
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
* **Trades** counts the purchases and sales of all the steps of a bot. **In the market** is the share of the time the money was
  in the coin; for a bot with several steps, the average share of the parts that were in the coin.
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
and candle size. They are read from `RnnPredictorData\Models` next to the program. The bot buys after a candle for which the
network gives the next one a probability of closing higher above **Buy above P(up)**, and sells when that probability is at or
below **Sell at or below P(up)**. With the same value in both, which is how a new bot comes, it simply holds the coin while the
probability is above that value. The name of the bot shows when its network was saved, as the entries of the list do, so two
networks can be told apart.

A network is tested only on candles it was not trained on. Each entry of the list shows the day from which that is the case, and the
button **Test from …** above the bots moves **From** there. If the period starts earlier, or the network belongs to another coin or
candle size, the other bots are still tested and the network is marked with ⚠.

Keep in mind:

* **Fees decide.** A network that changes its mind every few candles pays the fee every time. Look at **Trades**. With a higher
  **Buy above P(up)** the bot buys only when the network is more confident, and with a lower **Sell at or below P(up)** it keeps
  the coin until the network has clearly changed its mind. The default, 0.55 for both, is what RnnPredictor uses in its own
  backtest, so the two agree.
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
