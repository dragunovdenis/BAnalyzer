# RnnPredictor

[← Back to the overview](../../README.md)

`RnnPredictor.exe` trains a recurrent neural network to predict whether the next candle of a coin will go up or down, measures how good the
predictions are, and applies the network to the live market.

> [!NOTE]
> Don't expect too much: the direction of the next candle is close to a coin flip. 51–53 % correct predictions are typical, and often a
> network is no better than guessing.

**On this page:** [Quick start](#quick-start) · [Data](#1-data) · [Training](#2-training) · [Search](#3-search) ·
[Validation](#4-validation) · [Live](#5-live) · [Models](#6-models) · [Files](#files)

## Quick start

1. At the top, select the exchange, the coin (it must be traded in USDT) and the candle size.
2. **Training** tab: press **Train**, then **Save model**. The price history is downloaded first.
3. **Validation** tab: read whether the network beats the simple baselines.
4. **Live** tab: press **Predict now** or **Start live**.

The **auxiliary coin** at the top is optional. Its prices and volumes are given to the network as additional input, e.g. BTCUSDT when you predict
a smaller coin.

**Help is built in:** the round **?** buttons explain what a setting or a number means and how to choose or read it.

![Example of a help window](../../Image/RnnPredictor_help.png)

## 1. Data

![Data tab](../../Image/RnnPredictor_data.png)

Choose how much history to use: the last candles or everything since a date. The tab shows how many training samples you get. Only missing candles
are downloaded, and they are kept for the next time.

You don't have to press **Download / Update**: a training and a new search first download whatever is missing. If the exchange
does not answer, the stored candles are used, and a warning says so.

## 2. Training

![Training tab](../../Image/RnnPredictor_training.png)

The defaults are a good start. The most important settings are the **depth** (how many past candles the network sees) and the **hidden layers**
(its size). As **optional features**, the network can also get the share of active buyers (Binance only) and the time of day and day of the week.

The history is split by time into three periods:

| Period | Used for |
|---|---|
| Training | Learning |
| Validation | Deciding when to stop and which version of the network is the best |
| Test | The final exam; the network never learns from it |

The curves are updated after every epoch (one pass through the training data). Training ends when the validation result stops improving. **Stop**
ends it earlier and keeps the best network so far.

## 3. Search

![Search tab](../../Image/RnnPredictor_search.png)

Instead of trying settings by hand, let the program do it:

1. Enter the ranges to try. A single number fixes a setting.
2. Select the thoroughness and press **Start**. It can take from minutes to hours. You can press **Stop** and **Continue** later.
3. Read the verdict. The best candidate and your current settings are compared on the newest part of the history, which the search has not seen.
4. Press **Copy to Training tab** to use the selected settings. The network of the winner is saved on the **Models** tab.

*No reliable difference* is a normal verdict: it means that your current settings are just as good.

For long searches there is also a command-line program, [RnnSearch](rnn-search.md).

## 4. Validation

![Validation tab](../../Image/RnnPredictor_validation.png)

The line at the top says in words whether the network beats the best simple baseline: always saying the more frequent direction, or repeating the
direction of the last candle. Below it you find:

* **Metrics** for the three periods. Look at **Test** first.
* **Test, corrected**: the same with corrected confidence (see [Live](#5-live)).
* **Confidence buckets**: is the network right more often when it is more certain?
* **Charts**: the predictions on the price chart (blue = correct, orange = wrong), a simple backtest with fees, the calibration and the ROC curve.

## 5. Live

![Live tab](../../Image/RnnPredictor_live.png)

* **Predict now** predicts the current candle once. **Start live** predicts every new candle while the program is running.
* **P(up)** is the probability that the candle closes higher than the previous one. 50 % means "don't know".
* **Corrected P(up)** takes into account how reliable the confidence of the network has recently been. It never changes the direction. It needs at least
  2,000 predicted candles in the last year, so it is not available for candles longer than 4 hours.
* The **typical move** shows how much the price moved on average in similar cases of the test period.
* Every prediction is scored when its candle has closed, and is kept in the journal. A warning appears if the live results become clearly worse than
  the test results.

If an exchange was not available when the program started, press **Retry** to connect again.

## 6. Models

![Models tab](../../Image/RnnPredictor_models.png)

All the saved networks with their test results. **Load** (or a double click) makes one active and selects its exchange, coin and candle size.
The active network is marked with ●.

## Files

Everything is stored in the folder `RnnPredictorData` next to the program (**Tools → Open data folder**):

| Folder | Content |
|---|---|
| `Cache` | Price history |
| `Models` | Saved networks |
| `Searches` | Finished and interrupted searches |
| `Journals` | Live predictions |

## More details

[Design of RnnPredictor](../rnn-predictor-design.md) · [Design and results of the search](../rnn-hyperparameter-search-design.md)

> RnnPredictor is a statistical experiment, not investment advice.
