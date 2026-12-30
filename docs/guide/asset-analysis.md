# Asset analysis

[← Back to the overview](../../README.md)

**Tools → Asset analysis** shows what your coins are worth and how much you have gained or lost.

![Value of a sample portfolio](../../Image/BAnalyzer_asset_analysis.png)

*(The holdings in the picture are made up.)*

## Enter your coins

1. Select a coin under **Symbol**.
2. Under **Amount**, enter *how many coins* you have, e.g. `0.1` for 0.1 BTC.
3. Under **Investment**, enter how much you paid for them in USDT.
4. Press **OK** or Enter.

To change a coin, select it in the table, edit the numbers and press **OK**. To remove it, set its amount to `0`.

## Read the result

* The table shows the current value and profit of each coin. The profit is the current value minus the investment.
* The totals at the top and the chart include only the coins with a **tick**.
* **N/A** means that there is no price at the moment, for example because the chosen exchange does not trade the coin.
* **Value** and **Profit** above the chart select what the chart shows. It answers the question: what would *today's* holdings have been
  worth at that time? Earlier purchases and sales are not taken into account.
* The chart works like the [charts of the main window](charts.md), and follows them if **Edit → Synchronize intervals** is on.
* With 3-day candles, the chart is available only for a single coin.

Your entries are stored in `settings.xml` next to the program. They are not sent anywhere.
