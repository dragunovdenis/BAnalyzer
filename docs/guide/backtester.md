# Backtester

[← Back to the overview](../../README.md)

**Tools → Backtester** replays the price history of a coin through a few simple trading strategies and, if you have one, a network
trained with [RnnPredictor](rnn-predictor.md). It shows what each of them would have made. No real money is involved, and nothing is
traded.

## Run a backtest

1. Select the exchange, the coin and the candle size. Every strategy decides once per candle.
2. Enter the first day of the period under **From**, as year-month-day. Leave **To** empty to test up to now.
3. Enter the **Fee** that is charged on every purchase and sale.
4. Press **Run**. The first run for a coin downloads its history, which takes a moment; later runs only fetch what is new.

The **?** buttons next to the inputs and above the results explain what each of them means.

## The strategies

Every strategy holds either the coin or USDT, with everything it has.

| Strategy | Holds the coin |
|---|---|
| Buy and hold | Always. It is the yardstick for the others. |
| SMA(20) | While the price is above its average of the last 20 candles. |
| SMA(20/50) crossover | While the average of the last 20 candles is above the average of the last 50. |
| MACD(12,26,9) | While the MACD line is above its signal line. |
| Bollinger(20,2) | From a close below the lower Bollinger band until a close above the upper one. |
| RNN | After each candle for which the network gives the next one a probability of closing higher above **P(up) >**. |

Hover over the name of a strategy to see its rule.

## How it is calculated

* A strategy decides after a candle has closed and trades at that closing price. The position then earns the return of the next
  candle, so a decision never uses a price that was not known when it was made.
* The fee is taken from what is received, as in the [Trade Simulator](trade-simulator.md). What is held at the end is valued at the
  last price without a fee.
* Nothing is traded at a candle without trading (a gap in the history).
* **Return**, **Sharpe ratio** and the full days are calculated as in the Trade Simulator: from the value of the account at the end
  of each UTC day.
* **Trades** counts purchases and sales. **In the market** is the share of the candles the coin was held during.
* The chart shows the return of each strategy over time.

## Rising, flat and falling months

A strategy that keeps up with a rising market may do nothing for a falling one. So the calendar months of the period are sorted by
what the price did in them: a month is **rising** if the price gained 10 % or more in it, **falling** if it lost 10 % or more, and
**flat** otherwise. The three columns show the return and the Sharpe ratio of each strategy over the months of each kind, and the
headers show how many such months there were.

A month at the beginning or at the end of the period counts with the days that belong to the period only: nine days that lost 20 %
make a falling month.

## Testing a network

The **Network** list offers the networks that RnnPredictor has trained for the selected exchange, coin and candle size. They are read
from `RnnPredictorData\Models` next to the program.

A network is tested only on candles it was not trained on. Each entry of the list shows the day from which that is the case, and the
button next to the list moves **From** there. If the period starts earlier, the other strategies are still tested and the network is
marked with ⚠.

Keep in mind:

* **Fees decide.** A network that changes its mind every few candles pays the fee every time. Look at **Trades**. With a higher
  **P(up) >** the network holds the coin only when it is more confident. The default, 0.55, is the one RnnPredictor uses in its own
  backtest, so the two agree.
* **Do not tune on the test.** A **P(up) >** that was picked because it gives the best result for the tested period makes that
  result too good. Pick it beforehand, or on another period.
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
