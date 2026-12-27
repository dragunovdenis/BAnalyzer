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

The account is saved after every change to `trade-sim.xml` next to the program, so you can continue where you left off.
