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

using System.Globalization;
using System.IO;
using System.Windows;
using BAnalyzer.Controls;
using BAnalyzer.DataStructures;
using BAnalyzerCore.Backtest;
using BAnalyzerCore.Bots;
using BAnalyzerCore.DataStructures;
using BAnalyzerCore.Prediction;

namespace BAnalyzer.Utils;

/// <summary>
/// The networks of RnnPredictor as the bots see them, and the editor of a bot, which offers them.
/// </summary>
public static class BotNetworks
{
    /// <summary>
    /// The folder RnnPredictor keeps its networks in.
    /// </summary>
    public static string Folder { get; } = Path.Combine(AppContext.BaseDirectory, "RnnPredictorData", "Models");

    /// <summary>
    /// Returns the networks that predict the given market, the newest first.
    /// </summary>
    public static IReadOnlyList<PredictorModelEntry> Find(ExchangeId exchange, string symbol,
        TimeGranularity granularity)
    {
        try
        {
            return granularity.IsValid && !string.IsNullOrEmpty(symbol)
                ? BacktestRunner.FindModels(Folder, exchange.ToString(), symbol, granularity)
                : [];
        }
        catch (Exception)
        {
            // A folder that can't be read is a folder without networks.
            return [];
        }
    }

    /// <summary>
    /// Returns the first day (UTC) that lies entirely in what the given network has not been trained on.
    /// </summary>
    public static DateTime GetFirstUnseenDay(PredictorModelInfo model)
    {
        var unseen = BacktestRunner.GetFirstUnseenTime(model);
        return unseen == unseen.Date ? unseen : unseen.Date.AddDays(1);
    }

    /// <summary>
    /// Describes the given network in the list of the editor. It begins with what the name of a bot
    /// that follows the network shows of it, so that the two can be matched.
    /// </summary>
    private static string Describe(PredictorModelEntry network) =>
        $"{NetworkPreset.GetTag(network.FilePath)} · depth {network.Info.Depth}" +
        (network.Info.HasAuxiliary ? $" · with {network.Info.AuxiliarySymbol}" : string.Empty) +
        " · unseen from " + GetFirstUnseenDay(network.Info).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>
    /// Opens the parameters of a bot for the given market; returns the edited definition,
    /// or "null" if the user has given up.
    /// </summary>
    public static BotDefinition Edit(Window owner, BotDefinition definition, ExchangeId exchange, string symbol,
        TimeGranularity granularity)
    {
        var preset = BotCatalog.Find(definition);

        if (preset == null)
            return null;

        var networks = preset.Parameters.Any(x => x.Kind == BotParameterKind.Network)
            ? Find(exchange, symbol, granularity).Select(x =>
                new BotEditorWindow.NetworkChoice(Path.GetFileName(x.FilePath), Describe(x))).ToArray()
            : [];

        var editor = new BotEditorWindow(preset, definition, networks) { Owner = owner };
        return editor.ShowDialog() == true ? editor.Definition : null;
    }
}
