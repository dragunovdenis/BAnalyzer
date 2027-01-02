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
    /// Size of the context window the models are run with, in tokens. Zero if
    /// the size is left up to the Ollama service
    /// (or "null" if no choice has been made yet).
    /// </summary>
    [DataMember]
    public int? ContextWindow { get; set; }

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
    }
}
