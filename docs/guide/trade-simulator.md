# Trade Simulator

[← Back to the overview](../../README.md)

**Tools → Trade Simulator** lets you practise spot trading of USDT coins at live Binance or Bybit prices, and lets
[bots](#bots) trade by a rule of your choice. The [models of the AI Helper](#accounts-of-the-ai-helper) can trade here as well. No real
money is involved.

## Make a trade

1. Enter an amount of USDT in the **Account** section and press **Deposit**.
2. Select the exchange and the coin at the top. The price is refreshed every second. If a typed name is not in the list, nothing can be
   traded until it is corrected.
3. Enter the amount either in coins or in USDT. The field you typed in (with the thicker border) stays as it is, and the other one follows
   the price. Click an **Available** link to use your whole balance.
4. Press **Buy** or **Sell**.

## How trades work

* Trades are market orders at the latest price, which is fetched again when you click.
* A trade is rejected if the price has moved by more than 0.5 % since the price you saw, or if you don't have enough USDT or coins.
* The buttons are disabled while the shown price is more than 5 seconds old.
* The fee is taken from what you receive. It is 0.1 % by default; you can set it to anything from 0 to 10 % (press Enter to apply it).

## Your account

* The account shows all your coins and their total value in USDT. Click a coin to trade it.
* The history lists the trades of the selected coin.
* **Deposit** and **Withdraw** change your USDT balance.
* **Reset…** deletes all balances and trades, after a confirmation.

## Performance

The **Performance** section tells whether your trading beats simply holding the coins.

* **Your trading** is the account as you traded it. **Holding …** is the same money put into the coins you bought, at the start and
  in proportion to the USDT you spent on each of them, and never sold. The fee of your first purchase of each coin is charged once.
  If you trade one coin, this is plain "buy and hold". Hover over the row to see the share of each coin.
* **Return** is the return since the start. Deposits and withdrawals are neither gains nor losses: the account is valued at the
  moment of each of them, and only what happens in between counts.
* **Daily mean** and **Daily deviation** are the mean and the standard deviation of the returns of the full days. A day is a day of
  the UTC calendar, like a daily candle. It is full if it is over and the account had something in it from the beginning to the
  end, so the current day and the day of your first deposit are not counted.
* **Sharpe ratio** is the daily mean divided by the daily deviation and multiplied by √365. It needs at least two full days, and
  says little before there are a few weeks of them.
* **Profit** is the current value of the account minus what you paid in (deposits less withdrawals).

Good to know:

* The prices come from the selected exchange, or from another one if it does not have the coin for the whole time.
* While the account holds less than 1 USDT, nothing is measured.
* A coin that no exchange has prices for is valued at the price of its last trade, and a warning says so.
* The figures appear after your first deposit. **Reset…** starts the measurement anew.

A simulation that was started with an earlier version of BAnalyzer has no record of when the money was deposited. Its measurement
starts when this version opens it for the first time, with the balances it has at that moment. Earlier trades stay in the history.

## Bots

A bot trades by a rule, on its own and with pretend money, while BAnalyzer is running. It is the same kind of bot as in the
[Backtester](backtester.md), so you can tune a rule on the past there and see here how it does from now on. Every bot has an account
of its own, apart from yours and from those of the other bots.

### Start a bot

Press **Start a bot…** in the Trade Simulator, or **▶** next to a bot in the Backtester. Choose the exchange, the coin, the candle
size, the kind of bot and its **Parameters…**, the capital and the fee. The **?** buttons explain each of them.

* A bot that decides on candles (SMA, MACD, RSI, a network, …) makes its first decision when the current candle closes, and then one
  decision per candle, a few seconds after it has closed.
* A bot on the price itself (Grid, Buy and hold, Custom on the price) looks at the price every few seconds and trades when the
  price reaches one of its levels. Levels in percent refer to the price of its first look.

Up to 10 bots can run at the same time.

### Follow it

The list shows the state of every bot, the value of its account, its **Return**, what **Holding** the coin since the start would have
made, and its last action. ⚠ means that something keeps the bot from deciding at the moment, for example an exchange that does not
answer; hover over it to see what. The bot goes on by itself when that is over.

![A bot with its journal and its account](../../Image/BAnalyzer_trade_simulator.png)

Select a bot in the list, or under **Show**, to see its account below: the coins, the performance and the trades, as for your own
account, but without the buttons to trade, since only the bot trades there. The holding figure in the performance section can differ a
little from the one in the list: it is calculated from the price history by the minute.

The **Journal** says what the bot has done and why: every trade with the value that caused it, the pauses, the orders its account
has refused, and the stretches of time it was not following the market.

* **Pause** and **Resume** interrupt a bot. What it holds stays as it is.
* **Stop…** ends a bot for good. You can let it sell what it holds, so that its result is final, or keep the coins.
* **Delete…** removes a bot with its account and its journal.

The parameters of a bot do not change while it exists. To change one, stop the bot and start another.

### When BAnalyzer is closed

The bots stand still. When BAnalyzer runs again, each bot looks at the market as it is then and brings its steps to what its rule
asks for at that moment, at the price of that moment. The trades it would have made in between are not made up afterwards, because
nobody could trade at those prices any more. The journal records how long the bot was not following the market. The same happens
after a pause, a sleep of the computer or a lost connection.

### Why it is not the backtest

The rule is the same, the surroundings are not:

| | Backtest | Trade Simulator |
|---|---|---|
| A bot on candles trades at | the closing price | the price a few seconds after the close |
| A grid trades at | its level | the price at the moment the level was seen to be reached |
| Changes of a grid within a candle | one per step | as many as the price makes |
| Interruptions | none | whenever BAnalyzer is not running |
| A coin with too few candles for the bot | decides with what there is and says so | waits until there are enough |
| A bot started soon after a break in trading of days | uses the price before the break | waits until there are enough candles |
| A network whose second coin is not traded any more | holds USDT | waits, keeping what it holds, and says so |

## Accounts of the AI Helper

If you let a model of the AI Helper [trade pretend money](ai-helper.md#let-it-trade-pretend-money), it gets an account of its own with its
first order. Choose *AI: …* under **Show** to see it: the coins, the performance and all its trades, without the buttons to trade.

The **Journal** says what has become of every order: what was traded, whether you have confirmed it, why an order was not executed, the
reason the model gave, and the question it was answering.

**Start over…** gives the model a new account with the capital that is chosen under **Limits…** in the AI Helper. The old account is kept in
the folder `ai-accounts\old`, and the new one says how often the model was started over, so that a bad result does not disappear
unnoticed.

## Saving

Your account is saved after every change to `trade-sim.xml` next to the program, so you can continue where you left off. A file
written by this version cannot be read by an older one, which sets it aside and starts a new simulation. The file of the older
version is kept as `trade-sim.v1.xml`.

Each bot is saved whenever it has decided on a candle or traded, and otherwise every few minutes, to a file of its own in the `bots`
folder next to the program. A file that cannot be read is reported in the Trade Simulator and left alone. If BAnalyzer is started
twice from the same folder, only the first one runs the bots.

The account of each model of the AI Helper is saved after every order, to a file of its own in the folder `ai-accounts`. There, too, only one
BAnalyzer at a time can trade; another one started from the same folder shows the accounts and says so.
