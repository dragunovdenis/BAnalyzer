# RnnSearch

[← Back to the overview](../../README.md)

`RnnSearch.exe` does the same as the [Search tab of RnnPredictor](rnn-predictor.md#3-search) without a window: it looks for better settings of the
network. It is useful for long searches and for trying settings the app doesn't offer.

## Examples

Search with 1-hour candles of SOLUSDT, with BTCUSDT as additional input:

```powershell
.\RnnSearch.exe --symbol SOLUSDT --aux BTCUSDT --granularity 1h
```

Try 15-minute candles since 2023 with up to 96 candles of depth, and more candidates:

```powershell
.\RnnSearch.exe --symbol SOLUSDT --aux BTCUSDT --granularity 15m --from 2023-01-01 --depth 4-96 --candidates 72
```

Run the program without arguments to see all the options.

## The most useful options

| Option | Meaning | Default |
|---|---|---|
| `--symbol` | Coin to predict | required |
| `--aux` | Auxiliary coin | none |
| `--exchange` | `Binance` or `ByBit` | `Binance` |
| `--granularity` | Candle size, e.g. `15m`, `1h`, `4h` | `1h` |
| `--from` | Start of the history | listing of the coin |
| `--depth`, `--units`, `--rate`, `--l2` | Ranges to try, e.g. `--depth 4-48`; a single number fixes the value, `keep` keeps the current one | see the help |
| `--candidates` | Number of settings tried in the first round | 36 |
| `--threads` | Number of networks trained at the same time | half of the logical processors |
| `--data` | Data folder | `RnnPredictorData` next to the program |

Write decimals with a point: `0.05`.

## Stop and continue

Press **Ctrl+C** to stop. The program prints the command that continues the search:

```powershell
.\RnnSearch.exe --resume "<search file>" --data "<data folder>"
```

## Results

At the end you get a ranking of the candidates and a verdict: is the winner really better than the current settings on candles the search has not
seen? The search and the network of the winner are stored in the data folder. If it is the one next to `RnnPredictor.exe`, you find them on its
**Search** and **Models** tabs.

How the search works and what it has found so far: [design and results](../rnn-hyperparameter-search-design.md).
