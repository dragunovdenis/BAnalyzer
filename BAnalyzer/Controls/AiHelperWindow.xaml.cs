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

using BAnalyzer.Controllers;
using BAnalyzer.DataStructures;
using BAnalyzer.Utils;
using Microsoft.Win32;
using NAudio;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using BAnalyzerCore.Clients;
using BAnalyzerCore.Ollama;
using BAnalyzerCore.TradeSim;

namespace BAnalyzer.Controls;

/// <summary>
/// Display wrapper (view model) of <see cref="ModelInfo"/> that lets the context window be
/// filled in once it is fetched (which takes a separate, slower request),
/// without disturbing the rest of the properties or the selection in the
/// drop-down list the instances are displayed in.
/// </summary>
public class ModelOptionVm(ModelInfo model)
{
    /// <summary>
    /// Name of the option that stands for "no model selected".
    /// </summary>
    private const string NoneName = "(none)";

    /// <summary>
    /// Creates the option that stands for "no model selected".
    /// </summary>
    public static ModelOptionVm CreateNone() => new(new ModelInfo(NoneName, null, null, null, -1))
    {
        IsNone = true
    };

    /// <summary>
    /// Indicates that the option stands for "no model selected".
    /// </summary>
    public bool IsNone { get; private init; }

    /// <summary>
    /// Name of the model (the identifier accepted by the "/api/chat" end-point).
    /// </summary>
    public string Name { get; } = model.Name;

    /// <summary>
    /// Human-readable summary of the model's size, parameter count,
    /// quantization level and context window, suitable for display next to
    /// the model name. Empty if none of the details are available.
    /// </summary>
    public string Description => IsNone ? null : model.Description;

    /// <summary>
    /// The largest context window the model can handle, in tokens; zero or less if it is not known.
    /// </summary>
    public long ContextWindow { get; } = model.ContextWindow;
}

/// <summary>
/// View model of a single request issued by a model, as it is shown in the transcript.
/// </summary>
/// <param name="Tool">The name of the tool.</param>
/// <param name="Description">Short description of what has been requested.</param>
/// <param name="Success">Whether the request could be served.</param>
public sealed record ToolCallVm(string Tool, string Description, bool Success)
{
    /// <summary>
    /// What kind of request it is.
    /// </summary>
    public string Label => Tool is AccountTool.ToolName or OrderTool.ToolName ? "Trading:" : "Market data:";
}

/// <summary>
/// What has become of a simulated order of a model, as the transcript shows it.
/// </summary>
/// <param name="Text">What has happened, in the words of the program.</param>
/// <param name="Reason">Why the model wanted it, or "null".</param>
/// <param name="IsExecuted">"True" if something was traded.</param>
public sealed record OrderVm(string Text, string Reason, bool IsExecuted)
{
    /// <summary>
    /// Returns what the transcript shows for the given record of the journal.
    /// </summary>
    public static OrderVm Create(ModelAccountEvent record) => new(
        $"{(record.TradeId != null ? "✔" : "✖")} Simulated account: {ModelAccountText.Describe(record)}",
        string.IsNullOrWhiteSpace(record.Reason) ? null : $"Reason: {record.Reason}", record.TradeId != null);
}

/// <summary>
/// Whether the models can trade, as the user can choose it.
/// </summary>
/// <param name="Mode">The choice.</param>
/// <param name="Name">The way the option is displayed.</param>
/// <param name="Meaning">What it means.</param>
public sealed record TradingOptionVm(TradingMode Mode, string Name, string Meaning)
{
    /// <summary>
    /// The options to choose from.
    /// </summary>
    public static IReadOnlyList<TradingOptionVm> All { get; } =
    [
        new(TradingMode.Off, "Off", "The models can't trade."),
        new(TradingMode.AskUser, "Ask me",
            "If you ask the model to trade its simulated account, it can; you confirm every order."),
        new(TradingMode.ByItself, "By itself",
            "If you ask the model to trade its simulated account, it can, without asking you for each order."),
    ];

    /// <summary>
    /// Returns the name of the option, which is how the drop-down list displays it.
    /// </summary>
    public override string ToString() => Name;
}

/// <summary>
/// An outlook a model has stated in the form code can read, as the transcript shows it.
/// </summary>
/// <param name="Text">The outlook in words, or why the line of the model can't be used.</param>
/// <param name="IsUsable">"True" if the line of the model is a verdict that can be used.</param>
/// <param name="Source">The line as the model wrote it.</param>
public sealed record VerdictVm(string Text, bool IsUsable, string Source)
{
    /// <summary>
    /// Returns what the transcript shows for the given line of an answer.
    /// </summary>
    public static VerdictVm Create(VerdictLine line) => line.Verdict != null
        ? new VerdictVm("Outlook for " + line.Verdict.Describe(), true, line.Text)
        : new VerdictVm("⚠ The model has stated an outlook that can't be used. " + line.Problem, false, line.Text);
}

/// <summary>
/// A single item of the visible conversation transcript.
/// </summary>
/// <remarks>
/// Unlike an ordinary "immutable" view model, this one is mutable: a response
/// of a model is displayed while it is being generated, so the corresponding
/// item grows "in place" instead of being added to the transcript as a whole.
/// </remarks>
public class ChatMessageVm : ObservableObject
{
    /// <summary>
    /// Constructor.
    /// </summary>
    public ChatMessageVm(string title, string content, bool isRequest,
        string model = null, string question = null, DateTime timeStamp = default)
    {
        Title = title;
        _content = content;
        Alignment = isRequest ? HorizontalAlignment.Right : HorizontalAlignment.Left;
        Model = model;
        Question = question;
        TimeStamp = timeStamp;
    }

    /// <summary>
    /// Caption of the item.
    /// </summary>
    public string Title { get; }

    /// <summary>
    /// Position of the item within the transcript.
    /// </summary>
    public HorizontalAlignment Alignment { get; }

    /// <summary>
    /// Model that produced the item ("null" for the items that are not model responses).
    /// </summary>
    public string Model { get; }

    /// <summary>
    /// The message the response was given to.
    /// </summary>
    public string Question { get; }

    /// <summary>
    /// Moment the item was added.
    /// </summary>
    public DateTime TimeStamp { get; }

    /// <summary>
    /// Indicates that the item is a model response and thus can be saved to a file.
    /// </summary>
    public bool CanSave => Model != null;

    /// <summary>
    /// What is said below every response of a model. It comes from the program, so that no model can leave it out,
    /// and is not a part of the conversation the model is shown.
    /// </summary>
    public const string DisclaimerText =
        "This is not financial advice. Anyone who uses this information does so at their own risk.";

    /// <summary>
    /// The text shown below the item ("null" for the items that are not model responses).
    /// </summary>
    public string Disclaimer => Model != null ? DisclaimerText : null;

    private string _content;

    /// <summary>
    /// Text of the item. It is the "markdown" source as the model produced it,
    /// which is what gets saved to a file, no matter how it is displayed.
    /// </summary>
    public string Content
    {
        get => _content;
        set
        {
            if (_content == value) return;

            _content = value;
            OnPropertyChanged();
        }
    }

    /// <summary>
    /// Indicates that the answer is displayed as a formatted "markdown"
    /// rather than as a plain text.
    /// </summary>
    /// <remarks>
    /// While an answer is being streamed, its "markdown" is necessarily
    /// incomplete (a table is a table only once its last row has arrived), so
    /// re-rendering it on every token would produce a flicker of half-built
    /// constructs. The plain text is therefore shown until the answer is
    /// complete, and only then it is handed over to the renderer.
    /// </remarks>
    public bool IsFormatted
    {
        get;
        private set
        {
            if (field == value) return;

            field = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsPlainText));
            OnPropertyChanged(nameof(FormattedContent));
        }
    }

    /// <summary>
    /// The "markdown" to render: "null" until the answer is complete, because
    /// rendering is expensive even if the result is not visible. The lines of
    /// the answer that are verdicts are left out: they are shown in words
    /// below it (see <see cref="Verdicts"/>).
    /// </summary>
    public string FormattedContent => IsFormatted ? _answerWithoutVerdicts ?? Content : null;

    /// <summary>
    /// The answer without its verdict lines ("null" if it has none, or is not complete).
    /// </summary>
    private string _answerWithoutVerdicts;

    /// <summary>
    /// The outlooks the answer states in the form code can read, in words;
    /// those that can't be used are shown with the reason.
    /// </summary>
    public IReadOnlyList<VerdictVm> Verdicts
    {
        get;
        private set
        {
            field = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasVerdicts));
        }
    } = [];

    /// <summary>
    /// Indicates that the answer states an outlook in the form code can read.
    /// </summary>
    public bool HasVerdicts => Verdicts.Count > 0;

    /// <summary>
    /// Indicates that the answer is displayed as a plain text.
    /// </summary>
    public bool IsPlainText => !IsFormatted;

    /// <summary>
    /// Declares the item complete, so that its content can be displayed in
    /// its final, formatted form.
    /// </summary>
    /// <param name="verdicts">
    /// What the answer says of an outlook, or "null" if it was not read (the
    /// turn has failed or was terminated).
    /// </param>
    public void Complete(VerdictReading verdicts = null)
    {
        if (verdicts is { Lines.Count: > 0 })
        {
            _answerWithoutVerdicts = verdicts.Answer;
            Verdicts = verdicts.Lines.Select(VerdictVm.Create).ToArray();
        }

        IsFormatted = true;
    }

    /// <summary>
    /// The "reasoning" the model produced before the answer. Stays empty for
    /// the models that do not report it.
    /// </summary>
    public string Thinking
    {
        get;
        set
        {
            if (field == value) return;

            field = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasThinking));
        }
    }

    /// <summary>
    /// Indicates that there is a "reasoning" to display.
    /// </summary>
    public bool HasThinking => !string.IsNullOrEmpty(Thinking);

    /// <summary>
    /// Indicates that the "reasoning" section is unfolded. It is kept unfolded
    /// while the reasoning is being generated (so that the user can watch the
    /// process) and gets folded when the answer itself begins to arrive.
    /// </summary>
    public bool IsReasoningExpanded
    {
        get;
        set
        {
            if (field == value) return;

            field = value;
            OnPropertyChanged();
        }
    }

    /// <summary>
    /// Appends the given portion of the "reasoning" to the item.
    /// </summary>
    public void AppendThinking(string text)
    {
        if (_thinkingBreakPending && HasThinking)
            Thinking = Thinking.TrimEnd() + Environment.NewLine + Environment.NewLine;

        _thinkingBreakPending = false;

        Thinking += text;
    }

    private bool _thinkingBreakPending;

    /// <summary>
    /// Separates the "reasoning" produced so far from the one that is about to
    /// follow. Called between the rounds of a conversation turn in which the
    /// model requests the market data: the rounds are separate trains of
    /// thought and running them together reads as a single confused one.
    /// </summary>
    /// <remarks>
    /// The separator is inserted lazily, when (and if) the next portion of the
    /// reasoning arrives, so that a round that produces no reasoning at all
    /// does not leave a dangling blank line at the end.
    /// </remarks>
    public void BreakThinking() => _thinkingBreakPending = true;

    /// <summary>
    /// Appends the given portion of the answer to the item.
    /// </summary>
    public void AppendContent(string text) => Content += text;

    /// <summary>
    /// Descriptions of the market data requests the model has issued while
    /// producing the item.
    /// </summary>
    public ObservableCollection<ToolCallVm> ToolCalls { get; } = [];

    /// <summary>
    /// Indicates that there are market data requests to display.
    /// </summary>
    public bool HasToolCalls => ToolCalls.Count > 0;

    /// <summary>
    /// Registers a request issued by the model.
    /// </summary>
    public void AddToolCall(string tool, string description, bool success)
    {
        ToolCalls.Add(new ToolCallVm(tool, description, success));
        OnPropertyChanged(nameof(HasToolCalls));
    }

    /// <summary>
    /// What has become of the simulated orders the model has placed while producing the item.
    /// </summary>
    public ObservableCollection<OrderVm> Orders { get; } = [];

    /// <summary>
    /// Indicates that the model has placed simulated orders.
    /// </summary>
    public bool HasOrders => Orders.Count > 0;

    /// <summary>
    /// Registers a simulated order that has been dealt with.
    /// </summary>
    public void AddOrder(ModelAccountEvent record)
    {
        Orders.Add(OrderVm.Create(record));
        OnPropertyChanged(nameof(HasOrders));
    }
}

/// <summary>
/// States the "AI helper" window can be in.
/// </summary>
internal enum AiHelperStatus
{
    Checking,
    Unavailable,
    NoModels,
    Ready,
    Busy,
    Streaming,
    Recording,
    Transcribing
}

/// <summary>
/// Interaction logic for AiHelperWindow.xaml
/// </summary>
public partial class AiHelperWindow : INotifyPropertyChanged
{
    private readonly AiAgent _agent;

    /// <summary>
    /// The service the conversation is run against.
    /// </summary>
    private readonly IOllamaClient _ollamaClient;

    /// <summary>
    /// Where the choices of the user are remembered.
    /// </summary>
    private readonly AiHelperSettings _settings;

    /// <summary>
    /// The exchange the market data is taken from.
    /// </summary>
    private readonly IClientCached _marketClient;

    /// <summary>
    /// Where the outlooks the models state are recorded.
    /// </summary>
    private readonly VerdictJournal _journal;

    /// <summary>
    /// Lets the models trade in their simulated accounts.
    /// </summary>
    private readonly ModelTradingController _trading;

    /// <summary>
    /// The item of the answer that is being produced, or "null".
    /// </summary>
    private ChatMessageVm _currentResponse;

    /// <summary>
    /// Constructor.
    /// </summary>
    public AiHelperWindow(IOllamaClient ollamaClient, IMultiExchange exchange, AiHelperSettings settings,
        VerdictJournal journal, ModelTradingController trading)
    {
        if (ollamaClient == null)
            throw new ArgumentNullException(nameof(ollamaClient));

        if (exchange == null)
            throw new ArgumentNullException(nameof(exchange));

        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _journal = journal ?? throw new ArgumentNullException(nameof(journal));
        _trading = trading ?? throw new ArgumentNullException(nameof(trading));
        _trading.Confirm = ConfirmOrderAsync;
        _trading.OrderRecorded += Trading_OrderRecorded;
        _ollamaClient = ollamaClient;

        _marketClient = exchange[ExchangeId.Binance];
        _agent = AiHelperAgent.Create(ollamaClient, _marketClient, new StatusObserver(this), _trading.Desk);

        Microphones = new MicrophoneSelection(() => _settings.Microphone,
            name => _settings.Microphone = name);
        Microphones.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(MicrophoneSelection.IsAvailable)) return;

            OnPropertyChanged(nameof(CanUseMicrophone));
            OnPropertyChanged(nameof(MicrophoneToolTip));
        };

        Speech.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SpeechRecorder.Elapsed) && IsRecording)
                UpdateRecordingStatus();
        };
        Speech.MaxDurationReached += async (_, _) => await StopRecordingAsync().ConfigureAwait(true);

        InitializeComponent();

        ServerStatus.Client = ollamaClient;
    }

    /// <summary>
    /// Indicates that the collections of models are being (re)populated, so
    /// the changes of the selected models are not the choices of the user.
    /// </summary>
    private bool _loadingModels;

    /// <summary>
    /// The visible part of the conversation.
    /// </summary>
    public ObservableCollection<ChatMessageVm> Transcript { get; } = [];

    /// <summary>
    /// Collection of the locally available models that can answer the questions
    /// (see <see cref="AiAgent.IsChatModel"/>).
    /// </summary>
    public ObservableCollection<ModelOptionVm> Models { get; } = [];

    /// <summary>
    /// The thinking levels the user can choose from.
    /// </summary>
    public IReadOnlyList<ThinkingLevel> ThinkingLevels { get; } = Enum.GetValues<ThinkingLevel>();

    /// <summary>
    /// The thinking level the questions are asked with.
    /// </summary>
    public ThinkingLevel SelectedThinkingLevel
    {
        get;
        set
        {
            if (field == value) return;

            field = value;
            OnPropertyChanged();
        }
    } = ThinkingLevel.Medium;

    /// <summary>
    /// The sizes of the context window the user can choose from: those the selected model can handle.
    /// </summary>
    public IReadOnlyList<ContextOption> ContextOptions { get; private set; } = ContextOption.GetFor(0);

    private ContextOption _selectedContext = ContextOption.Find(ContextOption.GetFor(0), ContextOption.DefaultTokens);

    /// <summary>
    /// The size of the context window the questions are asked with. It is remembered for each model.
    /// </summary>
    public ContextOption SelectedContext
    {
        get => _selectedContext;
        set
        {
            if (value == null || _selectedContext == value) return;

            _selectedContext = value;
            OnPropertyChanged();

            if (SelectedModel != null)
                _settings.SetContextWindow(SelectedModel, value.Tokens);

            OnContextChanged();
        }
    }

    /// <summary>
    /// Offers the sizes of the context window the selected model can handle and selects the one it was last used with.
    /// </summary>
    private void UpdateContextOptions()
    {
        ContextOptions = ContextOption.GetFor(Models.FirstOrDefault(x => x.Name == SelectedModel)?.ContextWindow ?? 0);
        _selectedContext = ContextOption.Find(ContextOptions, _settings.GetContextWindow(SelectedModel));
        OnPropertyChanged(nameof(ContextOptions));
        OnPropertyChanged(nameof(SelectedContext));
        OnContextChanged();
    }

    /// <summary>
    /// The ways of trading the user can choose from.
    /// </summary>
    public IReadOnlyList<TradingOptionVm> TradingOptions { get; } = TradingOptionVm.All;

    /// <summary>
    /// Whether the models can trade in their simulated accounts.
    /// </summary>
    public TradingOptionVm SelectedTrading
    {
        get => TradingOptions.FirstOrDefault(x => x.Mode == _settings.Trading.Mode) ?? TradingOptions[0];
        set
        {
            if (value == null || SelectedTrading == value) return;

            _settings.Trading.Mode = value.Mode;
            OnPropertyChanged();

            // Said now rather than after the first question.
            BannerText = value.Mode != TradingMode.Off && _trading.TakeOver() is { } problem
                ? $"The models can't trade now. {problem}" : null;

            // At once, so that "Off" is still off after a crash.
            try
            {
                ApplicationController.Instance.SaveSettings();
            }
            catch (Exception exception)
            {
                BannerText = "The choice applies, but it could not be written to the disk now. It is tried again " +
                             $"when BAnalyzer is closed. {exception.Message}";
            }
        }
    }

    /// <summary>
    /// The orders that wait for the user.
    /// </summary>
    public ObservableCollection<PendingOrder> PendingOrders { get; } = [];

    /// <summary>
    /// The size of the conversation as of the last answer, in tokens; zero if there is none (or it is not known).
    /// </summary>
    private int _contextTokens;

    /// <summary>
    /// How much of the context window the conversation occupies.
    /// </summary>
    public ContextFill ContextFill
    {
        get;
        private set
        {
            if (field == value) return;

            field = value;
            OnPropertyChanged();
        }
    } = new(0, null, false);

    /// <summary>
    /// How fast the last answer was generated ("null" until known).
    /// </summary>
    public string SpeedText
    {
        get;
        private set
        {
            if (field == value) return;

            field = value;
            OnPropertyChanged();
        }
    }

    /// <summary>
    /// Collection of the locally available models that can convert speech
    /// into text (see <see cref="AiAgent.IsVoiceModel"/>), headed by the
    /// "none" option that switches the voice input off.
    /// </summary>
    public ObservableCollection<ModelOptionVm> VoiceModels { get; } = [];

    /// <summary>
    /// Indicates that there is at least one voice model to choose from.
    /// </summary>
    public bool HasVoiceModels => VoiceModels.Any(x => !x.IsNone);

    /// <summary>
    /// The model the questions asked by voice are transcribed with.
    /// </summary>
    public ModelOptionVm SelectedVoiceModel
    {
        get;
        set
        {
            if (field == value) return;

            field = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasVoiceModelSelected));
            OnPropertyChanged(nameof(ActiveVoiceModel));

            if (!_loadingModels && value != null)
                _settings.VoiceModel = value.IsNone ? string.Empty : value.Name;
        }
    }

    /// <summary>
    /// Indicates that the voice input is switched on.
    /// </summary>
    public bool HasVoiceModelSelected => SelectedVoiceModel is { IsNone: false };

    /// <summary>
    /// Name of the model the questions asked by voice are transcribed with
    /// ("null" if the voice input is switched off).
    /// </summary>
    public string ActiveVoiceModel => HasVoiceModelSelected ? SelectedVoiceModel.Name : null;

    /// <summary>
    /// The choice of the device the questions asked by voice are recorded with.
    /// </summary>
    public MicrophoneSelection Microphones { get; }

    /// <summary>
    /// Records the questions asked by voice.
    /// </summary>
    public SpeechRecorder Speech { get; } = new();

    /// <summary>
    /// The model the conversation is run with.
    /// </summary>
    public string SelectedModel
    {
        get;
        set
        {
            if (field == value) return;

            field = value;
            OnPropertyChanged();

            if (!_loadingModels && value != null)
                _settings.ChatModel = value;

            _settings.TakeOverContextWindow(value);
            UpdateContextOptions();
        }
    }

    /// <summary>
    /// Description of the operation that is currently in progress.
    /// </summary>
    public string StatusText
    {
        get;
        private set
        {
            if (field == value) return;

            field = value;
            OnPropertyChanged();
        }
    }

    /// <summary>
    /// Text of the warning banner.
    /// </summary>
    public string BannerText
    {
        get;
        private set
        {
            if (field == value) return;

            field = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasBanner));
        }
    }

    /// <summary>
    /// Indicates that the warning banner should be shown.
    /// </summary>
    public bool HasBanner => !string.IsNullOrEmpty(BannerText);

    /// <summary>
    /// Indicates that a request is in progress but nothing has been received yet,
    /// so that an "indeterminate" progress indication is the only thing that can
    /// be shown. As soon as the answer starts arriving it becomes its own
    /// progress indication and the indicator is not needed anymore.
    /// </summary>
    public bool IsBusy => Status is AiHelperStatus.Checking or AiHelperStatus.Busy or AiHelperStatus.Transcribing;

    /// <summary>
    /// Indicates that the microphone is being recorded.
    /// </summary>
    public bool IsRecording => Status == AiHelperStatus.Recording;

    /// <summary>
    /// Indicates that the status panel (the description of the operation in
    /// progress) should be shown.
    /// </summary>
    public bool HasStatusPanel => IsBusy || IsRecording;

    /// <summary>
    /// Indicates that the microphone button can be used (it stays enabled
    /// while recording, so that it does not lose the mouse capture).
    /// </summary>
    public bool CanUseMicrophone => Microphones.IsAvailable &&
                                    Status is AiHelperStatus.Ready or AiHelperStatus.Recording;

    /// <summary>
    /// Tool tip of the microphone button.
    /// </summary>
    public string MicrophoneToolTip => Microphones.IsAvailable
        ? "Hold (or hold the space bar) and speak; release to convert the speech into text"
        : "No microphone has been found";

    /// <summary>
    /// Indicates that the user can type and send messages.
    /// </summary>
    public bool CanInteract => Status == AiHelperStatus.Ready;

    /// <summary>
    /// Indicates that the "retry" button should be shown.
    /// </summary>
    public bool CanRetry => Status is AiHelperStatus.Unavailable or AiHelperStatus.NoModels;

    /// <summary>
    /// Indicates that there is a request that can be terminated.
    /// </summary>
    public bool CanTerminate => Status is AiHelperStatus.Busy or AiHelperStatus.Streaming or AiHelperStatus.Transcribing;

    /// <summary>
    /// Current state of the window.
    /// </summary>
    private AiHelperStatus Status
    {
        get;
        set
        {
            if (field == value) return;

            field = value;
            OnPropertyChanged(nameof(IsBusy));
            OnPropertyChanged(nameof(CanInteract));
            OnPropertyChanged(nameof(CanRetry));
            OnPropertyChanged(nameof(CanTerminate));
            OnPropertyChanged(nameof(IsRecording));
            OnPropertyChanged(nameof(HasStatusPanel));
            OnPropertyChanged(nameof(CanUseMicrophone));

            // The regular run of outlooks makes way while the user waits for an answer.
            OutlookController.Instance.IsHelperBusy = value is AiHelperStatus.Busy or AiHelperStatus.Streaming
                or AiHelperStatus.Transcribing;

            // Whatever has just happened could have changed what the server has loaded.
            _ = ServerStatus?.RefreshAsync();
        }
    } = AiHelperStatus.Checking;

    private bool _initialized;

    /// <summary>
    /// Loaded event handler.
    /// </summary>
    private async void AiHelperWindow_OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_initialized) return;

        _initialized = true;

        // A journal that could not be read has been set aside; said once, after the window is up.
        if (VerdictJournalController.TakeLoadWarning() is { } warning)
            _ = Dispatcher.BeginInvoke(() => MessageBox.Show(this, warning, "AI Helper", MessageBoxButton.OK,
                MessageBoxImage.Warning));

        await ConnectAsync().ConfigureAwait(true);
    }

    /// <summary>
    /// Looks the Ollama service up and retrieves the collection of the available models.
    /// </summary>
    private async Task ConnectAsync()
    {
        Status = AiHelperStatus.Checking;
        BannerText = null;

        var result = await _agent.ConnectAsync(CancellationToken.None).ConfigureAwait(true);

        _loadingModels = true;

        try
        {
            PopulateModels(result);
        }
        finally
        {
            _loadingModels = false;
        }
    }

    /// <summary>
    /// Fills the collections of models in with the given ones and selects
    /// the models chosen last time (if they are still available).
    /// </summary>
    private void PopulateModels(AiModelCatalog result)
    {
        Models.Clear();
        VoiceModels.Clear();
        SelectedVoiceModel = null;
        OnPropertyChanged(nameof(HasVoiceModels));

        if (!result.Available)
        {
            Status = AiHelperStatus.Unavailable;
            BannerText = "Ollama service is not available. Please make sure that Ollama is installed " +
                         "and running (see https://ollama.com) in order to use the AI Helper." +
                         Environment.NewLine + result.Error;
            return;
        }

        if (result.ChatModels.Count == 0)
        {
            Status = AiHelperStatus.NoModels;
            BannerText = "No suitable models are available locally. The AI Helper needs a model " +
                         "capable of both calling tools and thinking; install one first, for example " +
                         "by running \"ollama pull qwen3\" in a terminal.";
            return;
        }

        foreach (var model in result.ChatModels)
            Models.Add(new ModelOptionVm(model));

        var none = ModelOptionVm.CreateNone();
        VoiceModels.Add(none);

        foreach (var model in result.VoiceModels)
            VoiceModels.Add(new ModelOptionVm(model));

        // An empty name stands for the voice input switched off by the user.
        var savedVoiceModel = _settings.VoiceModel;
        SelectedVoiceModel = (savedVoiceModel == string.Empty ? none :
                                 VoiceModels.FirstOrDefault(x => !x.IsNone && x.Name == savedVoiceModel)) ??
                             VoiceModels.FirstOrDefault(x => !x.IsNone) ?? none;
        OnPropertyChanged(nameof(HasVoiceModels));
        Microphones.Refresh();

        SelectedModel = Models.FirstOrDefault(x => x.Name == _settings.ChatModel)?.Name ??
                        Models[0].Name;
        Status = AiHelperStatus.Ready;
        StatusText = null;
    }

    /// <summary>
    /// Refreshes the list of the recording devices (they could have been plugged in or out).
    /// </summary>
    private void MicrophoneSelector_OnDropDownOpened(object sender, EventArgs e) => Microphones.Refresh();

    /// <summary>
    /// Handles the "click" event of the "retry" button.
    /// </summary>
    private async void Retry_OnClick(object sender, RoutedEventArgs e) =>
        await ConnectAsync().ConfigureAwait(true);

    /// <summary>
    /// Handles the "click" event of the "send" button.
    /// </summary>
    private async void Send_OnClick(object sender, RoutedEventArgs e) =>
        await SendAsync().ConfigureAwait(true);

    /// <summary>
    /// Sends message with "enter" and inserts a new line with "shift + enter".
    /// </summary>
    private async void InputBox_OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || (Keyboard.Modifiers & ModifierKeys.Shift) != 0)
            return;

        e.Handled = true;
        await SendAsync().ConfigureAwait(true);
    }

    /// <summary>
    /// Runs a single turn of the conversation.
    /// </summary>
    private async Task SendAsync()
    {
        if (Status != AiHelperStatus.Ready) return;

        var text = InputBox.Text?.Trim();

        if (string.IsNullOrEmpty(text)) return;

        InputBox.Clear();
        BannerText = null;
        Status = AiHelperStatus.Busy;

        var model = SelectedModel;
        var options = new ChatRequestOptions(SelectedThinkingLevel,
            SelectedContext.Tokens > 0 ? SelectedContext.Tokens : null);

        AiTurnResult result = null;
        var previousFill = ContextFill;

        try
        {
            var request = new ChatMessageVm("You", text, isRequest: true);
            AddToTranscript(request);

            var response = new ChatMessageVm(model, string.Empty, isRequest: false,
                model, text, DateTime.Now);

            var observer = new TranscriptObserver(this, response, model);

            if (_trading.BeginAnswer(model, text) is { } problem)
                BannerText = $"The model can't trade in this answer. {problem}";

            _currentResponse = response;
            result = await _agent.SendAsync(model, text, options, observer).ConfigureAwait(true);
            observer.Flush();

            if (result.ToolsUnavailable)
            {
                // Nothing has been asked of the model, so the message goes back
                // to the input box for the user to re-send once the market data
                // can be served again.
                RemoveFromTranscript(request);
                RestoreInput(text);

                AddToTranscript("Error", "No market data tools are available for this " +
                                         "conversation, so the question was not asked.",
                    isRequest: false);

                return;
            }

            if (!result.Success)
            {
                if (result.Cancelled)
                {
                    // Whatever has been generated so far is kept visible, but the
                    // conversation proceeds as if the turn never happened.
                    if (Transcript.Contains(response))
                        response.AppendContent(Environment.NewLine + "[terminated by the user]");
                    else
                        AddToTranscript("Terminated", "The request was terminated by the user.",
                            isRequest: false);

                    // Give the user a chance to edit and re-send the message.
                    RestoreInput(text);
                }
                else
                {
                    // What was traded stays traded, so it stays visible as well.
                    if (!response.HasOrders)
                        RemoveFromTranscript(response);

                    // The reasons are many (the service is down, the model has
                    // refused the request, the context is full), so the
                    // message is shown as it is rather than blamed on the connection.
                    AddToTranscript("Error", "The question could not be answered. " +
                                             $"{result.Error ?? "The model returned an empty answer."}" +
                                             (result.Error == ChatTurnRunner.CutOffError
                                                 ? $" {ContextFill.Remedy}" : string.Empty),
                        isRequest: false);
                }
            }

            // The answer is not going to change anymore, so whatever has been
            // collected (including a partial answer of a terminated request)
            // can now be displayed as a formatted "markdown". The outlooks of
            // a complete answer are shown in words below it.
            response.Complete(result.Success ? result.Verdicts : null);
        }
        finally
        {
            // Not in the banner, which another warning could take away.
            if (_trading.EndAnswer() is { } problem)
                AddToTranscript("Error", $"{problem} It is tried again after the next answer and when BAnalyzer is " +
                                         "closed.", isRequest: false);

            // A turn that did not work out is rolled back, so its figures
            // describe a conversation that does not exist. One that has
            // reported nothing leaves the previous figures in place as well.
            if (result is { Success: true, Usage: { } usage })
                ShowUsage(usage);
            else
                ContextFill = previousFill;

            _currentResponse = null;
            StatusText = null;
            Status = AiHelperStatus.Ready;
        }

        if (result is not { Success: true })
            return;

        // Taken now, because the user can choose another model while the outlooks are being recorded.
        var remedy = ContextFill.Remedy;

        // Both are done once the window is usable again: the outlooks are recorded
        // with prices that are asked of the exchange, the check asks the service
        // a question of its own, and the user must not be kept waiting for either.
        await RecordOutlooksAsync(model, text, result.Verdicts).ConfigureAwait(true);
        await WarnAboutTheAnswerAsync(model, options.ContextWindow, result.Usage, remedy).ConfigureAwait(true);
    }

    /// <summary>
    /// Records what the given answer says of an outlook in the journal of outlooks.
    /// </summary>
    /// <param name="model">The model that gave the answer.</param>
    /// <param name="question">The question it was given to.</param>
    /// <param name="verdicts">The verdict lines of the answer, or "null".</param>
    private async Task RecordOutlooksAsync(string model, string question, VerdictReading verdicts)
    {
        if (verdicts == null || verdicts.Lines.Count == 0)
            return;

        var madeUtc = DateTime.UtcNow;

        try
        {
            await Task.Run(() => VerdictScorer.RecordAsync(_journal, _marketClient, model, madeUtc, question,
                verdicts)).ConfigureAwait(true);
        }
        catch (Exception e)
        {
            AddToTranscript("Error", "The outlook could not be saved to the journal of outlooks (see " +
                                     $"\"Track record\"): {e.Message}", isRequest: false);
        }
    }

    /// <summary>
    /// How long an order can't be answered after it has appeared. It can follow another one at the same place, and a
    /// double click on that one must not confirm it unread.
    /// </summary>
    private static readonly TimeSpan OrderReadingTime = TimeSpan.FromSeconds(1);

    /// <summary>
    /// Shows the given order to the user and waits for the answer.
    /// </summary>
    private async Task<bool> ConfirmOrderAsync(OrderProposal proposal, CancellationToken ct)
    {
        var order = new PendingOrder(proposal, DateTime.Now + TradingDesk.DefaultConfirmationTimeout);
        PendingOrders.Add(order);
        _ = order.EnableAsync(OrderReadingTime);
        StatusText = "The model wants to trade in its simulated account and waits for your answer.";

        try
        {
            return await order.WaitAsync(ct).ConfigureAwait(true);
        }
        finally
        {
            PendingOrders.Remove(order);

            if (!ct.IsCancellationRequested)
                StatusText = "Dealing with the order...";
        }
    }

    /// <summary>
    /// Handles the "click" event of the button that confirms an order.
    /// </summary>
    private void ExecuteOrder_OnClick(object sender, RoutedEventArgs e) =>
        ((sender as FrameworkElement)?.DataContext as PendingOrder)?.Answer(true);

    /// <summary>
    /// Handles the "click" event of the button that declines an order.
    /// </summary>
    private void DeclineOrder_OnClick(object sender, RoutedEventArgs e) =>
        ((sender as FrameworkElement)?.DataContext as PendingOrder)?.Answer(false);

    /// <summary>
    /// Shows what has become of an order: in the words of the program, because the model can be wrong about it.
    /// </summary>
    private void Trading_OrderRecorded(object sender, ModelAccountEvent e)
    {
        if (_currentResponse == null) return;

        _currentResponse.AddOrder(e);
        AddToTranscript(_currentResponse);
        ScrollIfPinned();
    }

    /// <summary>
    /// Shows the limits of the simulated trading.
    /// </summary>
    private void TradingRules_OnClick(object sender, RoutedEventArgs e) =>
        new TradingRulesWindow(_settings.Trading) { Owner = this }.ShowDialog();

    /// <summary>
    /// Runs the regular run of outlooks, whose progress the window shows.
    /// </summary>
    public OutlookController RegularOutlooks => OutlookController.Instance;

    /// <summary>
    /// Shows the choices for the regular run of outlooks.
    /// </summary>
    private void RegularOutlooks_OnClick(object sender, RoutedEventArgs e) =>
        new OutlookRunWindow(_ollamaClient, _marketClient, _settings) { Owner = this }.ShowDialog();

    /// <summary>
    /// Shows what the outlooks of the models have been worth so far.
    /// </summary>
    private void TrackRecord_OnClick(object sender, RoutedEventArgs e) =>
        new TrackRecordWindow(_journal, _marketClient) { Owner = this }.ShowDialog();

    /// <summary>
    /// Displays how much of the context window the conversation with the given cost occupies, and how fast its
    /// last answer was generated.
    /// </summary>
    private void ShowUsage(ChatTurnUsage usage)
    {
        _contextTokens = usage.ContextTokens;
        ShowContextFill(usage.ContextTokens, usage.ContextWindow, usage.DataLimit);
        SpeedText = usage.TokensPerSecond > 0 ? $" · last answer: {usage.TokensPerSecond:0} tokens/s" : null;
    }

    /// <summary>
    /// Displays how much of a context window of the given size the given number of tokens occupies.
    /// </summary>
    private void ShowContextFill(int usedTokens, int? window, DataLimit dataLimit) => ContextFill =
        ContextFill.Create(usedTokens, window, ContextOptions, dataLimit);

    /// <summary>
    /// Displays how much the conversation occupies of the context window that has just been chosen. Whether all
    /// the data fits into it shows with the next answer.
    /// </summary>
    private void OnContextChanged() => ShowContextFill(_contextTokens,
        SelectedContext.Tokens > 0 ? SelectedContext.Tokens : null, DataLimit.None);

    /// <summary>
    /// The share of a model that has to reside in the video memory for the
    /// model to be considered as running on the graphics card as a whole.
    /// </summary>
    private const double FullGpuShare = 0.98;

    /// <summary>
    /// Tells the user what is wrong with the way the answer has been
    /// produced (if anything), and what can be done about it.
    /// </summary>
    /// <param name="model">The model that gave the answer.</param>
    /// <param name="contextWindow">The size of the context window that was asked for, or "null".</param>
    /// <param name="usage">What the answer has cost, or "null".</param>
    /// <param name="remedy">What makes room in the context.</param>
    private async Task WarnAboutTheAnswerAsync(string model, int? contextWindow, ChatTurnUsage usage, string remedy)
    {
        if (usage is { CutOff: true })
        {
            BannerText = "The answer was cut off, because the model has reached the limit of its context. " + remedy;
            return;
        }

        // The warning below is given once per combination of a model and a
        // context: repeating it after every answer would only be a nuisance,
        // above all when a smaller context is not going to help.
        var combination = (model, contextWindow);

        if (_gpuWarningsGiven.Contains(combination)) return;

        // A model that does not fit into the video memory is partly run by
        // the CPU, which is several times slower. The usual reason is a
        // context window that is too large, so that is what gets suggested.
        var running = await _ollamaClient.GetRunningModelsAsync(CancellationToken.None).ConfigureAwait(true);
        var loaded = running.Models?.FirstOrDefault(x => x.Name == model);

        // A model that is not on the graphics card at all runs on a machine
        // without one (or without a usable one), which no setting can change.
        if (loaded is not { Size: > 0, SizeVram: > 0 } || loaded.SizeVram >= loaded.Size * FullGpuShare)
            return;

        // Another request could have been sent (and its banner shown) in the meantime.
        if (HasBanner || Status != AiHelperStatus.Ready) return;

        _gpuWarningsGiven.Add(combination);

        BannerText = $"\"{model}\" runs only {100.0 * loaded.SizeVram / loaded.Size:0}% on the graphics card, " +
                     "which makes it slow. Choose a smaller context (or a smaller model) to make it fit.";
    }

    /// <summary>
    /// The combinations of a model and a context window the user has been
    /// warned about (see <see cref="WarnAboutTheAnswerAsync"/>).
    /// </summary>
    private readonly HashSet<(string Model, int? ContextWindow)> _gpuWarningsGiven = [];

    /// <summary>
    /// Puts the activities reported by <see cref="AiAgent"/> into words and
    /// displays them as <see cref="StatusText"/>.
    /// </summary>
    /// <remarks>
    /// The agent, being unaware of the user interface, reports from whatever
    /// thread the operation happens to be running on, so the update is
    /// marshalled here.
    /// </remarks>
    private sealed class StatusObserver(AiHelperWindow window) : IAiAgentObserver
    {
        /// <inheritdoc/>
        public void OnActivityChanged(AiAgentActivity activity, string model)
        {
            var text = activity switch
            {
                AiAgentActivity.Connecting => "Looking for the Ollama service...",
                AiAgentActivity.CheckingModelCapabilities => "Checking the capabilities of the model...",
                AiAgentActivity.WaitingForModel =>
                    $"Waiting for \"{model}\"... this may take a while for large models.",
                AiAgentActivity.Transcribing => $"Converting the speech into text with \"{model}\"...",
                _ => null
            };

            if (window.Dispatcher.CheckAccess()) window.StatusText = text;
            else window.Dispatcher.Invoke(() => window.StatusText = text);
        }
    }

    /// <summary>
    /// Displays the progress of a conversation turn in the transcript.
    /// </summary>
    /// <remarks>
    /// The turn is run by <see cref="ChatTurnRunner"/>, which is deliberately
    /// unaware of the user interface and therefore reports on whatever thread
    /// happens to be carrying the response. Marshalling is consequently the
    /// job of this class: every callback is routed through <see cref="Dispatch"/>.
    /// The text arrives in tiny portions and each change of it makes the whole
    /// answer be laid out anew, so the portions are collected and displayed
    /// together, once per <see cref="RefreshPeriod"/>.
    /// </remarks>
    private sealed class TranscriptObserver(AiHelperWindow window, ChatMessageVm response, string model)
        : IChatTurnObserver
    {
        /// <summary>
        /// Time between two updates of the displayed text.
        /// </summary>
        private static readonly TimeSpan RefreshPeriod = TimeSpan.FromMilliseconds(100);

        /// <summary>
        /// The "reasoning" and the answer that are not displayed yet.
        /// </summary>
        private readonly StringBuilder _pendingThinking = new(), _pendingContent = new();

        /// <summary>
        /// Displays the collected text; runs only while the text keeps arriving.
        /// </summary>
        private DispatcherTimer _timer;

        /// <summary>
        /// Executes the given <paramref name="action"/> on the thread of the
        /// user interface.
        /// </summary>
        /// <remarks>
        /// The call is synchronous, so that the portions of the answer reach
        /// the transcript in the order they were produced. It can't deadlock:
        /// the thread being waited for is the one running the turn, which the
        /// interface does not block on.
        /// </remarks>
        private void Dispatch(Action action)
        {
            if (window.Dispatcher.CheckAccess()) action();
            else window.Dispatcher.Invoke(action);
        }

        /// <summary>
        /// Makes sure the item being filled in is visible and that the window
        /// reflects the fact that the answer is on its way.
        /// </summary>
        private void BeginStreaming()
        {
            if (window.Status != AiHelperStatus.Streaming)
            {
                // The very first portion has arrived: from now on the answer
                // itself shows that the work is in progress.
                window.Status = AiHelperStatus.Streaming;
                window.StatusText = null;
            }

            // The item is reused across the iterations of the tool loop, so
            // whether it has to be added is a question about the transcript
            // rather than about the status (which goes back to "busy" while
            // the data requested by the model is being retrieved).
            window.AddToTranscript(response);
        }

        /// <summary>
        /// Adds the given text to the given collected one, which is displayed
        /// at once if nothing has been displayed recently.
        /// </summary>
        private void Collect(StringBuilder pending, string text)
        {
            BeginStreaming();
            pending.Append(text);

            if (_timer is { IsEnabled: true }) return;

            Flush();
            _timer ??= new DispatcherTimer(RefreshPeriod, DispatcherPriority.Background, Timer_OnTick,
                window.Dispatcher);
            _timer.Start();
        }

        /// <summary>
        /// Displays the text collected since the previous call or stops the timer if there is none.
        /// </summary>
        private void Timer_OnTick(object sender, EventArgs e)
        {
            if (_pendingThinking.Length == 0 && _pendingContent.Length == 0)
                _timer.Stop();
            else
                Flush();
        }

        /// <summary>
        /// Displays the collected text. Has to be called on the thread of the user
        /// interface before anything else is done with the item being filled in.
        /// </summary>
        public void Flush()
        {
            if (_pendingThinking.Length > 0)
            {
                // Keep the reasoning unfolded while it is being produced.
                response.IsReasoningExpanded = true;
                response.AppendThinking(_pendingThinking.ToString());
                _pendingThinking.Clear();
            }

            if (_pendingContent.Length > 0)
            {
                // The answer has started, so the reasoning is no longer the
                // center of attention and can be folded away.
                response.IsReasoningExpanded = false;
                response.AppendContent(_pendingContent.ToString());
                _pendingContent.Clear();
            }

            window.ScrollIfPinned();
        }

        /// <inheritdoc/>
        public void OnThinking(string text) => Dispatch(() =>
        {
            // The answer collected before has to be displayed before the reasoning that follows it.
            if (_pendingContent.Length > 0) Flush();

            Collect(_pendingThinking, text);
        });

        /// <inheritdoc/>
        public void OnContent(string text) => Dispatch(() => Collect(_pendingContent, text));

        /// <inheritdoc/>
        public void OnThinkingBreak() => Dispatch(() =>
        {
            Flush();
            response.BreakThinking();
        });

        /// <summary>
        /// The number of orders that were dealt with before the current request.
        /// </summary>
        private int _ordersBefore;

        /// <inheritdoc/>
        public void OnToolCallStarted() => Dispatch(() =>
        {
            Flush();
            _ordersBefore = response.Orders.Count;
            window.Status = AiHelperStatus.Busy;
            window.StatusText = "Retrieving the market data requested by the model...";
        });

        /// <inheritdoc/>
        public void OnToolCallCompleted(string tool, string summary, bool success) => Dispatch(() =>
        {
            // An order has a line of its own that says more.
            if (response.Orders.Count == _ordersBefore)
                response.AddToolCall(tool, summary, success);

            window.ScrollIfPinned();

            window.StatusText = $"Waiting for \"{model}\"...";
        });

        /// <inheritdoc/>
        public void OnUsageChanged(ChatTurnUsage usage) => Dispatch(() =>
            window.ShowContextFill(usage.ContextTokens, usage.ContextWindow, usage.DataLimit));
    }

    /// <summary>
    /// Handles the "click-event" of the "terminate" button.
    /// </summary>
    private void Terminate_OnClick(object sender, RoutedEventArgs e)
    {
        StatusText = "Terminating...";
        _agent.Cancel();
    }

    /// <summary>
    /// Handles the "click-event" of the "clear" button.
    /// </summary>
    /// <remarks>
    /// The conversation retains everything the model has ever requested, which
    /// is what makes the follow-up questions work but also makes it grow without
    /// bound. This is the only way to reclaim the context, so it is deliberately
    /// a full reset rather than a partial cleanup.
    /// </remarks>
    private void ClearContext_OnClick(object sender, RoutedEventArgs e)
    {
        if (Status is AiHelperStatus.Busy or AiHelperStatus.Streaming
            or AiHelperStatus.Recording or AiHelperStatus.Transcribing) return;

        if (Transcript.Count == 0) return;

        if (MessageBox.Show(this, "Clear the conversation and everything the model remembers of it?",
                "AI Helper", MessageBoxButton.OKCancel, MessageBoxImage.Question,
                MessageBoxResult.Cancel) != MessageBoxResult.OK) return;

        Transcript.Clear();

        _agent.ClearHistory();
        _contextTokens = 0;
        SpeedText = null;
        OnContextChanged();

        OnPropertyChanged(nameof(HasTranscript));
    }

    /// <summary>
    /// Indicates that there is something to clear.
    /// </summary>
    public bool HasTranscript => Transcript.Count > 0;

    /// <summary>
    /// Appends an item to the visible transcript and scrolls to it.
    /// </summary>
    private void AddToTranscript(string title, string content, bool isRequest) =>
        AddToTranscript(new ChatMessageVm(title, content, isRequest));

    /// <summary>
    /// Appends the given item to the visible transcript and scrolls to it.
    /// </summary>
    private void AddToTranscript(ChatMessageVm item)
    {
        if (Transcript.Contains(item))
            return;

        Transcript.Add(item);
        OnPropertyChanged(nameof(HasTranscript));
        TranscriptScroll.ScrollToEnd();
    }

    /// <summary>
    /// Removes the given item from the visible transcript, if it is there.
    /// </summary>
    private void RemoveFromTranscript(ChatMessageVm item)
    {
        if (!Transcript.Remove(item)) return;

        OnPropertyChanged(nameof(HasTranscript));
    }

    /// <summary>
    /// Puts the given message back into the input box, so that the user can
    /// edit and re-send it.
    /// </summary>
    private void RestoreInput(string text)
    {
        InputBox.Text = text;
        InputBox.CaretIndex = text.Length;
    }

    /// <summary>
    /// Scrolls the transcript to its end, but only if it is already scrolled
    /// there: doing it unconditionally would fight the user who has scrolled
    /// back to read something while the answer is still being generated.
    /// </summary>
    private void ScrollIfPinned()
    {
        const double tolerance = 2.0;

        if (TranscriptScroll.VerticalOffset >=
            TranscriptScroll.ScrollableHeight - tolerance)
            TranscriptScroll.ScrollToEnd();
    }

    /// <summary>
    /// Copies the corresponding model response to the clipboard.
    /// </summary>
    /// <remarks>
    /// The "markdown" source is copied rather than the rendered text, so that
    /// the formatting survives being pasted into any tool that understands it.
    /// </remarks>
    private void CopyResponse_OnClick(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: ChatMessageVm response })
            return;

        if (string.IsNullOrEmpty(response.Content)) return;

        try
        {
            Clipboard.SetText(response.Content.TrimEnd() + Environment.NewLine + Environment.NewLine +
                              ChatMessageVm.DisclaimerText);
        }
        catch (Exception exception)
        {
            // The clipboard can be locked by another application.
            MessageBox.Show(this, $"Failed to copy the response: {exception.Message}",
                "BAnalyzer", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    /// <summary>
    /// Saves the corresponding model response to a text file.
    /// </summary>
    private void SaveResponse_OnClick(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: ChatMessageVm response })
            return;

        var dialog = new SaveFileDialog
        {
            Filter = "Text files (*.txt)|*.txt|All files (*.*)|*.*",
            DefaultExt = ".txt",
            FileName = BuildFileName(response)
        };

        if (dialog.ShowDialog(this) != true)
            return;

        try
        {
            File.WriteAllText(dialog.FileName, BuildFileContent(response));
        }
        catch (Exception exception)
        {
            MessageBox.Show(this, $"Failed to save the response: {exception.Message}",
                "BAnalyzer", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    /// <summary>
    /// Returns a default name of the file to save the given <paramref name="response"/> to.
    /// </summary>
    private static string BuildFileName(ChatMessageVm response)
    {
        var model = new string(response.Model
            .Select(x => char.IsLetterOrDigit(x) ? x : '_').ToArray());

        return $"BAnalyzer_{model}_{response.TimeStamp:yyyyMMdd_HHmmss}.txt";
    }

    /// <summary>
    /// Returns the text to be written to the file for the given <paramref name="response"/>.
    /// </summary>
    private static string BuildFileContent(ChatMessageVm response)
    {
        var builder = new StringBuilder();

        builder.AppendLine("BAnalyzer AI Helper response");
        builder.AppendLine($"Model: {response.Model}");
        builder.AppendLine($"Saved: {response.TimeStamp:yyyy-MM-dd HH:mm:ss}");
        builder.AppendLine("Question:");
        builder.AppendLine(response.Question);
        builder.AppendLine(new string('-', 60));
        builder.AppendLine(response.Content);

        if (response.HasOrders)
        {
            builder.AppendLine(new string('-', 60));

            foreach (var order in response.Orders)
                builder.AppendLine(order.Reason != null ? $"{order.Text} {order.Reason}" : order.Text);
        }

        builder.AppendLine(new string('-', 60));
        builder.AppendLine(ChatMessageVm.DisclaimerText);

        return builder.ToString();
    }

    /// <inheritdoc/>
    protected override void CloseByUser()
    {
        // A recording nobody is going to release the button of is abandoned,
        // and so is the transcription of one.
        if (Status == AiHelperStatus.Recording)
            _ = StopRecordingAsync(discard: true);
        else if (Status == AiHelperStatus.Transcribing)
        {
            _discardTranscription = true;
            _agent.Cancel();
        }

        base.CloseByUser();
    }

    /// <summary>
    /// Indicates that the outcome of the recording being stopped or transcribed is to be thrown away.
    /// </summary>
    private bool _discardTranscription;

    /// <summary>
    /// Starts recording the question asked by voice.
    /// </summary>
    private void StartRecording()
    {
        if (Status != AiHelperStatus.Ready || !HasVoiceModelSelected ||
            Microphones.RefreshIfChanged() is not { } microphone)
            return;

        try
        {
            Speech.Start(microphone.Number);
        }
        catch (MmException)
        {
            BannerText = "The microphone could not be opened. Make sure that it is connected and that " +
                         "desktop applications are allowed to access it (Windows Settings > " +
                         "Privacy & security > Microphone).";
            return;
        }
        catch (Exception exception)
        {
            BannerText = $"Failed to start the recording: {exception.Message}";
            return;
        }

        BannerText = null;
        Status = AiHelperStatus.Recording;
        UpdateRecordingStatus();
    }

    /// <summary>
    /// Displays the duration of the ongoing recording.
    /// </summary>
    private void UpdateRecordingStatus() =>
        StatusText = $"Recording... {(int)Speech.Elapsed.TotalSeconds} s " +
                     $"(up to {(int)SpeechRecorder.MaxDuration.TotalSeconds} s) - " +
                     "release the button to convert the speech into text.";

    /// <summary>
    /// Stops the ongoing recording (if any), converts it into text and puts
    /// the text into the input box for the user to review and send.
    /// </summary>
    /// <param name="discard">Indicates that the recording is to be thrown away.</param>
    /// <remarks>
    /// Can be called several times for the same recording (for example, by
    /// both the "button up" and the "duration limit" events): only the first
    /// call does anything.
    /// </remarks>
    private async Task StopRecordingAsync(bool discard = false)
    {
        if (Status != AiHelperStatus.Recording) return;

        // Switching the status first is what makes the repeated calls harmless.
        Status = AiHelperStatus.Transcribing;
        StatusText = "Finishing the recording...";
        _discardTranscription = discard;

        try
        {
            var recording = await Speech.StopAsync(discard).ConfigureAwait(true);

            // The window could have been closed in the meantime.
            if (_discardTranscription) return;

            BannerText = recording.Outcome switch
            {
                SpeechRecordingOutcome.Failed => $"Failed to record the microphone: {recording.Error}",
                SpeechRecordingOutcome.TooShort =>
                    "The recording is too short. Hold the microphone button down while speaking.",
                SpeechRecordingOutcome.Silent =>
                    $"Nothing but silence has been recorded from \"{Microphones.Selected?.Name}\". " +
                    "Make sure that it is the microphone you are speaking into (choose another one " +
                    "otherwise) and that it is not muted.",
                _ => null
            };

            if (recording.Outcome != SpeechRecordingOutcome.Recorded) return;

            var result = await _agent.TranscribeAsync(ActiveVoiceModel, recording.Audio).ConfigureAwait(true);

            if (result.Cancelled || _discardTranscription) return;

            if (!result.Success)
                BannerText = $"Failed to convert the speech into text: {result.Error}";
            else if (string.IsNullOrWhiteSpace(result.Text))
                BannerText = "No speech has been recognized. Please try again.";
            else
                InsertIntoInput(result.Text);
        }
        finally
        {
            StatusText = null;
            Status = AiHelperStatus.Ready;

            // The input box gets enabled together with the "ready" status, and
            // only then it can take the focus.
            if (IsVisible)
                InputBox.Focus();
        }
    }

    /// <summary>
    /// Inserts the given text at the caret of the input box, separating it
    /// with spaces from the text around it (if there is any).
    /// </summary>
    private void InsertIntoInput(string text)
    {
        var current = InputBox.Text ?? string.Empty;
        var caret = Math.Clamp(InputBox.CaretIndex, 0, current.Length);

        var prefix = caret > 0 && !char.IsWhiteSpace(current[caret - 1]) ? " " : string.Empty;
        var suffix = caret < current.Length && !char.IsWhiteSpace(current[caret]) ? " " : string.Empty;

        InputBox.Text = current.Insert(caret, prefix + text + suffix);
        InputBox.CaretIndex = caret + prefix.Length + text.Length;
    }

    /// <summary>
    /// Starts the recording when the microphone button is pressed.
    /// </summary>
    private void Mic_OnTalkStarted(object sender, EventArgs e) => StartRecording();

    /// <summary>
    /// Stops the recording when the microphone button is released.
    /// </summary>
    private async void Mic_OnTalkEnded(object sender, EventArgs e) =>
        await StopRecordingAsync().ConfigureAwait(true);

    /// <inheritdoc/>
    protected override void OnClosed(EventArgs e)
    {
        Speech.Dispose();
        Microphones.Dispose();
        OutlookController.Instance.IsHelperBusy = false;
        _agent.Cancel();
        _trading.Confirm = null;
        _trading.OrderRecorded -= Trading_OrderRecorded;
        base.OnClosed(e);
    }

    /// <inheritdoc/>
    public event PropertyChangedEventHandler PropertyChanged;

    /// <summary>
    /// Property changed notification.
    /// </summary>
    private void OnPropertyChanged([CallerMemberName] string propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
