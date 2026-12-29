# BAnalyzer

[![Build and Test](https://github.com/dragunovdenis/BAnalyzer/actions/workflows/build-and-test.yml/badge.svg)](https://github.com/dragunovdenis/BAnalyzer/actions/workflows/build-and-test.yml)

Windows tools for watching and analyzing the crypto market: live charts, a portfolio view, an AI assistant that looks up
market data by itself, a trading simulator, and a neural network that predicts the next candle and is tested honestly.

Prices come from the public data of **Binance** and **Bybit**. You need no exchange account and no API key, and nothing here can
place a real order.

![Four synchronized live charts](Image/BAnalyzer_charts.png)

## What is inside

| Tool | What it is for | Where to find it |
|---|---|---|
| [Live charts](#live-charts) | Watch four coins side by side, with order books and indicators | `BAnalyzer.exe`, main window |
| [Asset analysis](#asset-analysis) | See the value and profit of your holdings, now and over time | **Tools → Asset analysis** |
| [AI Helper](#ai-helper) | Ask questions about the market in plain language, by text or voice | **Tools → AI helper** |
| [Trade Simulator](#trade-simulator) | Practise buying and selling at live prices without real money | **Tools → Trade Simulator** |
| [Backtester](#backtester) | Replay history through trading bots you configure and your trained network | **Tools → Backtester** |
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
needs from Binance, has technical indicators calculated from them, and explains its answer. The language model runs on your own [Ollama](https://ollama.com) server, on this
computer or another one.

* Choose the model and how much it should think before answering.
* Read its reasoning and see which market data it used.
* Ask by voice if you have a speech model.
* Copy an answer or save it as text.

![Answer of the AI Helper](Image/AI_helper_response.png)

[How to set up and use the AI Helper](docs/guide/ai-helper.md)

## Trade Simulator

Practise spot trading with pretend money at live prices. Deposit any amount of USDT, buy and sell coins with a realistic fee, and
follow your balance and trade history. The window shows your return and Sharpe ratio next to what simply holding the same coins
would have made. Everything is saved, so you can continue later.

Or let bots trade: start a rule you have tried in the Backtester, such as a moving average, a grid or your own network, with pretend
money in an account of its own, and see how it does from now on.

![Trade Simulator](Image/BAnalyzer_trade_simulator.png)

[More about the Trade Simulator](docs/guide/trade-simulator.md)

## Backtester

Replay the history of a coin through trading bots: buy-and-hold, moving averages, MACD, Bollinger Bands, RSI, grid trading, a
network trained with RnnPredictor, and a general bot you set up yourself. Add, copy and remove bots and change their parameters to
see what each of them does. For each bot you get the return
and the Sharpe ratio after fees, separately for rising, flat and falling months and for a tuning and a check part of the period, and
a chart of the return over time. A network is tested only on candles it was not trained on.

[More about the Backtester](docs/guide/backtester.md)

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
[AI Helper](docs/guide/ai-helper.md) · [Trade Simulator](docs/guide/trade-simulator.md) ·
[Backtester](docs/guide/backtester.md) · [Cache Manager](docs/guide/cache-manager.md) · [RnnPredictor](docs/guide/rnn-predictor.md) · [RnnSearch](docs/guide/rnn-search.md)

**For developers:** [Building and project structure](docs/guide/building.md) ·
[Design of RnnPredictor](docs/rnn-predictor-design.md) ·
[Design and results of the hyper-parameter search](docs/rnn-hyperparameter-search-design.md)

## Disclaimer

These tools are for analysis and learning, not investment advice. The answers of the AI Helper and the predictions of RnnPredictor
are based on statistics and may be wrong. You trade at your own risk.

## License

[MIT](LICENSE)
