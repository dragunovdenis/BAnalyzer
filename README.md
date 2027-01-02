# BAnalyzer

[![Build and Test](https://github.com/dragunovdenis/BAnalyzer/actions/workflows/build-and-test.yml/badge.svg)](https://github.com/dragunovdenis/BAnalyzer/actions/workflows/build-and-test.yml)

Windows tools for watching and analyzing the crypto market: live charts, a portfolio view, an AI assistant that looks up
market data by itself, trading bots you can test on the past and run with pretend money, a trading simulator, and a neural network
that predicts the next candle and is tested honestly.

Prices come from the public data of **Binance** and **Bybit**. You need no exchange account and no API key, and nothing here can
place a real order.

![Four synchronized live charts](Image/BAnalyzer_charts.png)

## What is inside

| Tool | What it is for | Where to find it |
|---|---|---|
| [Live charts](#live-charts) | Watch four coins side by side, with order books and indicators | `BAnalyzer.exe`, main window |
| [Asset analysis](#asset-analysis) | See the value and profit of your holdings, now and over time | **Tools → Asset analysis** |
| [AI Helper](#ai-helper) | Ask questions about the market in plain language, by text or voice | **Tools → AI Helper** |
| [Backtester](#backtester) | Test trading bots and your trained network on the past | **Tools → Backtester** |
| [Trade Simulator](#trade-simulator) | Trade at live prices with pretend money, yourself or with bots | **Tools → Trade Simulator** |
| [Cache Manager](#cache-manager) | Download price history and keep it on disk | **Tools → Cache Manager** |
| [RnnPredictor](#rnnpredictor) | Train a neural network to predict the direction of the next candle | `RnnPredictor.exe` |
| [RnnSearch](#rnnsearch) | Search for better network settings from the command line | `RnnSearch.exe` |

New here? Go to [Getting started](#getting-started).

## Live charts

The main window shows four charts, each with its own exchange, coin and candle size (from one minute to one month). Prices are
refreshed every second.

* Drag a chart to go back in time; hover over a candle to see its prices and volume.
* Turn on **Edit → Synchronize intervals** to move all the charts together and see the same moment on each of them.
* Highlight spikes or sudden changes in price and volume.
* Open the **Orders** tab to see the current order book.
* Switch between dark and light mode in the **View** menu.

| Indicators | Order book |
|---|---|
| ![Chart with highlighted spikes](Image/BAnalyzer_indicators.png) | ![Order book](Image/BAnalyzer_orders.png) |

[More about the charts](docs/guide/charts.md)

## Asset analysis

Enter the coins you hold and what you paid for them. The window shows the value and profit of each coin, and a candlestick chart
of the total value or profit of the coins you tick. The entries stay on your computer.

![Value of a sample portfolio](Image/BAnalyzer_asset_analysis.png)

[More about asset analysis](docs/guide/asset-analysis.md)

## AI Helper

Ask, for example, *"Give me a technical analysis on BTC"*. The assistant fetches the candles, order books and 24-hour statistics it
needs from Binance, has technical indicators calculated from them, and explains its answer. The language model runs on your own
[Ollama](https://ollama.com) server, on this computer or another one.

* Choose the model and how much it should think before answering.
* Read its reasoning and see which market data it used.
* Ask for an outlook and get a verdict you can compare: a direction, a confidence and the time it is for, checked for
  contradictions.
* See what the outlooks were worth: each one is recorded, scored against the price when its time has passed, and counted in a
  track record for each model, next to what saying "up" every time would have scored.
* Mark the outlooks on the price charts, coloured by how they turned out.
* Have several models asked for the same outlooks, on demand or once a day, so that their track records can be compared.
* Let a model trade pretend money in a simulated account of its own, with your confirmation or by itself, and see whether following
  it would have paid.
* Ask by voice if you have a speech model.
* Copy an answer or save it as text.

![Answer of the AI Helper](Image/AI_helper_response.png)

[How to set up and use the AI Helper](docs/guide/ai-helper.md)

## Backtester

Would a trading rule have made money? The Backtester replays the price history of a coin through **trading bots** and shows what
each of them would have made after fees, next to simply buying and holding the coin.

| Bot | What it does |
|---|---|
| **SMA**, **SMA crossover**, **MACD** | Follow the trend: hold the coin while the price is rising by their measure |
| **Bollinger**, **RSI** | Bet on the price coming back: buy after a deep fall, sell after a rise |
| **Grid** | Buys a part of the money at each of several price levels and sells it one level higher |
| **RNN** | Follows a network you have trained with [RnnPredictor](#rnnpredictor) |
| **Custom** | You choose the indicator, the direction and the levels |

* Change the parameters of a bot, or add a copy to compare two settings. A **?** next to every parameter explains it.
* See the return, the Sharpe ratio and the number of trades, and how each bot did in rising, flat and falling months.
* Keep the last part of the period aside to check your choice: a setting that was only lucky on the past often fails there.
* Let **Optimize** search for the parameters of your bots on the first part of the period, and see on the part it has not seen
  what they are worth.
* A network is tested only on candles it was not trained on.

![Six bots over two years of Bitcoin prices](Image/BAnalyzer_backtester.png)

[More about the Backtester](docs/guide/backtester.md)

## Trade Simulator

Trade at live prices with pretend money.

**Yourself:** deposit any amount of USDT and buy and sell coins with a realistic fee. The window shows your return and Sharpe ratio
next to what simply holding the same coins would have made.

**With bots:** start a bot here or straight from the Backtester, and see how it does from now on. Every bot has an account of its own
and trades by itself while BAnalyzer is running, up to 10 at a time. Its journal tells you what it did and why. You can pause and
resume it, or stop it for good.

**With the AI Helper:** each of its models can have an account here too, and trades in it when you ask it to.

Everything is saved. While BAnalyzer is closed the bots stand still, and they go on when you start it again.

![A bot in the Trade Simulator with its journal and its account](Image/BAnalyzer_trade_simulator.png)

[More about the Trade Simulator](docs/guide/trade-simulator.md)

## Cache Manager

Download the complete price history of the coins you choose, see what you have, and save it to a folder.

![Cache Manager](Image/BAnalyzer_cache_manager.png)

[More about the Cache Manager](docs/guide/cache-manager.md)

## RnnPredictor

A separate application that trains a recurrent neural network (RNN) to answer one question: **will the current candle close higher or
lower than the previous one?** It takes you from the data to live predictions, one tab after the other:

| Tab | What you do there |
|---|---|
| **Data** | Download the history of a coin |
| **Training** | Train a network and watch it learn |
| **Search** | Let the program look for better settings |
| **Validation** | See whether the network is really better than simple guessing |
| **Live** | Predict the current candle and keep score |
| **Models** | Save networks and load them again |

You don't have to be an expert: the round **?** buttons explain every setting and every number.

![Validation of a network](Image/RnnPredictor_validation.png)

| Search for better settings | Live predictions |
|---|---|
| ![Search tab](Image/RnnPredictor_search.png) | ![Live tab](Image/RnnPredictor_live.png) |

> [!NOTE]
> The direction of the next candle is close to a coin flip. A network that is right 51–53 % of the time is typical, and often it is
> no better than guessing. The program tells you so instead of hiding it.

[Step-by-step guide to RnnPredictor](docs/guide/rnn-predictor.md)

## RnnSearch

The search of RnnPredictor as a command-line program, for long runs. It can be stopped with Ctrl+C and continued later, and
RnnPredictor shows its results.

```powershell
.\RnnSearch.exe --symbol SOLUSDT --aux BTCUSDT --granularity 1h
```

[Options and examples](docs/guide/rnn-search.md)

## Getting started

There is no installer; build the programs from the source code.

**You need**

* 64-bit Windows 10 (version 2004) or later, and a processor with AVX2 (most of those made since 2013)
* Visual Studio 2026 with the workloads **.NET desktop development** (with .NET 10) and **Desktop development with C++**
* an internet connection for the market data

**Steps**

1. Clone the repository and open `BAnalyzer.sln` in Visual Studio.
2. Select the configuration **Release** and the platform **x64**, then build the solution. The packages are downloaded automatically.
3. Start `BAnalyzer.exe` or `RnnPredictor.exe` from the folder `x64\Release`.

[Building from the command line, tests and project structure](docs/guide/building.md)

## Documentation

**User guide:** [Charts](docs/guide/charts.md) · [Asset analysis](docs/guide/asset-analysis.md) ·
[AI Helper](docs/guide/ai-helper.md) · [Backtester](docs/guide/backtester.md) ·
[Trade Simulator](docs/guide/trade-simulator.md) · [Cache Manager](docs/guide/cache-manager.md) ·
[RnnPredictor](docs/guide/rnn-predictor.md) · [RnnSearch](docs/guide/rnn-search.md)

**For developers:** [Building and project structure](docs/guide/building.md) ·
[Design of RnnPredictor](docs/rnn-predictor-design.md) ·
[Design and results of the hyper-parameter search](docs/rnn-hyperparameter-search-design.md)

## Disclaimer

These tools are for analysis and learning, not investment advice. The answers of the AI Helper and the predictions of RnnPredictor
are based on statistics and may be wrong, and what a bot made on the past or with pretend money says little about the future. You
trade at your own risk.

## License

[MIT](LICENSE)
