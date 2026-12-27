//Copyright (c) 2026 Denys Dragunov, dragunovdenis@gmail.com
//Permission is hereby granted, free of charge, to any person obtaining a copy
//of this software and associated documentation files(the "Software"), to deal
//in the Software without restriction, including without limitation the rights
//to use, copy, modify, merge, publish, distribute, sublicense, and /or sell
//copies of the Software, and to permit persons to whom the Software is furnished
//to do so, subject to the following conditions :

//The above copyright notice and this permission notice shall be included in all copies or substantial portions of the Software.

//THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED,
//INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A
//PARTICULAR PURPOSE AND NONINFRINGEMENT.IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT
//HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION
//OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE
//SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.

using System.Diagnostics;
using System.Globalization;
using BAnalyzerCore;
using BAnalyzerCore.Clients;
using BAnalyzerCore.DataStructures;
using BAnalyzerCore.Prediction;
using BAnalyzerCore.Prediction.Search;

namespace RnnSearch;

/// <summary>
/// Command-line hyper-parameter search (see "docs/rnn-hyperparameter-search-design.md").
/// </summary>
internal static class Program
{
    /// <summary>
    /// Entry point; returns 0 if the search has been completed, 1 if it has failed and 2 if it has been stopped.
    /// </summary>
    private static async Task<int> Main(string[] args)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        Console.OutputEncoding = System.Text.Encoding.UTF8;

        if (args.Length == 0 || args[0] is "--help" or "-h" or "/?")
        {
            Console.WriteLine(Arguments.Help);
            return 0;
        }

        using var cancellation = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            cancellation.Cancel();
        };

        try
        {
            return await RunAsync(new Arguments(args), cancellation.Token) ? 0 : 2;
        }
        catch (OperationCanceledException)
        {
            return 2;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or IOException or InvalidDataException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"Error: {Arguments.GetMessage(e)}");
            return 1;
        }
    }

    /// <summary>
    /// Creates or loads a search and runs it; returns "false" if it has been stopped.
    /// </summary>
    private static async Task<bool> RunAsync(Arguments arguments, CancellationToken token)
    {
        var dataFolder = arguments.Get("data", Path.Combine(AppContext.BaseDirectory, "RnnPredictorData"));
        var threads = arguments.Get("threads", Math.Max(1, Environment.ProcessorCount / 2));

        if (threads < 1)
            throw new ArgumentException("--threads: at least one thread is required");

        var download = !arguments.Has("no-download");
        var saveModel = !arguments.Has("no-model");
        var store = new SearchStore(Path.Combine(dataFolder, "Searches"));
        var history = new HistoryStore(Path.Combine(dataFolder, "Cache"));
        SearchState state;

        if (arguments.Get("resume", null) is { } path)
        {
            arguments.CheckAllUsed();
            state = SearchStore.Load(path);
        }
        else
        {
            var exchange = arguments.Get("exchange", "Binance");
            var symbol = arguments.Get("symbol", null) ?? throw new ArgumentException("--symbol is required");
            var auxiliary = arguments.Get("aux", null);
            using IClientCached client = exchange.ToUpperInvariant() switch
            {
                "BINANCE" => new ExchangeClient<ClientBinance>(),
                "BYBIT" => new ExchangeClient<ClientByBit>(),
                _ => throw new ArgumentException($"--exchange: \"{exchange}\" is not known"),
            };
            exchange = client is ExchangeClient<ClientBinance> ? "Binance" : "ByBit";
            var seconds = arguments.GetGranularitySeconds();
            var granularity = client.Granularities.FirstOrDefault(x => x.Seconds == seconds);

            if (!granularity.IsValid)
                throw new ArgumentException($"{exchange} has no candles of this granularity");

            var from = DateTime.SpecifyKind(arguments.Get("from", new DateTime(2017, 1, 1)), DateTimeKind.Utc);
            var features = auxiliary == null ? FeatureSet.Core : FeatureSet.Core | FeatureSet.Auxiliary;
            var target = new SearchTarget(exchange, symbol.ToUpperInvariant(), auxiliary?.ToUpperInvariant(), granularity.Encode(), from, DateTime.UtcNow);
            state = new SearchState(target, arguments.GetBaseline(features), arguments.GetSpace(features), arguments.GetOptions());
            arguments.CheckAllUsed();

            foreach (var coin in new[] { target.Symbol, target.AuxiliarySymbol }.Where(x => download && x != null))
            {
                Console.WriteLine($"Downloading {coin} {granularity.Name}...");

                if (!await history.UpdateAsync(client, exchange, coin, granularity, from, null, token))
                    throw new InvalidOperationException($"The history of {coin} could not be downloaded completely; try again.");
            }
        }

        var data = SearchRunner.CreateData(state, history);
        store.Save(state);
        var uses = store.CountHoldoutUses(state, data.HoldoutBegin, data.HoldoutEnd);
        Console.WriteLine($"""
            {state.Target}: {data.Signature}
            Search file: {store.GetPath(state)}
            Holdout: {data.HoldoutBegin:yyyy-MM-dd} - {data.HoldoutEnd:yyyy-MM-dd}, used by {uses} earlier search(es)
            Current settings: {state.Candidates[0]}
            """);

        using var model = await Task.Run(() => SearchRunner.Run(state, data, store, threads, new ConsoleProgress(), token), CancellationToken.None);

        if (model == null)
        {
            Console.WriteLine($"Stopped. Continue with: {arguments.GetResumeCommand(store.GetPath(state), dataFolder)}");
            return false;
        }

        Report(state);

        if (saveModel)
            Console.WriteLine($"Model: {new PredictorModelStore(Path.Combine(dataFolder, "Models")).Save(model)}");

        return true;
    }

    /// <summary>
    /// Prints the ranking and the verdict.
    /// </summary>
    private static void Report(SearchState state)
    {
        Console.WriteLine("\nRanking (skills in thousandths; difference from the current settings with its standard error)");

        foreach (var x in SearchRanking.Rank(state).Where(x => x.Stage > 1))
            Console.WriteLine($"{x.Id,4}{(x.Stage == 3 ? '*' : ' ')} {1000 * x.Skill,7:F2} {1000 * x.VersusBaseline.Difference,7:F2} ± {1000 * x.VersusBaseline.StandardError,-5:F2} {x.Candidate}");

        var final = state.Final;
        Console.WriteLine($"\nHoldout {final.HoldoutBegin:yyyy-MM-dd} - {final.HoldoutEnd:yyyy-MM-dd}, means over {final.WinnerResults.Length} seeds");
        Print("Winner", final.WinnerResults);
        Print("Current", final.BaselineResults);
        Console.WriteLine($"Winner #{final.Winner}: {state.Candidates[final.Winner]}");
        Console.WriteLine($"Difference {1000 * final.Difference:F2} ({1000 * final.Lower:F2} .. {1000 * final.Upper:F2}): " + final.Verdict switch
        {
            SearchVerdict.Better => "the winner is better than the current settings.",
            SearchVerdict.Worse => "the winner is WORSE than the current settings; keep them.",
            _ => "no reliable difference from the current settings.",
        });

        static void Print(string name, HoldoutResult[] results)
        {
            static string Percent(double logReturn) => $"{100 * (Math.Exp(logReturn) - 1):F1} %";
            Console.WriteLine($"{name,-8} skill {1000 * results.Average(x => x.Skill),6:F2} (raw {1000 * results.Average(x => x.RawSkill),6:F2}), " +
                $"accuracy {100 * results.Average(x => x.Accuracy):F2} %, AUC {results.Average(x => x.Auc):F4}, " +
                $"backtest {Percent(results.Average(x => x.BacktestReturn))} in {results.Average(x => x.BacktestTrades):F0} trades, " +
                $"corrected {Percent(results.Average(x => x.ScoredBacktestReturn))} in {results.Average(x => x.ScoredBacktestTrades):F0} trades");
        }
    }

    /// <summary>
    /// Prints the progress from time to time.
    /// </summary>
    private sealed class ConsoleProgress : IProgress<SearchProgress>
    {
        private static readonly TimeSpan Interval = TimeSpan.FromSeconds(30);
        private readonly Stopwatch _total = Stopwatch.StartNew();
        private TimeSpan _last;

        /// <inheritdoc/>
        public void Report(SearchProgress value)
        {
            if (value.Total == 0 || value.Completed > 0 && value.Completed < value.Total && _total.Elapsed - _last < Interval)
                return;

            _last = _total.Elapsed;
            Console.WriteLine($"{_last:hh\\:mm\\:ss} round {value.Round} of {HyperParameterSearch.FinalRound}: {value.Completed}/{value.Total}");
        }
    }
}
