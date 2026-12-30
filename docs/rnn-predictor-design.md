# RnnPredictor — Design

Status: implemented (the open questions and future work are listed in §11).

## 1. Purpose

RnnPredictor is a standalone desktop application in the BAnalyzer solution that:

1. lets the user pick an **exchange, a symbol and a time granularity**;
2. **caches enough k-line history** for that triple to train and validate a model;
3. **trains a recurrent neural net** (the native `Rnn`) whose *depth* is the number of past
   candles it sees;
4. **validates** the trained net on held-out historic data against naive baselines;
5. **applies** the net to the latest closed candles to predict the **direction of the next candle**,
   and keeps doing so live while scoring every past prediction.

### 1.1 Decisions confirmed by the user

| Topic | Decision |
|---|---|
| Prediction target | **Direction** of the next candle: `P(up)` in (0, 1) |
| Input per time step | **OHLCV-derived**, stationary features (§4.2) |
| Horizon | **One candle ahead** |
| Native changes | **Allowed** — extend `BAnalyzerNativeDll` (§3) |
| Application form | **New WPF app** + a **shared UI library** extracted from `BAnalyzer` (§6) |
| Exchanges | **Binance and Bybit** |
| Cache | **Own folder, same on-disk format** as Cache Manager |
| Model persistence | **Yes** — models saved to disk with full metadata (§5.5) |
| Live mode | **Yes** — predict on each new candle and score past predictions (§5.7) |

### 1.2 Non-goals (v1)

* Predicting price *level* or multi-step trajectories. (A price *estimate* is still derived from
  the direction probability via empirical bucket statistics, §5.6.3.)
* Multi-symbol inputs beyond one auxiliary coin (§12). Kept open in §11.
* Automatic trading or integration with the Trade Simulator.
* Hyper-parameter search. The user tunes manually; every run is saved with its metrics. (A search has been added
  since: the Search tab and the `RnnSearch` tool, see [rnn-hyperparameter-search-design.md](rnn-hyperparameter-search-design.md).)
* Investment advice. The UI states this plainly next to every prediction.

### 1.3 A note on expectations

Next-candle direction of liquid crypto pairs is close to a coin flip. A well-built model typically
lands within a few percentage points of 50 % accuracy. The value of this tool is therefore as much in
**honest measurement** (baselines, confidence intervals, calibration, live scoring) as in the net
itself. The design treats evaluation as a first-class feature, not an afterthought.

---

## 2. Current state (what we build on)

### 2.1 Native RNN

`BAnalyzerNative/RNN.{h,cpp}` wraps `DeepLearning::MNet<CpuDC>` from the **DeepLearningOpenCpp 2.6.0**
NuGet package; `BAnalyzerNativeDll/NetInterface.cpp` exports C functions; `BAnalyzerCore/Rnn.cs` +
`NativeDllWrapper.cs` P/Invoke them.

* Every layer is an `RMLayer` (Elman-style recurrent layer with input + recurrent weights + bias,
  gradient clipping at 5.0). Layer sizes are `[input, hidden..., output]`; all layers share the same
  `time_depth`.
* Input: `depth × inputItemSize` doubles (time-major). Output: `depth × outputItemSize` doubles —
  i.e. the net is **sequence-to-sequence**; the output at step *t* sees steps 0..*t*.
* Training: `learn()` = gradient **averaged over the batch**, plain SGD step, `reg_factor` (L2).
  Gradient sum is single-threaded. No momentum/Adam.

**Limitations of the current DLL surface** (all supported by DeepLearningOpenCpp, just not exposed):

| Limitation | Library support |
|---|---|
| All layers hard-wired to `SIGMOID` | `TANH`, `RELU`, `LINEAR`, `SIGMOID` per layer |
| Cost hard-wired to `CROSS_ENTROPY`, `reg_factor = 0` | `SQUARED_ERROR`, `CROSS_ENTROPY`, `LINEAR`; L2 factor |
| No save / load | `msgpack_pack/unpack`, `save_to_file/load_from_file` |
| No seed control | `MNet::reset_random_generator(seed)` (thread-local generator) |
| One P/Invoke + managed callback per evaluated sample | — (batch evaluation is a thin loop) |
| Errors swallowed (`catch (...) { return false; }`) | — |

Good news for the chosen target: **sigmoid output + cross-entropy is exactly a binary classifier**,
so the output layer needs no change; only hidden layers should switch to `TANH`.

### 2.2 Data / cache

* `IClient` (Binance, Bybit) returns raw k-lines; `ExchangeClient<C>` adds the cache.
* `Cache` → `AssetTimeView` (per symbol) → `BlockGrid` (per granularity) → `KLineBlock`s.
  Folder format: `<root>\<SYMBOL>\<granularity.Encode()>\<blocks>`.
* Gaps are filled with `KLine.Invalid(...)` (all-zero prices); `KLine.IsInvalid()` detects them.
* `BlockGrid.Append` uses `MergePreserve` with **the new block preserved** → re-fetching a range
  overwrites stale data. We rely on this (§5.1).
* `ExchangeClient.ReadOutData(symbol, storage, progress)` downloads **all history for all
  granularities** into a caller-provided `Cache`. Too coarse for us (a 1-minute history alone is
  millions of candles), and not incremental.
* Two apps must not share one cache folder: neither sees what the other one downloads. (`Cache.Save` used to clear
  the target folder first; it only replaces the data it saves now.)
* `Cache` is keyed by symbol only, not by exchange → one `Cache` instance per exchange.
* The last candle returned by an exchange is usually **still forming**. If a cache is saved while it
  is forming, the partial candle persists. Training and live inference must only use **closed**
  candles, and top-ups must re-fetch the last cached candle (§5.1).

### 2.3 The `Use_of_RNN` branch

One backup commit (`34cb4dc`) on top of an old `main` (21 commits behind). It adds
`BAnalyzerCore/Oracle/DataAggregator.cs` and an empty `PricePredictor` stub that holds a list of
symbols, a granularity, a chunk size and an `Rnn`.

* `DataAggregator.AggregatePrices` averages chunks of candles (a down-sampling idea). It has two bugs:
  the guard is inverted (`<=` should be `>`, so valid input throws) and the inner loop starts at
  `startIndex` instead of `startKlineIdx`.
* Ideas worth keeping: multi-symbol context and multi-scale (aggregated) inputs — both deferred (§11).
* **Recommendation:** do not merge the branch; this design supersedes it.

---

## 3. Native layer changes

All existing exports stay unchanged (existing `RnnTest` keeps passing). New exports are added.

### 3.1 `BAnalyzerNative::RNN`

```cpp
struct RnnOptions {               // passed by value from the DLL boundary
    const int* activation_ids;    // one per actual layer (layer_item_sizes_count - 1)
    double gradient_clip;         // <= 0 disables; default 5.0
    double rec_weight_scale;      // RMLayer weight_scaling_factor; default 1.0
    unsigned seed;                // used only if use_seed != 0
    int use_seed;
};

RNN(int time_depth, int layer_item_sizes_count, const int* layer_item_sizes, const RnnOptions& opts);

void train(int in_size, const double* in, int ref_size, const double* ref,
           double learning_rate, double reg_factor, CostFunctionId cost);   // new overload

void evaluate_batch(int sample_count, const double* in, double* out) const; // out: sample_count * plain_out

std::vector<unsigned char> serialize() const;          // msgpack::sbuffer of _net
static RNN deserialize(const unsigned char* data, int size); // + re-allocate _context, plain sizes
```

* The seed must be applied with `MNet::reset_random_generator(seed)` **inside the constructor**,
  because the generator is `thread_local`; seeding in a separate P/Invoke call could land on a
  different thread.
* Activation ids are serialized by the layers themselves, so `deserialize` restores them.
* `evaluate_batch` is a plain loop over `act()` (already uses `thread_local` caches). Parallelising it
  is a later optimisation.

### 3.2 New DLL exports (`NetInterface.h/.cpp`)

```cpp
RNN*  RnnConstructEx(int time_depth, int layer_item_sizes_count, const int* layer_item_sizes,
                     const int* activation_ids, double gradient_clip, double rec_weight_scale,
                     unsigned seed, bool use_seed);
bool  RnnBatchTrainEx(RNN*, int in_size, const double* in, int ref_size, const double* ref,
                      double learning_rate, double reg_factor, int cost_function_id);
bool  RnnEvaluateBatch(const RNN*, int sample_count, int in_size, const double* in,
                       int out_size, double* out);       // caller-allocated output buffer
bool  RnnSerialize(const RNN*, GetByteArrayCallBack callback);
RNN*  RnnDeserialize(int size, const unsigned char* data);
void  RnnGetLastError(GetStringCallBack callback);       // thread_local message set by every catch
```

Every existing `catch (...)` is split into `catch (const std::exception& e)` (store `e.what()`) and
`catch (...)` (store a generic message), so managed code can surface *why* a call failed.

### 3.3 `BAnalyzerCore/Rnn.cs`

```csharp
public enum RnnActivation { Sigmoid = 1, Tanh = 2, Relu = 3, Linear = 5 }   // mirrors ActivationFunctionId
public enum RnnCost { SquaredError = 1, CrossEntropy = 2 }                   // mirrors CostFunctionId

public sealed record RnnOptions(IReadOnlyList<RnnActivation> Activations,
    double GradientClip = 5.0, double RecurrentWeightScale = 1.0, int? Seed = null);

public class Rnn : IDisposable
{
    public Rnn(int timeDepth, int[] layerItemSizes);                      // existing
    public Rnn(int timeDepth, int[] layerItemSizes, RnnOptions options);  // new
    public bool Train(double[] input, double[] reference, double learningRate,
                      double regFactor, RnnCost cost);                     // new overload
    public void EvaluateBatch(ReadOnlySpan<double> input, int sampleCount, Span<double> output); // new
    public byte[] Serialize();                                             // new
    public static Rnn Deserialize(byte[] blob);                            // new
    public Rnn Clone() => Deserialize(Serialize());                        // new
    public static string LastError { get; }                                // new
}
```

Fix while touching the file: the finalizer calls `Dispose()`, which can **throw** from the finalizer
thread (process crash). Split into `Dispose(bool disposing)`; never throw when `disposing == false`.

**Threading contract (documented on the class):** an `Rnn` instance is not thread-safe for
training; `Evaluate`/`EvaluateBatch` may run concurrently with each other but not with `Train`.
RnnPredictor uses one instance on the training thread and a separate `Clone()` for live inference.

### 3.4 Precision

`*Single` configurations build the native code with `float`. Whether a msgpack blob written by a
`double` build can be read by a `float` build is unverified (§11). Model metadata records
`NativeSinglePrecision`; loading a model with a mismatching precision is refused with a clear message.

---

## 4. Data and features

### 4.1 Granularities offered

All granularities common to the selected exchange **except `1M`** (variable span, ~100 samples since
2017 — too few to train). The UI shows the estimated sample count for the chosen history before
downloading.

### 4.2 Features (per time step *t*, computed from closed candles)

Let `O, H, L, C, V` be the candle's open, high, low, close and base volume.

| # | Name | Formula | Meaning |
|---|---|---|---|
| 1 | `ret` | `ln(C_t / C_{t-1})` | close-to-close log return |
| 2 | `body` | `ln(C_t / O_t)` | candle body, signed |
| 3 | `upWick` | `ln(H_t / max(O_t, C_t))` | upper shadow |
| 4 | `loWick` | `ln(min(O_t, C_t) / L_t)` | lower shadow |
| 5 | `relVol` | `ln((V_t + ε) / (mean(V_{t-N..t-1}) + ε))`, N = 20 | volume vs. recent average |

All five are **stationary and scale-free**, so a model trained on 2019 prices still makes sense at
2026 prices, and the same feature definitions work for any symbol.

Optional features (off by default, recorded in the model's `FeatureSet`):

* `takerImb = 2·TakerBuyBaseVolume / V − 1` — **Binance only** (Bybit reports `NaN`); the option is
  disabled when the selected exchange is Bybit.
* `sin/cos(hour-of-day)`, `sin/cos(day-of-week)` — only for intraday granularities.
* `Auxiliary` — the five core features of an **auxiliary coin** of the same exchange (§12).

`FeatureSet` is a versioned flags enum; a model can only be applied with the exact feature set it
was trained with.

### 4.3 Normalisation

Per-feature z-score with **mean and standard deviation computed on the training segment only**
(no leakage), then clipped to `[-5, 5]` (flash crashes and listing-day candles would otherwise
saturate `tanh`). The statistics are stored in the model (§5.5).

### 4.4 Labels

`r_{t+1} = ln(C_{t+1} / C_t)`; label `y = 1` if `r > δ`, `0` if `r < −δ`, **`0.5` otherwise**.
Default `δ = 0` (exact ties get 0.5). Cross-entropy with a soft 0.5 target pushes the net towards
"no opinion" for flat candles instead of forcing an arbitrary class. Ties are excluded from accuracy
metrics but included in log-loss.

### 4.5 Samples (windows)

A sample ending at candle *t* consists of:

* input: features of candles `t−D+1 .. t` (`D` = depth), flattened time-major → `D × F` doubles;
* reference: labels for candles `t−D+2 .. t+1` (the next-candle label **at every step**) → `D` doubles;
* the **prediction** used for evaluation/live is the **last** output element (step `t` → candle `t+1`).

Training on all steps (many-to-many) gives `D` times more gradient signal per window than training
on the last step alone, and the native API has no masking anyway. Early steps see less context, but
the weights are shared, so this does not hurt the last step.

A window is valid only if every candle in `t−D−N .. t+1` is valid: not `IsInvalid()`, all prices
`> 0`, and **closed** (`CloseTime < now`). Invalid windows are skipped and counted; the count is
shown to the user.

### 4.6 Chronological split with embargo

Samples are ordered by label time and split **chronologically**: train 70 % / validation 15 % /
test 15 % (configurable). Between segments, an **embargo** of `D + N + 1` candles is dropped, so no
candle feeds both a training window and a validation/test window. Random splitting would leak future
information and is not offered.

```
|<--------- train --------->|emb|<-- validation -->|emb|<--- test --->|  → now
```

---

## 5. Core components (`BAnalyzerCore/Prediction`)

Namespace `BAnalyzerCore.Prediction`. Everything here is UI-free and unit-testable; the core does
not know about `ExchangeId` (that enum lives in the UI layer) and takes an `IClientCached` plus an
exchange *label* string.

```mermaid
flowchart LR
  subgraph Core[BAnalyzerCore]
    EC[ExchangeClient<br/>CacheHistoryAsync] --> HS[HistoryStore<br/>per exchange Cache]
    HS --> FE[FeatureExtractor]
    FE --> DB[DatasetBuilder<br/>windows, labels, split, normaliser]
    DB --> TR[RnnTrainer]
    TR --> RNN[(Rnn native)]
    TR --> EV[DirectionEvaluator<br/>metrics, baselines]
    TR --> MS[PredictorModelStore]
    MS --> LP[LivePredictor]
    HS --> LP
    LP --> PJ[PredictionJournal]
  end
  App[RnnPredictor WPF] --> HS & TR & EV & MS & LP
```

### 5.1 Incremental history download — `IClientCached.CacheHistoryAsync`

```csharp
/// Ensures that <paramref name="storage"/> holds the k-lines of the given symbol/granularity from
/// max(from, listing time) up to the latest closed candle. Downloads only what is missing:
/// backwards from the earliest cached candle and forwards from the LAST cached candle (re-fetched,
/// to replace a candle that may have been cached while still forming).
Task<bool> CacheHistoryAsync(string symbol, TimeGranularity granularity, DateTime from,
    Cache.Cache storage, CachingProgressReport progress, CancellationToken ct);
```

* Implemented in `ExchangeClient<C>` (paging by `MaxKLinesPerTime`, `FillGapsGeneral`, `AppendThreadSafe`,
  and `SetZeroTimePoint` when the listing start is reached). The full download of BAnalyzer's Cache
  Manager (`ReadOutData`) delegates to it as well.
* An interval without data is not necessarily preceded by the listing time (it can be a long trading halt or the asset
  can be delisted). In this case the exchange is asked for the latest older candle of its coarsest granularity
  (one request covers years), and downloading continues from there. Once everything has been downloaded, the
  periods without data in-between the cached blocks are filled with `KLine.Invalid(...)`.
* Writes into a caller-provided `Cache` (same pattern as `ReadOutData`) — not into the client's own
  internal cache, which stays dedicated to chart browsing.
* Internal gaps (holes between blocks) are filled too, by walking `BlockGrid.Blocks`.
* Cancellation is checked between pages; partial results remain in `storage` (valid, just shorter).
* `StubToolClient` in the tests implements `IClientCached` and must get the new member.

### 5.2 `HistoryStore`

Owns one `Cache` per exchange and its folder `RnnPredictorData\Cache\<Exchange>\` (a regular
`Cache` folder → can be opened by BAnalyzer's Cache Manager).

* Lazy, per-symbol load: needs a small additive API on `Cache`:
  `LoadSymbol(string folderPath, string symbol)` and `SaveSymbol(string folderPath, string symbol)`
  which (de)serialise one `AssetTimeView` in **only that symbol's** sub-folder. `Cache.Save`
  does the same for every symbol of the cache.
* Saving is incremental (`BlockGrid.SaveThreadSafe`): only the blocks that have changed are written, each
  one atomically, and the files whose data has been replaced are deleted last; saved candles the grid does not
  cover are kept. The last candle of the grid, or the last one before a gap in it, is not written if the saved
  data goes on after it, since it may still have been forming when it was downloaded. If saving is interrupted
  in between, the folder contains overlapping blocks; `BlockGrid.Load` merges them giving priority to the ones
  written later.
* The cache folder contains `exchange.txt` with the name of the exchange, so that BAnalyzer's Cache Manager
  does not mix the data of different exchanges.
* `UpdateAsync(client, exchange, symbol, granularity, from, progress, ct)` → `CacheHistoryAsync` into the
  exchange's `Cache`, then persists the symbol (also if the download failed or was cancelled, so that the
  data downloaded so far is kept). Downloads and live top-ups both go through it; those of the same symbol
  take turns, those of different symbols don't wait for each other.
* `GetClosedKLines(exchange, symbol, granularity, from, to, now)` → `IReadOnlyList<KLine>` from the grid
  (`BlockGrid.RetrieveContiguousThreadSafe`, which pads holes between blocks with `KLine.Invalid`),
  trimmed to closed candles.
* `Describe(exchange, symbol, granularity)` → begin, end, candle count, invalid count, bytes (for the Data tab).

### 5.3 `FeatureExtractor`, `FeatureNormalizer`, `DatasetBuilder`

```csharp
[Flags] public enum FeatureSet { Core = 1, TakerImbalance = 2, Calendar = 4 }

public sealed class FeatureExtractor  // stateless
{
    public FeatureExtractor(FeatureSet set, int volumeLookback = 20);
    public int FeatureCount { get; }
    public int WarmUp { get; }                         // candles needed before the first feature row
    public double[] Extract(IReadOnlyList<KLine> candles, out bool[] valid); // row-major, row per candle
}

[DataContract] public sealed class FeatureNormalizer { double[] Mean; double[] Std; double Clip; ... }

public sealed record DatasetOptions(int Depth, double TieThreshold, double TrainFraction,
    double ValidationFraction /* test = rest */);

public sealed class PredictionDataset
{
    // Contiguous, already-normalised buffers → batches are copied with Span slicing, no LINQ.
    public int FeatureCount, Depth;
    public SegmentView Train, Validation, Test;  // sample start indices + label times + next returns
    public FeatureNormalizer Normalizer;
    public int SkippedWindows;
    public void FillBatch(SegmentView seg, ReadOnlySpan<int> sampleIds, Span<double> input, Span<double> reference);
}

public static class DatasetBuilder
{
    public static PredictionDataset Build(IReadOnlyList<KLine> candles, FeatureExtractor extractor, DatasetOptions options);
    // Sample counts Build would produce (no normalisation, never throws for insufficient data): Data tab.
    public static DatasetCounts Survey(IReadOnlyList<KLine> candles, FeatureExtractor extractor, DatasetOptions options);
    // The same for N consecutive valid candles (estimate before downloading).
    public static DatasetCounts Estimate(int candleCount, FeatureExtractor extractor, DatasetOptions options);
}
```

Memory: 300 k candles × 5 features × 8 bytes ≈ 12 MB of features; windows are views (start indices),
not copies.

### 5.4 `RnnTrainer`

```csharp
[DataContract] public sealed record TrainingOptions   // init-only properties with these defaults
{
    int[] HiddenLayers = [2];
    double LearningRate = 0.26;  // gradient is batch-averaged natively
    double LearningRateDecay = 0.5; int DecayPatience = 2;
    int BatchSize = 32; int MaxEpochs = 50; int EarlyStopPatience = 6;
    double L2 = 0.00015; double GradientClip = 5.0; int Seed = 12345;
    int MonitorSampleLimit = 20_000;
}

public sealed record EpochReport(int Epoch, double LearningRate, double TrainLoss, double TrainAccuracy,
    double ValidationLoss, double ValidationAccuracy, bool IsBest, TimeSpan Elapsed);

public static class RnnTrainer
{
    public static Task<TrainingResult> TrainAsync(PredictionDataset data, TrainingOptions options,
        IProgress<TrainingProgress> progress, CancellationToken ct);   // Train(...) = synchronous variant
    public static double[] Predict(Rnn net, PredictionDataset data, SegmentView seg, IReadOnlyList<int> ids = null);
    public static DirectionReport Evaluate(Rnn net, PredictionDataset data, SegmentView seg, IReadOnlyList<int> ids = null);
}
// TrainingResult: BestNet (serialized), BestEpoch, Epochs, StopReason {MaxEpochs, EarlyStop, Cancelled, Diverged},
// Train/Validation/Test DirectionReport of the best net, Elapsed.
```

Algorithm:

1. `new Rnn(D, [F, ...hidden, 1], new RnnOptions([Tanh...Tanh, Sigmoid], clip, Seed: seed))`.
2. Per epoch: shuffle train sample ids with `new Random(seed + epoch)`; for each mini-batch
   `FillBatch` → `Train(input, reference, lr, L2, CrossEntropy)`; report batch progress every ~250 ms.
3. After each epoch: `EvaluateBatch` on validation (full) and on a fixed random subset of train
   (≤ `MonitorSampleLimit`); compute **last-step** log-loss and accuracy.
4. Keep the **best validation log-loss snapshot** (`Serialize()`); halve the learning rate after
   `DecayPatience` epochs without improvement; stop after `EarlyStopPatience`.
5. Cancellation between batches → "stop and keep best". The result always holds the best snapshot,
   never the last weights.
6. Run on a dedicated long-running thread (`TaskCreationOptions.LongRunning`); all native calls for
   this `Rnn` stay on that thread.

The default depth (8), layers, learning rate and L2 were chosen by the hyper-parameter search of 2026-12-27
([rnn-hyperparameter-search-design.md](rnn-hyperparameter-search-design.md), §2.6); before, they were 48, `[32]`, 0.05 and 0.

Rough cost: `D = 48`, `F = 5`, `H = 32` ≈ 0.4 MFLOP per sample forward + backward → 100 k samples ≈
tens of seconds per epoch single-threaded. Acceptable for v1; native parallel gradients are listed in §11.

Determinism: same data + options + seed + build ⇒ identical loss curve (tested).

### 5.5 `PredictorModel` and `PredictorModelStore`

A model file `RnnPredictorData\Models\<SYMBOL>_<gran>_<Exchange>_<yyyyMMdd-HHmmss>.rnnmodel` is a
ZIP (`System.IO.Compression`) containing:

* `model.xml` — `PredictorModelInfo` (`DataContract`, `Namespace = "BAnalyzer.RnnPredictor"`,
  `Version = 1`);
* `net.bin` — `Rnn.Serialize()` blob.

`PredictorModelInfo` fields: `Id` (Guid), `CreatedUtc`, `Exchange`, `Symbol`, `Granularity`
(encoded), `Depth`, `HiddenLayers`, `FeatureSet`, `FeatureVersion`, `VolumeLookback`,
`TieThreshold`, `Normalizer`, segment boundaries and sample counts, `TrainingOptions`,
`EpochsRun`, `BestEpoch`, `NativeSinglePrecision`, the **test `DirectionReport`** (§5.6) and an
optional user `Note`.

Write is atomic (`.tmp` + `File.Move(overwrite: true)`, `FileSystemUtils.WriteAtomically`, shared with `TradeSimFileStore`).
`PredictorModel.PredictNext(candles)` computes `P(up)` from the last `Depth + VolumeLookback`
(`PredictorModelInfo.RequiredCandles`) raw candles
(the live path; tested to match the dataset path exactly). `PredictorModel.SetNote(note)` sets the
user's note before saving. `PredictorModel.PredictSeries(candles)` returns `P(up)` for every window of
a series in batches (equal to `PredictNext` on each prefix).

`ModelEvaluator.Evaluate(model, candles, firstTarget, lastTarget)` → `RangeEvaluation` (predictions,
labels, returns and a `DirectionReport`) evaluates a model on any range of raw candles, e.g. a
loaded model on its train / validation / test periods re-read from the cache; on a dataset segment's
time range it reproduces the segment's evaluation exactly (tested).
`List()` reads only `model.xml` entries, so the model list is cheap to populate.

### 5.6 `DirectionEvaluator` → `DirectionReport`

Computed on any segment from `(pUp[], label[], nextReturn[], lastReturn[])`; last-step outputs only.

#### 5.6.1 Classification quality

* `N`, ties, **base rate** (share of up among non-ties).
* **Accuracy** at threshold 0.5 with a **95 % Wilson interval**; balanced accuracy.
* Baselines: **majority class**, **persistence** (repeat the last candle's direction),
  **base-rate probability** (for log-loss and Brier).
* **One-sided binomial p-value** of accuracy vs. the best baseline accuracy.
* **Log-loss** and **log-loss skill** `1 − LL / LL_base`; **Brier** and Brier skill; **ROC AUC**.

#### 5.6.2 Calibration

10-bin reliability table (mean predicted `P(up)` vs. observed frequency, count per bin).

#### 5.6.3 Confidence buckets → implied move

For confidence thresholds `|p − 0.5| ≥ {0, 0.05, 0.10, 0.15, 0.20}`: coverage, accuracy (+ Wilson CI),
mean and median next-candle return **conditional on the predicted side**. In live mode this table
converts `P(up)` into an *empirical* expected move and a price band, e.g. "historically, when the
model said ≥ 0.60, the next close was +0.11 % on average (median +0.07 %)". This is how the direction
model answers "what will the price be" without pretending to regress it.

#### 5.6.4 Informational backtest

Long-only (`p > θ`, default 0.55) and long/short equity curves of summed log returns minus fees
(0.1 % per side, the Trade Simulator default) vs. buy-and-hold. Labelled *informational, not advice*;
no position sizing.

#### 5.6.5 Overfitting view

Train / validation / test accuracy and log-loss side by side.

#### 5.6.6 Confidence correction (`ConfidenceCorrection`)

Models are too confident on candles newer than their training
([search design](rnn-hyperparameter-search-design.md), §2.5). `ConfidenceCorrection` multiplies the log-odds by one
factor, `P' = sigmoid(slope · logit(P))`, so 50 % stays 50 % and the predicted direction (hence the accuracy) never
changes.

* **Fit:** the slope with the minimal log-loss on the outcomes of the last 365 days (ties count as half), at most the
  last 50 000 candles, limited to [0.01, 2]. Fewer than 2 000 outcomes → no correction (candles longer than 4 hours
  never have enough). The training period is never used: there every model looks well calibrated.
* **Validation:** `CorrectedEvaluation.Create(validation, test)` corrects the test period as it would have been done
  live: refitted every 30 days, only to outcomes known by then. Candles before the first possible fit keep the raw value.
  If there are too few outcomes, the next attempt follows after 30 days (live: after one day), which matters only for short histories.
* **Live:** see §5.7.

### 5.7 `LivePredictor` and `PredictionJournal`

```csharp
public interface ICandleSource   // production: HistoryCandleSource (HistoryStore top-up from the exchange)
{
    Task<(IReadOnlyList<KLine> Candles, bool Success)> GetClosedCandlesAsync(DateTime from, DateTime now, CancellationToken ct);
}

public sealed class LivePredictor : IAsyncDisposable
{
    public LivePredictor(PredictorModel model, ICandleSource source, PredictionJournal journal,
                         TimeProvider time, int historyCandles = 200);
    public Task<LiveUpdate> UpdateAsync(CancellationToken ct);  // one-shot ("Predict now", step 5 of §1)
    public void Start(TimeSpan? interval = null); public Task StopAsync();   // live loop
    public event EventHandler<LiveUpdate> Updated;              // raised on a thread-pool thread
    public event EventHandler<Exception> Failed;
}

public sealed record LiveUpdate(LivePrediction Prediction, bool IsNew, IReadOnlyList<ResolvedPrediction> Resolved,
    IReadOnlyList<KLine> Candles, string Message, DateTime TimeUtc);
[DataContract] public sealed record LivePrediction { ModelId, ForCandleOpenUtc, MadeUtc, PUp,
    double? CorrectedPUp, double? CorrectionSlope, CloseAtPrediction, LastReturn, ImpliedMove Implied }
[DataContract] public sealed record ResolvedPrediction { LivePrediction Prediction, ActualReturn, Label, ResolvedUtc;
    bool? Correct /* null for ties, missing candles and expired predictions */ }
```

* Uses its own `Rnn` instance (`Clone` of the model net) → never contends with training or validation.
* An update: top up the candles (`ICandleSource`) → resolve every pending journal entry whose candle is
  now closed (return vs. `CloseAtPrediction`, label with the model's tie threshold; a missing candle gets
  an undefined label) → predict the candle following the last **closed** candle with
  `PredictorModel.PredictNext`, unless it is already in the journal (each candle is predicted exactly
  once) or it has closed already (the exchange has not published the latest candle yet).
* Confidence correction (§5.6.6): on the first update and then every 30 days (daily while there are too few outcomes) the
  predictor applies the model to the history since the beginning of its validation period and refits the slope. If that
  history can't be brought up to date, predictions are made with the previous correction or without one, and the next
  update tries again. `CorrectedPUp` and `CorrectionSlope` are stored in the journal; they are "null" in older journals.
  `GetCorrectionReports()` compares raw and corrected probabilities on the same resolved predictions. The implied move
  is still looked up by the raw `P(up)`, because the buckets are built from raw probabilities.
* Pending predictions older than `MaxResolveLookbackCandles` (5 000) candles have expired: they are resolved with
  an undefined label and do not affect the live metrics.
* Live loop: a `PeriodicTimer` (5 s, on the injected `TimeProvider`) runs an update when the predicted
  candle has closed (+ 2 s); after an unsuccessful update it retries after 15 s. If the top-up fails,
  nothing is resolved or predicted (the last cached candle may have been cached while still forming).
* If the live window contains an invalid candle, no prediction is made and the reason is reported.
* `TimeProvider` and `ICandleSource` are injected so the logic is testable without waiting for real candles.
* `ImpliedMove.FromBuckets(testBuckets, pUp)`: the most specific test confidence bucket that the prediction
  falls into with ≥ 30 test samples of the predicted side → mean and median move (§5.6.3).
* `PredictionJournal`: per-model `RnnPredictorData\Journals\<modelId>.xml` (DataContract, atomic
  write; a corrupted file is renamed to `*.corrupted` and a new journal is started;
  when loading, a file held by another program is left alone, and the Live tab tries again every
  2 seconds; what could not be saved is tried again after 15 s in the live loop, at every update and on disposal,
  see `HasUnsavedChanges`), plus **running live metrics** (`GetLiveReport()`: a `DirectionReport` of the
  resolved predictions) and a **drift flag** (`IsDrifting`) when the CI of the live accuracy (≥ 30 non-tie
  predictions) lies entirely below the test-set accuracy.
* On exit the application stops the live loop and waits for the running update, because a top-up
  persists the cache.
---

## 6. Solution structure

### 6.1 Shared UI library — `BAnalyzerUi` (phase 0, no behaviour change)

New WPF class library (`net10.0-windows10.0.19041`, x64, same `OutputPath` pattern and the six
solution configurations as `BAnalyzer.csproj`). **Types keep their `BAnalyzer.*` namespaces** so that
C# churn is minimal; only XAML `clr-namespace` mappings gain `;assembly=BAnalyzerUi` and resource
URIs become `pack://application:,,,/BAnalyzerUi;component/...`.

Moved from `BAnalyzer`:

| Area | Files |
|---|---|
| Themes / styles | `Themes\Dark.xaml`, `Themes\Light.xaml`, `Controls\Styles\*.xaml`, `AppThemeController` |
| Converters | `Controls\Converters\*` |
| Utilities | `DataFormatter`, `DateTimeUtils`, `NumericTextBoxBehavior`, `ScottPlotPalette`, `ExtensionConverters` |
| Exchange access | `MultiExchange` (+ `IMultiExchange`, `ExchangeId`; `MultiExchange` becomes `public`) |
| Chart | `ExchangeChartControl`, `ChartData`, `OhlcExtensions`, `TimeFrame`, `ISynchronizableChart` |

`ExchangeId` stays an enum in the same namespace; it is serialised in `settings.xml` only as an
element value, so moving the assembly does not change the contract. (Verified by deserialising an
existing `settings.xml` against the new assemblies; no unit test, since `BAnalyzerCoreTest` targets
plain `net10.0` and cannot reference a WPF library.)

`BAnalyzerUi\UiResources.xaml` merges all the styles and the application-wide converters; each app's
`App.xaml` merges just `pack://application:,,,/BAnalyzerUi;component/UiResources.xaml`.
`AppThemeController.ApplyTheme(bool darkMode)` applies the built-in themes.

`ExchangeChartControl` gets one additive API for prediction overlays:
`SetAnnotations(IReadOnlyList<ChartAnnotation>)` where `ChartAnnotation(DateTime Time, double Price,
bool PredictsUp, AnnotationOutcome Outcome, string ToolTip)` renders ▲/▼ markers coloured by the
outcome (`Pending`, `Hit`, `Miss`, `Tie`); the tool-tip is appended to the info-tip of the candle.

This extraction overlaps with `CodeImprovements_21_11_26.md` §1–2 (shared window chrome base class,
property-change helpers); if those land first, they go into `BAnalyzerUi` as well.

### 6.2 New application — `RnnPredictor`

WPF `WinExe`, references `BAnalyzerCore` and `BAnalyzerUi`. Builds into the shared
`x64\<Config>\` folder (so `BAnalyzerNativeDll.dll` is next to it). To avoid collisions with
BAnalyzer's relative `settings.xml` / `trade-sim.xml`, everything lives under one folder:

```
x64\<Config>\RnnPredictorData\
    rnn-predictor-settings.xml          last selections, hyper-parameters, theme, window layout
    Cache\Binance\<SYMBOL>\<gran>\...   standard Cache format (Cache Manager compatible)
    Cache\ByBit\<SYMBOL>\<gran>\...
    Models\*.rnnmodel
    Journals\<modelId>.xml
    Searches\*.rnnsearch                hyper-parameter searches (finished or interrupted)
```

Solution: add both projects to `BAnalyzer.sln` with mappings for all six configurations. CI needs no
change: the artifact glob `x64/Release/*.exe` picks up `RnnPredictor.exe` automatically.

### 6.3 Project dependencies

```mermaid
flowchart TB
  BAnalyzer[BAnalyzer exe] --> BAnalyzerUi
  RnnPredictor[RnnPredictor exe] --> BAnalyzerUi
  BAnalyzerUi --> BAnalyzerCore
  RnnPredictor --> BAnalyzerCore
  RnnSearch[RnnSearch exe] --> BAnalyzerCore
  BAnalyzerCore -. P/Invoke .-> BAnalyzerNativeDll
  BAnalyzerNativeDll --> BAnalyzerNative
  BAnalyzerNative --> DL[DeepLearningOpenCpp NuGet]
  Tests[BAnalyzerCoreTest] --> BAnalyzerCore
```

---

## 7. User experience

Single main window (custom dark/light chrome as in BAnalyzer). A top bar with **Exchange / Symbol /
Granularity** selectors and the **active model** indicator; below, tabs that follow the workflow of
§1 (Data, Training, Validation, Live) plus a **Models** tab. The selectors are populated after
connecting to the exchanges (symbols are fetched per exchange); if that fails, the status bar shows
the error with a **Retry** button, while saved models can still be browsed and loaded. If only one of the exchanges
is not available, the other one can be used, and **Retry** tries to reach the unavailable one again. All settings
(selection, history range, hyper-parameters, theme, window size) are persisted on exit.

### 7.1 Data tab

* History length: "last N candles" (default 200 000; 1 000 – 1 000 000, and never before 2017) or
  "since date", with an estimated sample count, download size and the resulting train/val/test sizes
  (`DatasetBuilder.Estimate`). The start is aligned to the candle grid.
* **Download / Update** (incremental) with progress (candles received, range stored) and **Cancel**.
* Cached range summary: begin, end, candle count, invalid (gap) candles, % usable windows and the
  actual split of the selected range (`DatasetBuilder.Survey`).
* Candle chart (`ExchangeChartControl`) of the last 2 000 valid candles of the selected range.
  The axes of the price and of the volume fit the visible candles, also while the chart is scrolled.

### 7.2 Training tab

* Hyper-parameters: depth `D` (default 8), hidden layers (default `2`; e.g. `32,16` for two layers), learning rate,
  batch size, max epochs, early-stop patience, L2, tie threshold δ, split fractions, seed, optional
  features (taker imbalance only for Binance, calendar only below 1 day). Inputs are validated as
  typed and stored in the settings.
* **Train** first downloads what is missing in the history (`TrainingHistory`); if the exchange does not answer, the
  stored candles are used with a warning.
* **Train** / **Stop (keep best)**; epoch/batch progress, elapsed time, ETA.
* Live plots (ScottPlot): train vs. validation log-loss and accuracy per epoch, best epoch marked,
  base-rate log-loss and majority accuracy of the validation segment as horizontal reference lines.
  (Train metrics use the monitoring subset, `TrainingOptions.MonitorSampleLimit`.)
* On completion: train / validation / test summaries with verdicts; the model becomes the active
  one; **Save model** (with an optional note).

The Search tab, which looks for better hyper-parameters, is described in
[rnn-hyperparameter-search-design.md](rnn-hyperparameter-search-design.md) (§7).

### 7.3 Validation tab

For the active model (just trained or loaded), evaluated with `ModelEvaluator` on the cached history
of its train, validation and test periods (if that history is missing, the tab says which range to
download; if the cache differs from the training data, a note is shown):

* Metrics table for train / validation / test, side by side with baselines (§5.6.1), Wilson CIs and
  p-value; a one-line verdict, e.g. "Not distinguishable from the best naive baseline (50.5 %), p = 0.31".
* Column "Test, corrected": the same metrics for the corrected probabilities (§5.6.6), with the range of the fitted slopes
  below the table (or the reason why there is no correction). Buckets, equity and ROC use the raw probabilities.
* Reliability diagram (raw and corrected), confidence-bucket table, ROC curve (`DirectionEvaluator.RocCurve`).
* Chart of the last 500 test predictions with hit/miss markers and the informational backtest equity
  curves.

### 7.4 Live tab

* **Prediction card:** the predicted (currently forming) candle's open/close time and countdown,
  `P(up)` as a gauge, corrected `P(up)`, predicted side, implied move and price band from §5.6.3, and the model's test
  accuracy and verdict for context. Always shows "Not financial advice".
* **Predict now** (one-shot) and **Start/Stop live**.
* Journal grid (newest first): candle, time of the prediction, raw and corrected `P(up)`, predicted side, previous close,
  actual move, outcome; running live metrics with CI, raw vs. corrected log-loss and Brier score, and the drift flag.
* Chart of the last 200 closed candles with markers of the scored live predictions.

### 7.5 Models tab

List of saved models (symbol, granularity, exchange, depth, hidden layers, features, created, test
accuracy ± CI, p-value, log-loss skill, note) with **Load** (or double-click), **Delete**,
**Show folder**. Loading a model makes it active and switches the top-bar selectors to its exchange,
symbol and granularity.

### 7.6 Help

* A round **?** button (`HelpButton`) next to every hyper-parameter, optional feature, metric, chart and the
  less obvious elements of the other tabs opens a modal window (`HelpWindow`) with a brief explanation: the
  meaning, how to choose the value or read the result, and the default, allowed and typical values.
  The button and the window are in `BAnalyzerUi`, since the Backtester of the main application uses them too.
* All the texts are in `RnnPredictor/Utils/HelpTopics.cs`. Defaults and limits are taken from the code
  (`TrainingOptions`, `RnnPredictorSettings`, the limits of `TrainingTabControl`), so they stay up to date;
  the typical values and explanations must be revised when the behaviour changes.
* The buttons stay enabled during training and without a connection; they are not tab stops, so "Tab" moves between the inputs. Existing tool-tips are kept as one-line hints.

---

## 8. Threading and robustness

| Work | Thread | Notes |
|---|---|---|
| Download / top-up | thread pool (`async`) | `BlockGrid` is already lock-protected |
| Dataset build | `Task.Run` | pure CPU; not interruptible, a Stop takes effect right after it |
| Training | one `LongRunning` thread | all native calls for the training `Rnn` on it |
| Live inference | timer → thread pool | separate cloned `Rnn` |
| UI updates | Dispatcher via `IProgress<T>` / events | |

* Starting training while live mode runs is allowed (separate nets, separate data snapshots).
* Changing exchange, symbol or granularity cancels downloads and dataset builds for the previous
  selection. A running training continues and its result stays tied to its original selection.
* Native failures surface `Rnn.LastError` in the status bar; no silent `false`.
* Exchange rate limits: paging is sequential per download; Binance's weight budget is ample. Bybit
  (1 000 per page) pacing is monitored; a small delay between pages is added if 429s appear.

---

## 9. Testing (`BAnalyzerCoreTest`)

| Area | Tests |
|---|---|
| Native | `RnnConstructEx` honours activations; `Serialize → Deserialize` gives identical outputs; `EvaluateBatch` equals per-sample `Evaluate`; seeded construction is reproducible; `LastError` is populated on bad input |
| History | `CacheHistoryAsync` with a stub `IClient` (`KLineGenerator`): empty → full, incremental forward/backward, internal-gap fill, last candle replaced, cancellation leaves a consistent grid; `Cache.SaveSymbol/LoadSymbol` round trip |
| Features | hand-computed values for each feature; invalid / zero-price / unclosed candles invalidate the right windows |
| Dataset | **window ↔ label alignment** (the most likely bug), tie labelling, embargo sizes, normaliser fitted on train only, chronological order |
| Metrics | accuracy / Wilson CI / binomial p / log-loss / Brier / AUC / buckets on small hand-made inputs |
| Confidence correction | recovers a known slope; never flips the direction; uses only known outcomes of the last year; the test period is corrected without look-ahead; live refit, retry after a failed download, journals without the new fields |
| Trainer | learns a synthetic predictable series (e.g. strictly alternating up/down) to > 95 % accuracy; identical loss curves for the same seed; cancellation returns the best snapshot |
| Model store | save → list → load round trip; precision mismatch refused; corrupted file handled |
| Live | with a manual `TimeProvider` and a fake `ICandleSource`: predicts once per new closed candle, never on a forming candle, resolves correctly (also missing candles), gaps prevent predictions, journal round trip, drift flag, implied-move bucket choice, live loop start/stop |
| Settings | `settings.xml` compatibility after moving `ExchangeId` to `BAnalyzerUi` (manual check, see §6.1) |

The UI is verified manually; the test plan lists the manual checks per tab.

---

## 10. Implementation plan

Each step builds green and is independently shippable.

| Step | Change | Risk |
|---|---|---|
| 0 | Extract `BAnalyzerUi` (no behaviour change) | medium (mechanical, XAML URIs) |
| 1 | Native: `RnnConstructEx`, `RnnBatchTrainEx`, `RnnEvaluateBatch`, `RnnSerialize/Deserialize`, `RnnGetLastError`; `Rnn.cs`; tests | medium (C++ toolchain, 6 configs) |
| 2 | `CacheHistoryAsync` + `Cache.SaveSymbol/LoadSymbol` + tests | low–medium |
| 3 | Features, normaliser, labels, `DatasetBuilder` + tests | low (but alignment-critical) |
| 4 | `RnnTrainer`, `DirectionEvaluator`, `PredictorModelStore` + tests | medium |
| 5 | `RnnPredictor` app shell: top bar, Data tab, Training tab, Models panel | medium |
| 6 | Validation tab (plots, tables, annotations API on the chart) | low–medium |
| 7 | `LivePredictor`, `PredictionJournal`, Live tab + tests | medium |
| 8 | README section and screenshots | low |

Steps 1–4 can be developed and validated entirely through unit tests before any UI exists.

---

## 11. Open questions and future work

1. **Precision interop** of msgpack blobs between `double` and `float` builds (§3.4). Can
   DeepLearningOpenCpp convert on load? If so, the refusal can be dropped.
2. **Training speed:** parallel gradient accumulation in `MNet::calc_gradient_sum` and/or an Adam
   optimiser in DeepLearningOpenCpp would make larger nets and 1-minute data practical. Should these
   go into the library (new package version) or be emulated here?
3. **Refit on train + validation** after model selection, before the final test? (v1: no.)
4. **Multi-symbol context** (BTC as an input for altcoins), as the `Use_of_RNN` branch intended.
   One auxiliary coin is implemented (§12); several coins and cross-exchange context remain open.
5. **Multi-scale input** (the branch's chunk averaging): append features of a coarser granularity.
6. **Walk-forward validation** (rolling retrain) as a more realistic test than one fixed split.
7. **Minimum granularity:** 1-minute history since 2017 is ~5 M candles (~0.5 GB cached). Keep the
   default history cap, or forbid `1m`/`3m`?
8. Should the Live tab be able to push a prediction to BAnalyzer (e.g. a marker on its charts or a
   tool for the AI Helper)? Out of scope for v1.

---

## 12. Extension: auxiliary coin

The user may add **one auxiliary coin** (e.g. BTCUSDT as context for SOLUSDT) whose price data is fed to
the net together with the data of the predicted (target) coin, in training and in inference.

### 12.1 Decisions confirmed by the user

| Topic | Decision |
|---|---|
| Number of auxiliary coins | **Exactly one** (optional) |
| Exchange | **The same exchange** as the target coin |
| Features | The **five core features** (§4.2) of the auxiliary coin, appended to the target's features |
| Download | The Data tab downloads **both coins together** |

### 12.2 Data

* `FeatureSet.Auxiliary` (flag 8) adds 5 features per time step: `ret, body, upWick, loWick, relVol` of
  the auxiliary candle with the **same open time** as the target candle. Optional target features
  (taker imbalance, calendar) are not duplicated for the auxiliary coin.
* `FeatureExtractor.Extract(candles, auxiliaryCandles, out valid)` aligns the auxiliary series to the
  target series by open time (missing auxiliary candles count as invalid). A row is valid only if the
  target row and the auxiliary row (with its own volume warm-up) are both valid; so windows touching a
  gap of either coin are skipped, and the usable history is the period in which both coins have data.
* Labels, returns, baselines, the backtest and live scoring use the **target coin only**.
* The normaliser covers all features (target + auxiliary) and is still fitted on training rows only.
* `relVol` is computed with an exact (not incremental) sum of the previous volumes, so the features of a
  candle are bit-identical wherever the series starts. A deep recurrent net can amplify last-bit input
  differences in its first time steps into visible changes of `P(up)` (observed: a 1e-14 change at the
  first of 100 steps moved `P(up)` by 6e-4), which made the evaluation of a slice of the history differ
  from the evaluation of the whole history.

### 12.3 Model

* `PredictorModelInfo.AuxiliarySymbol` (null if none); the model is consistent only if
  `FeatureSet.Auxiliary` is set exactly when `AuxiliarySymbol` is. The format version and
  `FeatureExtractor.Version` are unchanged, so models saved before this extension load and work as
  before (their `AuxiliarySymbol` is missing → null).
* `PredictNext(candles, auxiliaryCandles)`, `PredictSeries(candles, auxiliaryCandles)` and
  `ModelEvaluator.Evaluate(..., auxiliaryCandles)` take the auxiliary series (required iff the model has
  one); the model file name becomes `<SYMBOL>+<AUX>_<gran>_<Exchange>_<time>.rnnmodel`.
* `LivePredictor` gets an optional second `ICandleSource` for the auxiliary coin; an update succeeds only
  if both sources are up to date. If the exchange has not yet published the auxiliary candle matching
  the last target candle, no prediction is made and it is retried (the candle is still predicted once).

### 12.4 User experience

* Top bar: an **Auxiliary** selector next to the symbol, `(none)` by default; the auxiliary coin cannot
  be the target coin. The choice is part of the selection (and of the settings).
* Data tab: **Download / Update** fetches the target, then the auxiliary coin; the summary shows the
  cached range of both and the usable samples of the pair.
* Training uses the selected auxiliary coin; Validation and Live use the coin stored in the model
  (loading a model selects its auxiliary coin as well). The Models tab shows an **Auxiliary** column.

### 12.5 Plan

| Step | Change |
|---|---|
| 9 | Core: `FeatureSet.Auxiliary`, aligned extraction, dataset, model, evaluator, live predictor + tests |
| 10 | UI: auxiliary selector, Data/Training/Validation/Live/Models support, README |
