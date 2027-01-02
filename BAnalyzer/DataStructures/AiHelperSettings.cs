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

using System.Runtime.Serialization;
using BAnalyzerCore.Ollama;

namespace BAnalyzer.DataStructures;

/// <summary>
/// Settings of the AI helper: the choices the user made last time.
/// </summary>
[DataContract]
public class AiHelperSettings
{
    /// <summary>
    /// Name of the microphone last chosen (or "null" if no choice has been made yet).
    /// </summary>
    [DataMember]
    public string Microphone { get; set; }

    /// <summary>
    /// Name of the model last chosen to answer the questions
    /// (or "null" if no choice has been made yet).
    /// </summary>
    [DataMember]
    public string ChatModel { get; set; }

    /// <summary>
    /// Name of the model last chosen to transcribe the questions asked by voice,
    /// empty if the voice input has been switched off
    /// (or "null" if no choice has been made yet).
    /// </summary>
    [DataMember]
    public string VoiceModel { get; set; }

    /// <summary>
    /// Size of the context window an earlier version ran all the models with. Kept only until it is known which
    /// model was used with it (see <see cref="TakeOverContextWindow"/>).
    /// </summary>
    [DataMember(EmitDefaultValue = false)]
    private int? ContextWindow { get; set; }

    /// <summary>
    /// The sizes of the context window chosen for the models, in tokens, by the name of the model. Zero if the
    /// size is left up to the Ollama service.
    /// </summary>
    [DataMember]
    private Dictionary<string, int> ContextWindows { get; set; } = new();

    /// <summary>
    /// Returns the size of the context window the given model is run with, in tokens; zero if it is left up to
    /// the Ollama service.
    /// </summary>
    public int GetContextWindow(string model) =>
        model != null && ContextWindows.TryGetValue(model, out var tokens) ? tokens : ContextOption.DefaultTokens;

    /// <summary>
    /// Takes the size of the context window chosen in an earlier version over for the given model, the one that was
    /// used with it. An earlier version has not stored the model if the user has never chosen one; then it is the
    /// first one that is selected. Does nothing if there is no such size (any more) or the model is "null".
    /// </summary>
    public void TakeOverContextWindow(string model)
    {
        if (model == null || ContextWindow is not { } window) return;

        ContextWindows.TryAdd(model, window);
        ContextWindow = null;
    }

    /// <summary>
    /// Remembers the given size of the context window for the given model.
    /// </summary>
    public void SetContextWindow(string model, int tokens) => ContextWindows[model] = tokens;

    /// <summary>
    /// The choices for the regular run of outlooks.
    /// </summary>
    [DataMember]
    public OutlookRunSettings Outlooks { get; private set; } = new();

    /// <summary>
    /// The choices for the simulated trading of the models.
    /// </summary>
    [DataMember]
    public TradingSettings Trading { get; private set; } = new();

    /// <summary>
    /// Fills in what settings of an earlier version do not have.
    /// </summary>
    [OnDeserialized]
    private void OnDeserialized(StreamingContext context)
    {
        Outlooks ??= new OutlookRunSettings();
        Trading ??= new TradingSettings();
        ContextWindows ??= new Dictionary<string, int>();
        TakeOverContextWindow(ChatModel);
    }
}
