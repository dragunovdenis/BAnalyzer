# Live charts

[← Back to the overview](../../README.md)

The main window of `BAnalyzer.exe` shows four independent charts. Their settings are saved when you close the program.

![Four synchronized live charts](../../Image/BAnalyzer_charts.png)

## Choose what to show

At the top of each chart, select the **exchange** (Binance or Bybit), the **coin** (type to search) and the **candle size**, from one
minute to one month. The current price next to them is refreshed every second. The bars below the candles show the traded volume in USDT.

## Move around

* **Drag** the chart to the left or right to change the period.
* **Hover** over a candle to see its time, open, close, low and high price, and volume.
* Turn on **Edit → Synchronize intervals** to link the charts: they then share the period, the exchange, the candle size and the settings
  below, and the vertical line marks the same moment on all of them. Only the coin stays different.

## Settings and indicators

The round **+** button at the right of a chart opens its settings:

![Chart settings with highlighted spikes](../../Image/BAnalyzer_indicators.png)

| Setting | Meaning |
|---|---|
| **Sticks range** | Number of candles in the visible period (10 to 200) |
| **Indicator** | *Spike* highlights unusually high or low values, *Change* highlights moments when the behaviour of the price or volume changes; both use statistical tests |
| **Window size** | Number of candles the indicator looks at (1 to 100) |
| **Show focus** | Shows the vertical line at the position of the mouse |

## Order book

The **Orders** tab lists the current buy orders (*bid*, green) and sell orders (*ask*, red) with their total volume.

![Order book](../../Image/BAnalyzer_orders.png)

## Good to know

* **View → Dark mode** switches between the dark and the light mode of all the windows.
* If one of the exchanges can't be reached, the program works with the other one.
* If the chosen exchange does not have the coin, the chart and the orders are empty and the price is "N/A".
