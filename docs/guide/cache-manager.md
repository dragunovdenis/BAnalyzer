# Cache Manager

[← Back to the overview](../../README.md)

**Tools → Cache Manager** downloads the complete price history of coins, with all candle sizes, and keeps it in a folder of your choice.

![Cache Manager](../../Image/BAnalyzer_cache_manager.png)

## Download the history of a coin

1. Select the exchange and the coin, and press **Add to Pending List**. Repeat this for each coin you want.
2. Press **Download**. The line at the bottom shows the progress. This takes a while, because it includes the one-minute candles.
3. Press **Save Cache** and select a folder.

If something can't be downloaded, the coin stays in the pending list. Press **Download** again to continue; what has been downloaded is
used again.

## Update a saved history

Press **Load Cache** and select the folder. Then add the coins to the pending list and press **Download**: only the missing candles are
downloaded. Save the cache again afterwards.

## Good to know

* Each exchange has its own cache, so save them to different folders. A folder with data of another exchange is refused.
* **Save Cache** leaves everything else in the folder alone, including coins and candles that are not in the cache.
* The list on the right shows the period and the size of the data for each candle size.
* [RnnPredictor](rnn-predictor.md) stores its history in the same format, in `RnnPredictorData\Cache`. You can open its folder of an exchange,
  e.g. `RnnPredictorData\Cache\Binance`, here.
