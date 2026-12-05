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

using BAnalyzer.DataStructures;
using BAnalyzerCore.DataStructures;
using BAnalyzerCore.Prediction;

namespace RnnPredictor.DataStructures;

/// <summary>
/// The exchange, symbol and granularity a model is trained for and applied to.
/// </summary>
public sealed record PredictionTarget(ExchangeId Exchange, string Symbol, TimeGranularity Granularity)
{
    /// <summary>
    /// "True" if all the components are defined.
    /// </summary>
    public bool IsValid => Exchange != ExchangeId.None && !string.IsNullOrWhiteSpace(Symbol) && Granularity.IsValid;

    /// <summary>
    /// Name of the exchange as used by the cache and the model files.
    /// </summary>
    public string ExchangeName => Exchange.ToString();

    /// <inheritdoc/>
    public override string ToString() => $"{Symbol} · {Granularity.Name} · {Exchange}";
}

/// <summary>
/// The model the application currently works with (just trained or loaded from disk).
/// </summary>
/// <param name="Model">The model.</param>
/// <param name="TrainingResult">Result of the training (only for a model trained in the current session).</param>
/// <param name="Dataset">Dataset the model was trained on (only for a model trained in the current session).</param>
public sealed record ActiveModel(PredictorModel Model, TrainingResult TrainingResult, PredictionDataset Dataset)
{
    /// <summary>
    /// Path to the file the model is saved to or "null" if the model is not saved.
    /// </summary>
    public string FilePath { get; init; }

    /// <summary>
    /// "True" if the model is saved.
    /// </summary>
    public bool IsSaved => FilePath != null;
}
