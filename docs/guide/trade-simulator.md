# Trade Simulator

[← Back to the overview](../../README.md)

**Tools → Trade Simulator** lets you practise spot trading of USDT coins at live Binance or Bybit prices. No real money is involved.

![Trade Simulator](../../Image/BAnalyzer_trade_simulator.png)

## Make a trade

1. Enter an amount of USDT in the **Account** section and press **Deposit**.
2. Select the exchange and the coin at the top. The price is refreshed every second.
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

## Saving

The account is saved after every change to `trade-sim.xml` next to the program, so you can continue where you left off. A file
written by this version cannot be read by an older one, which sets it aside and starts a new simulation. The file of the older
version is kept as `trade-sim.v1.xml`.
