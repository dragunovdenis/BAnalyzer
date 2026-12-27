# RnnPredictor: hyper-parameter search — Design

Status: implemented: the engine (`BAnalyzerCore/Prediction/Search`), the Search tab (§7) and a command-line tool (§7.1).
Extends [rnn-predictor-design.md](rnn-predictor-design.md),
where hyper-parameter search is a non-goal of v1 (§1.2) and walk-forward validation is future work (§11.6).

## 1. Goal

Let the app find hyper-parameters that make the net predict **new** candles better, and say honestly
whether the ones it found are really better than the current ones.

The second half is the hard part. The signal is tiny, so the best of many tries is partly the luckiest
of many tries. The design therefore spends its effort on scoring, not on a clever search algorithm.

## 2. Is it feasible?

**Technically: yes, easily.** **As a way to better predictions: sometimes**, and the app must be able to tell when.

Measured on 2026-12-26 with the existing trainer on the cached 1-hour Binance history (BTCUSDT 82 000 candles,
SOLUSDT 56 000), i7-10750H (6 cores, 12 threads), Release build. Random candidates had a depth of 6 – 48, one hidden
layer of 4 – 32, and varied learning rate, batch size, L2 and optional features.

### 2.1 Speed

* Parallel trainings scale well: 1 → 13 000 samples/s, 6 → 51 000, 12 → 79 000 (depth 48, 32 neurons).
* With 10 threads, 128 trainings took 5.6 minutes on SOL; 100 trainings took 6 minutes on BTC.
* A search is therefore a matter of minutes for 1-hour candles, and of hours for several hundred thousand candles.

### 2.2 Quality

Log-loss skill in thousandths (0 = as good as always predicting the average, higher is better), 10 seeds each,
mean ± standard deviation between seeds:

| Coin | Net | Validation | Test | Test accuracy |
|---|---|---|---|---|
| BTC | current default (depth 48, 32 neurons) | 2.4 ± 0.7 | -1.0 ± 0.5 | 50.9 % |
| BTC | small (depth 24, 8 neurons) | 4.3 ± 0.6 | **+0.4 ± 0.8** | **52.4 %** |
| SOL | current default | 0.9 ± 0.3 | -0.4 ± 0.5 | 50.5 % |
| SOL | small | 1.3 ± 1.0 | -0.3 ± 0.6 | 50.6 % |

The ± covers only the luck of the seed, not that of the test period (about ±0.5 points of accuracy for one net on BTC).

Does a good validation score predict a good test score? Rank correlation over random candidates
(1 = perfectly, 0 = not at all; uncertainty about ±0.2):

| Coin | Candidates | One validation period | Average of three walk-forward periods |
|---|---|---|---|
| BTC | 25 | 0.30 | 0.16 |
| SOL | 36 | 0.03 | 0.00 |

### 2.3 What follows

1. **There is something to gain on BTC.** Smaller nets than the default do better there.
2. **On SOL the search found nothing.** The winner on validation (skill 1.9) had -0.5 on test. An app that simply
   shows the best validation score would have presented it as a success.
3. **Validation scores are always too rosy** after a search: the BTC winner went from 4.7 to 1.4 on test.
4. **The seed alone moves the score about as much as the hyper-parameters do**, so one training per candidate is
   not enough to choose between the leaders.
5. **Walk-forward scoring is not proven to help.** In this experiment it was no better than one validation period.
   It is still proposed, because it tests several market periods, but step 2 of the plan has to confirm it.

Limits of this first experiment: two coins, one granularity, one seed per random candidate, and early stopping used the same
period as the score, which §3.2 avoids. The test periods of these two histories have now been looked at,
so the first clean verdict on them needs newer candles, or another coin.

### 2.4 Checkpoint: the finished engine on six other coins

Run on 2026-12-26 with the default options of the engine, 1-hour Binance candles since listing, none of these coins looked at
before. "Default" is the default of the app (depth 48, 32 neurons), "small" is depth 24 with 8 neurons, "one period" is the leader
of the first round alone. The numbers are averages of five seeds on the holdout (the last 13 – 16 months):
log-loss skill in thousandths, and accuracy.

| Coin | Default | Search winner | Difference (95 % interval) | Verdict | One period | Small |
|---|---|---|---|---|---|---|
| ETH | -1.05, 50.7 % | 0.33, 52.3 % | +1.37 (-0.97 … 3.72) | not reliable | -0.48 | -0.44, 51.9 % |
| XRP | -2.05, 50.6 % | -2.35, 51.2 % | -0.30 (-1.78 … 1.19) | not reliable | same as winner | -3.55, 51.2 % |
| LTC | 1.00, 51.9 % | 1.07, 52.4 % | +0.07 (-1.90 … 2.03) | not reliable | 1.00 (= default) | 0.27, 51.7 % |
| BNB | -0.74, 50.7 % | -0.42, 51.7 % | +0.32 (-0.96 … 1.61) | not reliable | -0.32 | -1.11, 51.0 % |
| ADA | -0.97, 51.1 % | 0.95, 52.3 % | +1.92 (0.81 … 3.04) | **better** | -0.48 | 0.36, 52.0 % |
| DOGE | -0.43, 51.2 % | -1.50, 51.6 % | -1.07 (-3.24 … 1.10) | not reliable | -0.61 | -1.35, 51.7 % |
| Mean | -0.71, 51.0 % | -0.32, 51.9 % | +0.39 | 1 of 6 | -0.54 | -0.97, 51.6 % |

1. **Does the winner beat the default? Slightly.** By skill it is better on 4 coins of 6, reliably on one and reliably worse on
   none; the mean gain is within its own error (±0.45 over the coins, which moreover move together).
2. **Accuracy improves on all six coins**, by 0.9 points on average, although log-loss does not follow. So the direction is
   predicted a little better, while the probabilities are not. Accuracy was not the criterion chosen in advance, so this is
   a hint, not a proof.
3. **Three periods instead of one: not decided.** Better on 3 coins, worse on 2, the same on 1.
4. **The small default net is not confirmed.** Its skill is better than the default's on only 2 coins of 6. The default stays.
5. **Even the winners barely predict:** their mean skill is negative, i.e. no better than always predicting the average.
6. Winners are small nets with a short memory: depth 7 – 22 and 4 – 11 neurons; the same candidate (depth 8, 5 neurons)
   won on ETH, BNB and ADA.
7. The gain promised by the search was 1.6 – 4.3 on five of the coins (0 on DOGE) and shrank on the holdout: the final comparison is indispensable.
8. 84 – 92 trainings took 6.5 – 10.5 minutes per coin with 5 threads, while two coins were processed at once.

### 2.5 Are the probabilities too confident?

**Yes, about twice too confident on new data.** Checked on 2026-12-26 on eight coins (those of §2.4, BTC and SOL) with the default net
and the small winner of §2.4 (depth 8, 5 neurons, "tiny"), several seeds each. The *slope* says how the real log-odds of "up" follow the
predicted ones: 1 = right confidence, 0.5 = the predicted deviation from 50 % is twice too large. Skills are in
thousandths and relative to always predicting 50 %; ± is the standard error over the coins.

| Period | Default net | Tiny net |
|---|---|---|
| Training | 0.99 | 1.14 |
| Validation (2024 – 2025) | 0.98 | 0.80 |
| The same period, nets that have never seen it | 0.75 | 0.68 |
| Newest data, the test period (last 11 – 16 months) | **0.42 ± 0.04** | **0.53 ± 0.03** |

For example, when the default net says 57 % the candle goes up in 52.5 % of the cases on the test period.

* **The validation score flatters**: the net is chosen on that very period.
* **The newest market is harder to predict**, and accuracy falls too. The nets do not get "louder" (the spread of their
  predictions is even slightly smaller); the pattern they know has become weaker.
* **More recent training data does not help**: nets trained up to the start of the test period have the same slope
  (0.52 vs. 0.53) and the same skill.

Corrections that use only the past (they change the confidence, never the predicted direction):

| Correction | Default net | Tiny net |
|---|---|---|
| None | -0.53 | -0.24 |
| Slope fitted once on validation | -0.49 (better on 4 coins of 8) | 0.72 (8 of 8) |
| Slope fitted every month on the last 12 months | 0.11 (8 of 8) | **1.26 ± 0.30 (8 of 8)** |
| Halving the confidence | 0.34 (8 of 8) | 1.35 (8 of 8) |
| Average of the seeds, no correction | 0.44 (8 of 8) | 0.56 (8 of 8) |
| Average of the seeds and the monthly slope | 0.29 (8 of 8) | 1.46 (8 of 8) |

1. A correction refreshed from recent outcomes helps on every coin; one fitted once on validation does not help the default net.
2. **With the monthly correction the tiny net beats the default one on all eight coins.** Overconfidence was hiding its advantage in §2.4.
3. The signal remains tiny: the accuracy is 51.8 % for the tiny net and 51.0 % for the default one.

Limits: the coins move together, so eight coins are fewer than eight independent proofs. "Halving" was a guess made in advance, but
one that happens to suit this period. The test periods have now been used several times; only newer candles can confirm the result.

### 2.6 SOLUSDT with BTCUSDT: 1-hour and 15-minute candles

Run on 2026-12-27 with `RnnSearch`, scored with corrected probabilities, Binance history since 2020-08-11. One separate search
per candle size: 120 random candidates, 36 refined ones, 6 finalists with 4 seeds, 4 periods (459 trainings each; 21 minutes for 1h and
1 hour 50 minutes for 15m with 8 threads). Ranges: depth 4 – 48 (1h) and 4 – 96 (15m), one or two layers of 2 – 32, learning rate 0.01 – 0.5,
batch 32 – 256, L2 0 or 1e-5 – 1e-2, taker imbalance and calendar on / off. "Old default" is depth 48, 32 neurons, rate 0.05, batch 32, no L2.

Results on the holdout (since the middle of January 2026), means of 8 seeds, skill in thousandths:

| | 1h: winner | 1h: old default | 15m: winner | 15m: old default |
|---|---|---|---|---|
| Hyper-parameters | depth 8, 2 neurons, rate 0.26, batch 32, L2 1.5e-4 | | depth 91, 2 neurons, rate 0.47, batch 128, L2 5.7e-3 | |
| Skill, corrected | 0.50 | -0.08 | **1.54** | 0.42 |
| Skill, raw | -0.35 | -0.86 | 1.47 | 0.34 |
| Accuracy | 51.30 % | 50.65 % | **52.04 %** | 50.98 % |
| Backtest, corrected probabilities | -26.7 % | -15.0 % | -54.5 % | -12.9 % |
| Difference in skill (95 % interval) | +0.58 (-0.34 … 1.50) | | **+1.12 (0.48 … 1.76)** | |
| Verdict | not reliable | | **better** | |

To choose one set of defaults for both, the leaders were then compared on both candle sizes, on the search periods only
(4 periods, 4 seeds, skill in thousandths, ± standard error of the difference from the old default):

| Candidate (core features and BTC) | 1h | 15m |
|---|---|---|
| **depth 8, 2 neurons, rate 0.26, batch 32, L2 1.5e-4 (new default)** | **3.47** (+2.44 ± 0.75) | 1.88 (+1.36 ± 0.24) |
| depth 91, 2 neurons, rate 0.47, batch 128, L2 5.7e-3 | 2.47 (+1.44 ± 0.73) | 1.98 (+1.46 ± 0.26) |
| depth 20, 3 neurons, rate 0.48, batch 64, L2 7.2e-4 | 2.95 (+1.93 ± 0.67) | 2.15 (+1.63 ± 0.24) |
| depth 11, 3 neurons, rate 0.19, batch 32, L2 9e-5 | 2.91 (+1.89 ± 0.68) | 2.00 (+1.48 ± 0.25) |
| old default | 1.03 | 0.52 |

1. **The size of the net matters most: small wins.** All the finalists have 2 – 6 neurons. In the first round the rank correlation of the
   number of neurons with the skill is -0.25 (1h) and -0.50 (15m), and a second layer does not help either (-0.20 and -0.41). For the other parameters it is at most 0.22 (error 0.09).
2. **More candles do not help** such nets: on 15m depth 8 is as good as depth 91, on 1h rather better (3.47 vs. 2.47).
3. **BTC as the auxiliary coin helps on 1h at most** (+0.91 ± 0.50 with depth 8, -0.05 ± 0.43 with depth 91) and rather hurts
   on 15m (-0.45 ± 0.21 and -0.40 ± 0.22). Neither is conclusive.
4. Taker imbalance and calendar bring nothing convincing.
5. **The signal does not pay the fees.** Without the 0.1 % per trade all the backtests above end between -0.4 % and +2.8 %.

Limits: the best candidates were picked on the very periods of the second table, which flatters them. The new default itself was not compared
on the holdout of the 15m candles. Most of the 1h holdout had been looked at before (§2.2, §2.5), without BTC. The winners lie at the lower
end of the range of neurons, so a single neuron might do as well.

## 3. How a set of hyper-parameters is scored

### 3.1 The holdout stays closed

The last 15 % of the samples (today's test segment) is cut off **before** the search starts. The search
code never receives those candles. They are used once, at the end, for the final model (§5).

### 3.2 Walk-forward folds

The remaining 85 % is scored on three consecutive periods, always training on the past only:

```
fold 1  |<---- train ---->|stop|score|
fold 2  |<------- train ------->|stop|score|
fold 3  |<---------- train ---------->|stop|score|   || holdout (closed)
```

* **stop** drives the learning-rate decay and early stopping; **score** gives the score. If one segment did
  both, the score would be the best of many epochs on the very same data, hence too good.
* This is exactly the existing train / validation / test structure of `PredictionDataset`, so `RnnTrainer`
  can be used **unchanged**: a fold is a dataset whose "test" segment is the score segment.
* The usual embargo separates the segments. The normaliser is fitted on the training part of each fold.

### 3.3 Everyone is scored on the same candles

Depth and optional features change which windows are valid, so two candidates would normally be scored on
slightly different candles. The fold boundaries are therefore fixed in time, with the embargo of the largest
depth in the search, and only the target candles valid for **all** the candidates are scored.

### 3.4 The score

* **Log-loss skill** (`DirectionReport.LogLossSkill`), averaged over the folds. Accuracy only counts which side
  of 50 % a prediction is on, which makes it a much noisier way to rank candidates. It is shown, but not used.
* Each trial also stores its mean log-loss for ten equal blocks of every score segment. The differences of
  two candidates over the same blocks give the **standard error of the difference**, which is far smaller than
  the error of either score, because both candidates face the same easy and difficult periods.
* **The confidence is corrected before scoring** (`SearchOptions.ScoreCorrected`), as on the Live tab: every 30 days
  a slope is fitted on the outcomes of the last 12 months. At the beginning of a score segment these come from the stop segment.
  Without this, overconfidence hides the better nets (§2.5). Uncorrected skills are stored as well, for information.
  If there are too few outcomes for a correction (short histories, candles longer than 4 hours), the raw probabilities are scored.

### 3.5 Choosing the winner

Take the best candidate, then all those within one standard error of it, and among them choose the **smallest
net** (fewest weights). It is as good as the best one as far as the data can tell, faster, and less
prone to overfitting.

## 4. What is searched, and how

### 4.1 Search space

| Parameter | Default range | Scale |
|---|---|---|
| Depth | 4 – 48 | logarithmic |
| Hidden layers | one layer of 2 – 32; optionally more | logarithmic |
| Learning rate | 0.01 – 0.5 | logarithmic |
| Batch size | 32, 64, 128 | list |
| L2 | 0, 1e-5 – 1e-2 | zero or logarithmic |
| Taker imbalance, calendar | on / off (where available) | list |

Every row can be fixed to a single value instead; the refined candidates (§4.2) keep it, even if the current settings differ.

**Not searched, on purpose:**

* **Tie threshold:** it changes the question being asked, so the scores would not be comparable.
* **Split fractions, history range, symbol, granularity:** they change the exam, not the student.
* **Seed:** choosing the best seed is choosing the luckiest run. Seeds are used to measure luck (§4.2).
* **Max epochs, patience:** early stopping already handles them; the search uses fixed values.

### 4.2 Algorithm: random search with elimination rounds

| Round | Candidates | Each is trained on |
|---|---|---|
| 1 | 36 (the current settings are always one of them) | fold 3 (the most recent one), 1 seed |
| 2 | the best 12 | folds 1 and 2 as well |
| 3 | 12 new ones, each a random neighbour of one of the best 4 | all the folds, 1 seed |
| 4 | the best 4 of rounds 2 and 3 | all the folds, 2 more seeds |

The current settings are never eliminated, so there is always a direct comparison. Round 5 is the final comparison (§5).

With the default numbers ("Normal") that is 36 + 24 + 36 + 24 = 120 trainings, plus up to 8 for keeping the current settings.
The Search tab offers three sizes (`SearchOptions.Quick`, `Normal`, `Thorough`); the command-line tool can set every number.
There is no time budget: the time of a training varies too much between candidates for an honest promise.

A neighbour (`SearchSpace.Refine`) changes depth, layer sizes, learning rate and L2 by a random factor (at most 1.6 – 2.8) and, with
a probability of 25 % each, the batch size, the number of layers and the features. It stays within the searched ranges.

Why not Bayesian optimisation (TPE, Gaussian processes)? It needs an extra dependency or a lot of code, is
harder to run in parallel, and helps most when the score is precise. Here the score is noisy. Candidates come
from a single method (`SearchSpace.Generate`), so it can be added later without touching the rest.

### 4.3 Reproducibility

The candidates are generated up front from a seed (the neighbours from the same seed and the completed rounds 1 and 2), and a
round is evaluated only when it is complete. The search file stores the coin, the period of the candles, the space and the options.
The period is that of the candles cached when the search starts, so later downloads do not prevent it from being continued.
The outcome therefore does not depend on the number of threads, on which training finishes first, or on interruptions.

## 5. The final model and its verdict

1. Train the winner and the current settings on the ordinary split (train / validation / holdout), each with five seeds.
2. Evaluate both on the holdout, once, and compare them with a confidence interval of the difference. It is computed from
   30 long blocks, because neighbouring candles are not independent, and includes the luck of the seeds.
3. Say it in one sentence, for example "better than your current settings", or "no reliable
   improvement; keeping the current settings is just as good". **The second one is a normal outcome.**

The app and the tool count how many stored searches have already used the holdout period for the same coin and granularity and show it
(`SearchStore.CountHoldoutUses`): each look at the holdout makes its verdict weaker. New candles restore it, and live mode (§5.7 of the main design)
remains the only perfectly clean test.

The model of the winner is saved. Of its trainings, the one with the best **validation** result is taken: choosing by the holdout
would make its holdout result too good.

## 6. Components

All in `BAnalyzerCore/Prediction/Search`, free of UI, tested like the rest of the core.

| Type | Role |
|---|---|
| `SearchSpace`, `Candidate` | Ranges, generation of the candidates; a set of hyper-parameters |
| `SearchOptions` | Sizes of the rounds, folds, seeds |
| `SearchData` | Closes the holdout, builds the folds, finds the common target candles (§3) |
| `HyperParameterSearch` | Runs the rounds in parallel and the final comparison; progress, cancellation, resume |
| `SearchState`, `TrialResult`, `FinalComparison` | Everything known about a search, its verdict |
| `SearchRanking` | Plans the rounds, ranks the candidates, finds the winner |
| `PairedComparison` | Difference of two candidates and its standard error |
| `SearchStore` | Saves a search atomically, one file per search; counts the uses of a holdout |
| `SearchTarget` | Coin, auxiliary coin, granularity and period of the candles |
| `SearchRunner` | The whole way from the cached candles to the model of the winner, shared by the app and the tool |

Changes to the existing code are small:

* `DatasetBuilder`: an (internal) overload with explicit segments instead of fractions.
* The note of a model that came from a search says so.
* Native code: none.

### 6.1 Threads

* One training per thread, each with its own `Rnn`. This is the cheap kind of parallelism: the native code keeps
  its buffers per thread and one net is never shared.
* The number of threads is given by the caller (default: half of the logical processors). They have below-normal priority, so that the computer and live
  mode stay responsive.
* The long trainings of a round start first, otherwise the round ends with one thread working and the rest waiting.
* Each training builds its own dataset; only the candles are shared, and they are immutable.
* If the search file is in use when it has to be saved, saving is repeated for up to 5 seconds before the search gives up.

## 7. User experience: the Search tab

Placed between Training and Validation.

* **Left:** the range of each parameter (a single number fixes it), the optional features to switch on and off, thoroughness,
  threads, **Start** / **Stop**; the stored searches with **Continue** / **Delete**. "?" buttons as on the other tabs.
* **Right:** ranked table (parameters, score, difference from the current settings ± error, how thoroughly examined), a
  plot of score against a parameter, progress and remaining time of the round.
* **At the end:** the verdict; the model of the winner is saved to the Models tab. **Copy to Training tab** fills in
  the parameters of any row there.
* Training and search are not run at the same time; live mode may keep running. Closing the app asks, stops the search and keeps it.

### 7.1 Command-line tool

`RnnSearch.exe` (project `RnnSearch`, built next to the app) does the same for any coin, auxiliary coin and granularity, and
downloads the history itself:

```
RnnSearch --symbol SOLUSDT --aux BTCUSDT --granularity 1h --features taker,calendar --candidates 120
```

Without arguments it lists the options. Ctrl+C stops it, `--resume <file>` continues. It uses the data folder of the app next to
it (`--data` changes this), so the app shows its searches and models. Do not run both on the same data folder while one of them
downloads candles.

## 8. Tests

* The holdout: changing its candles arbitrarily does not change anything in the search.
* Folds: chronological, embargoed, identical targets for all the candidates.
* The same seed gives the same ranking with 1 and with 8 threads.
* Stop and resume gives the same result as an uninterrupted search.
* **Predictable synthetic series:** the search finds a net that is clearly better than a bad starting point.
* The search can be continued after newer or older candles have been downloaded.
* Damaged files are reported, not half-loaded; a file in use does not end the search.
* Command-line arguments: ranges, exponents, decimal commas, typos.
* Refined candidates: near the best ones, within the ranges, the same after an interruption.
* The corrected score helps an overconfident net and does not change the trainings.
* The model of the winner reproduces the result of the search.
* **Pure noise:** the verdict is "no reliable improvement". This is the most important test.

## 9. Plan

| Step | Change | State |
|---|---|---|
| 1 | Folds, explicit segments, `PairedComparison` + tests | done |
| 2 | `HyperParameterSearch`, store + tests | done |
| – | **Checkpoint** on several coins | done, see §2.4: a small gain, reliable on one coin of six |
| 3 | Corrected scores, refinement round, Search tab, command-line tool, holdout counter, help texts, README | done |
| 4 | Optional: average of several seeds as one model (§10.1) | open |

## 10. Open questions

1. **Averaging several seeds.** Training the winner with, say, five seeds and averaging their predictions
   removes much of the luck of a single run. It would need a model file with several nets, hence a separate step.
2. **Retraining on all the data** (including validation) for live use. More recent data may help, but such a
   model has no honest test result. Not proposed for now.
3. **Confidence correction** (§2.5): implemented in the Live and Validation tabs, with the slope refitted every 30 days on the
   outcomes of the last 12 months (`rnn-predictor-design.md`, §5.6.6), and in the search (§3.4). Still open: the checkpoint of
   §2.4 should be repeated on newer candles.
