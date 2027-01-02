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

using System.IO;
using System.Windows.Threading;
using BAnalyzer.Controls;
using BAnalyzer.DataStructures;
using BAnalyzer.Utils;
using BAnalyzerCore.Clients;
using BAnalyzerCore.Ollama;

namespace BAnalyzer.Controllers;

/// <summary>
/// Runs the regular run of outlooks (see <see cref="OutlookRunner"/>): on demand, and once a day while the
/// application is open if the user has switched that on. Also has all the recorded outlooks scored when their
/// time has passed. All members are used on the thread of the user interface.
/// </summary>
/// <remarks>
/// The journal belongs to the folder of the application. If the application is started twice from the same
/// folder, only one of the two may do the run, or every question would be asked twice: a file that is kept
/// open tells which. Scoring needs no such order: both find the same, and the journal puts it together.
/// </remarks>
public sealed class OutlookController : ObservableObject
{
    /// <summary>
    /// The file that is kept open by the instance of the application that does the runs.
    /// </summary>
    private const string LockPath = "outlooks.lock";

    /// <summary>
    /// How often it is checked whether the daily run is due and whether there are outlooks to be scored.
    /// </summary>
    private static readonly TimeSpan Period = TimeSpan.FromMinutes(1);

    /// <summary>
    /// What precedes the messages that are shown outside the window of the run.
    /// </summary>
    private const string Prefix = "Regular outlooks: ";

    private readonly DispatcherTimer _timer = new() { Interval = Period };
    private readonly OutlookRunGate _gate = new();
    private readonly CancellationTokenSource _judging = new();
    private VerdictJudge _judge;
    private AiHelperSettings _settings;
    private OutlookSchedule _schedule;
    private Func<OutlookRunner> _getRunner;
    private OutlookRunner _runner;
    private FileStream _lock;
    private CancellationTokenSource _cancellation;
    private DateTime _day;
    private bool _isStoppedByUser;
    private string _progress;
    private string _report;

    /// <summary>
    /// The only instance of the controller.
    /// </summary>
    public static OutlookController Instance { get; } = new();

    /// <summary>
    /// Private constructor to implement singleton pattern.
    /// </summary>
    private OutlookController() => _timer.Tick += (_, _) =>
    {
        StartIfDue();
        JudgeIfDue();
    };

    /// <summary>
    /// "True" while the user waits for an answer of the AI Helper. The run makes way then (see
    /// <see cref="OutlookRunGate"/>).
    /// </summary>
    public bool IsHelperBusy
    {
        get => _gate.IsClosed;
        set
        {
            if (_gate.IsClosed == value)
                return;

            _gate.IsClosed = value;
            OnStatusChanged();
        }
    }

    /// <summary>
    /// "True" while a run is in progress.
    /// </summary>
    public bool IsRunning => _cancellation != null;

    /// <summary>
    /// How far the run is; "null" if there is none.
    /// </summary>
    public string Status => !IsRunning ? null
        : Prefix + (_cancellation.IsCancellationRequested ? "stopping…"
            : IsHelperBusy ? "waiting until your question is answered…" : _progress);

    /// <summary>
    /// How far the run is or, if there is none, how the last one has ended; "null" if there was none.
    /// </summary>
    public string Summary => Status ?? (_report != null ? Prefix + _report.Split('\n')[0] : null);

    /// <summary>
    /// What the last run has done; "null" if there was none since the application was started.
    /// </summary>
    public string Report
    {
        get => _report;
        private set
        {
            SetField(ref _report, value);
            OnPropertyChanged(nameof(Summary));
        }
    }

    /// <summary>
    /// Starts looking after the daily run and the scoring.
    /// </summary>
    /// <param name="ollama">The Ollama service.</param>
    /// <param name="client">The exchange the market data is taken from.</param>
    /// <param name="settings">The settings of the AI Helper.</param>
    public void Start(IOllamaClient ollama, IClientCached client, AiHelperSettings settings)
    {
        ArgumentNullException.ThrowIfNull(ollama);
        ArgumentNullException.ThrowIfNull(client);
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _schedule = new OutlookSchedule(_settings.Outlooks, TimeProvider.System);

        // Created when it is needed, because the journal is loaded with it.
        _getRunner = () => new OutlookRunner(ollama, () => AiHelperAgent.Create(ollama, client),
            VerdictJournalController.Journal, client, _gate, TimeProvider.System);
        _judge = new VerdictJudge(() => VerdictJournalController.Journal, client, TimeProvider.System);
        _timer.Start();
    }

    /// <summary>
    /// Stops the run, the scoring, and the looking after them.
    /// </summary>
    public void Shutdown()
    {
        _timer.Stop();
        _cancellation?.Cancel();
        _judging.Cancel();
        _lock?.Dispose();
        _lock = null;
    }

    /// <summary>
    /// Stops the run that is in progress. The daily run does not take it up again on the same day.
    /// </summary>
    public void Stop()
    {
        if (_cancellation is not { IsCancellationRequested: false })
            return;

        _isStoppedByUser = true;
        _cancellation.Cancel();
        OnStatusChanged();
    }

    /// <summary>
    /// Starts the daily run if it is due.
    /// </summary>
    private void StartIfDue()
    {
        if (!IsRunning && !IsHelperBusy && _schedule.IsDue)
            _ = RunAsync(isByUser: false);
    }

    /// <summary>
    /// Has the outlooks scored whose time has passed, if any were ever recorded.
    /// </summary>
    private void JudgeIfDue()
    {
        if (VerdictJournalController.HasJournal)
            _ = _judge.JudgeAsync(_judging.Token);
    }

    /// <summary>
    /// Asks what the settings say and the run of today has not asked yet. Never throws; <see cref="Report"/>
    /// says what has come of it.
    /// </summary>
    /// <param name="isByUser">"True" if the user has started the run (see <see cref="OutlookRunner"/>).</param>
    public async Task RunAsync(bool isByUser)
    {
        if (IsRunning)
            return;

        _day = _schedule.Today;
        _isStoppedByUser = false;

        if (OutlookPlan.TryCreate(_settings.Outlooks, out var problem) is not { } plan || !TryLock(out problem))
        {
            _schedule.OnEnded(_day, isFinished: false);
            Report = Stamp("Nothing was asked. " + problem);
            return;
        }

        _cancellation = new CancellationTokenSource();
        _progress = "looking for the Ollama service…";
        OnPropertyChanged(nameof(IsRunning));
        OnStatusChanged();

        // The reports arrive after a delay, so one of them can come after the end: it is not shown then.
        var progress = new Progress<OutlookRunProgress>(x =>
        {
            _progress = $"question {x.Number} of {x.Total}, {x.Question.Model} about {x.Question.Symbol}…";
            OnStatusChanged();
        });
        var token = _cancellation.Token;
        var isFinished = false;
        string report;

        try
        {
            // Taken now, because the user can change the choices while the run goes on in the background.
            var options = plan.Models.ToDictionary(x => x, x => new ChatRequestOptions(
                ThinkingLevel.Medium, _settings.GetContextWindow(x) is > 0 and var window ? window : null));
            _runner ??= _getRunner();

            var result = await Task.Run(() => _runner.RunAsync(plan, _day, isByUser, x => options[x],
                    progress, token))
                .ConfigureAwait(true);

            isFinished = result.End == OutlookRunEnd.Finished;
            report = result.Describe();
        }
        catch (Exception e)
        {
            report = $"The run has failed: {e.Message}";
        }

        if (_isStoppedByUser)
            _schedule.OnStopped(_day);
        else
            _schedule.OnEnded(_day, isFinished);

        _cancellation.Dispose();
        _cancellation = null;
        OnPropertyChanged(nameof(IsRunning));
        OnStatusChanged();
        Report = Stamp(report);
    }

    /// <summary>
    /// Tells that what is to be said about the run has changed.
    /// </summary>
    private void OnStatusChanged()
    {
        OnPropertyChanged(nameof(Status));
        OnPropertyChanged(nameof(Summary));
    }

    /// <summary>
    /// Takes the runs over unless another instance of the application does them.
    /// </summary>
    private bool TryLock(out string problem)
    {
        problem = null;

        try
        {
            _lock ??= new FileStream(LockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1,
                FileOptions.DeleteOnClose);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            problem = "Another BAnalyzer that was started from the same folder does the regular outlooks, or the " +
                      $"folder can't be written to: {e.Message}";
            return false;
        }
    }

    /// <summary>
    /// Returns the given text with the current time.
    /// </summary>
    private static string Stamp(string text) => $"{BacktestFormat.FormatMoment(DateTime.Now)}: {text}";
}
