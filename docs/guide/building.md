# Building and project structure

[← Back to the overview](../../README.md)

## Requirements

* 64-bit Windows 10 (version 2004) or later, and a processor with AVX2
* Visual Studio 2026 with the workloads **.NET desktop development** (with .NET 10) and **Desktop development with C++**
* only for the `IntelCompiler` configurations: Intel C++ Compiler 2026

## Build from the command line

In the **Developer PowerShell for VS 2026**, in the folder of the repository:

```powershell
msbuild BAnalyzer.sln -restore -p:RestorePackagesConfig=true -p:Configuration=Release -p:Platform=x64 -m
```

The programs are then in `x64\Release`.

| Configuration | Difference |
|---|---|
| `Release`, `Debug` | Double precision |
| `ReleaseSingle`, `DebugSingle` | Single precision |
| `IntelCompiler`, `IntelCompilerSingle` | Native code built with the Intel compiler |

## Run the tests

```powershell
dotnet test x64\Release\BAnalyzerCoreTest.dll
```

`build-and-test.ps1` rebuilds all the configurations and runs the tests of each.

> [!WARNING]
> `build-and-test.ps1` deletes the output folders `x64\<configuration>` first, including what the programs have stored there: the
> settings, the simulated account, the bots with their accounts, the downloaded history and the models. Copy what you want to keep.

GitHub builds the `Release` configuration and runs the tests for every push and pull request to `main`.

## Projects

| Project | Content |
|---|---|
| `BAnalyzer` | Main application (WPF) |
| `RnnPredictor` | Application for training and using the networks (WPF) |
| `RnnSearch` | Command-line search |
| `BAnalyzerUi` | Charts, styles and themes shared by the two applications |
| `BAnalyzerCore` | Exchanges, cache, AI Helper, backtester and bots, trade simulator, prediction and search |
| `BAnalyzerNative`, `BAnalyzerNativeDll` | Recurrent neural network in C++ |
| `BAnalyzerCoreTest` | Tests |

## Main libraries

[Binance.Net](https://www.nuget.org/packages/Binance.Net) and [Bybit.Net](https://www.nuget.org/packages/Bybit.Net) (market data),
[ScottPlot](https://scottplot.net) (charts), [ML.NET](https://dotnet.microsoft.com/apps/machinelearning-ai/ml-dotnet) (indicators),
[NAudio](https://www.nuget.org/packages/NAudio.WinMM) (microphone), [Markdig.Wpf](https://www.nuget.org/packages/Markdig.Wpf) (formatted answers),
DeepLearningOpenCpp (neural networks).

## Design documents

* [RnnPredictor](../rnn-predictor-design.md)
* [Hyper-parameter search](../rnn-hyperparameter-search-design.md)
