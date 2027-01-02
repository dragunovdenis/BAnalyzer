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

using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Input;
using BAnalyzer.DataStructures;
using BAnalyzerCore.Clients;
using BAnalyzerCore.Ollama;

namespace BAnalyzer.Controls;

/// <summary>
/// A line of a table of <see cref="TrackRecordWindow"/>. It stays in its place while what it shows is
/// replaced, so that a table that is brought up to date keeps its lines, its selection and its layout.
/// </summary>
/// <typeparam name="T">What the line shows.</typeparam>
public sealed class TrackRecordRow<T>(T line) : INotifyPropertyChanged
{
    private T _line = line;

    /// <summary>
    /// What the line shows.
    /// </summary>
    public T Line
    {
        get => _line;
        set
        {
            if (Equals(_line, value))
                return;

            _line = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Line)));
        }
    }

    /// <inheritdoc/>
    public event PropertyChangedEventHandler PropertyChanged;
}

/// <summary>
/// Shows what the outlooks of the models of the AI Helper have been worth: the journal of the outlooks,
/// after those whose time has passed are scored.
/// </summary>
public partial class TrackRecordWindow : INotifyPropertyChanged
{
    private readonly VerdictJournal _journal;
    private readonly IClientCached _client;

    /// <summary>
    /// Stops the scoring when the window is closed.
    /// </summary>
    private readonly CancellationTokenSource _cancellation = new();

    private TrackRecordModel _model;
    private TrackRecordRow<TrackRecordLine> _selectedRow;
    private string _progress;
    private string _problem;
    private bool _isScoring;
    private bool _isRegularOnly;

    /// <summary>
    /// Constructor.
    /// </summary>
    /// <param name="journal">The journal of the outlooks.</param>
    /// <param name="client">The exchange the prices are fetched from.</param>
    public TrackRecordWindow(VerdictJournal journal, IClientCached client)
    {
        _journal = journal ?? throw new ArgumentNullException(nameof(journal));
        _client = client ?? throw new ArgumentNullException(nameof(client));
        _model = CreateModel();
        Synchronize(Rows, _model.Lines, x => x.Name);
        Synchronize(OutlookRows, _model.GetOutlooks(null), x => x.Id);
        InitializeComponent();

        Loaded += async (_, _) => await ScoreAsync().ConfigureAwait(true);
        Closed += (_, _) => _cancellation.Cancel();
    }

    /// <summary>
    /// Returns what the journal holds now.
    /// </summary>
    private TrackRecordModel CreateModel() =>
        new(_journal.Records.Where(x => x.IsRegular || !_isRegularOnly).ToArray(),
            _journal.Refused.Where(x => x.IsRegular || !_isRegularOnly).ToArray(), DateTime.UtcNow, _isScoring);

    /// <summary>
    /// "True" if only the outlooks of the regular run are shown.
    /// </summary>
    public bool IsRegularOnly
    {
        get => _isRegularOnly;
        set
        {
            if (_isRegularOnly == value)
                return;

            _isRegularOnly = value;
            OnPropertyChanged();
            Refresh();
        }
    }

    /// <summary>
    /// "True" if there is anything of the regular run, usable or not.
    /// </summary>
    public bool HasRegular => _journal.Records.Any(x => x.IsRegular) || _journal.Refused.Any(x => x.IsRegular);

    /// <summary>
    /// What the journal holds, in a sentence.
    /// </summary>
    public string Summary => _model.Summary;

    /// <summary>
    /// The lines of the models.
    /// </summary>
    public ObservableCollection<TrackRecordRow<TrackRecordLine>> Rows { get; } = [];

    /// <summary>
    /// The outlooks of the selected model, the newest first.
    /// </summary>
    public ObservableCollection<TrackRecordRow<OutlookLine>> OutlookRows { get; } = [];

    /// <summary>
    /// "True" if anything is recorded.
    /// </summary>
    public bool HasOutlooks => _model.Lines.Count > 0;

    /// <summary>
    /// The line of the model whose outlooks are listed; all of them are listed if none is selected.
    /// </summary>
    public TrackRecordRow<TrackRecordLine> SelectedRow
    {
        get => _selectedRow;
        set
        {
            if (_selectedRow == value)
                return;

            _selectedRow = value;
            OnPropertyChanged();
            ShowOutlooks();
        }
    }

    /// <summary>
    /// Says whose outlooks are listed.
    /// </summary>
    public string OutlooksHeader => _selectedRow?.Line.Model is { } model
        ? $"Outlooks of {model}, the newest first"
        : "Outlooks, the newest first" +
          (_model.Lines.Count > 1 ? " (select the line of a model to see its outlooks only)" : string.Empty);

    /// <summary>
    /// How far the scoring is; "null" when nothing is being scored.
    /// </summary>
    public string Progress
    {
        get => _progress;
        private set
        {
            if (_progress == value)
                return;

            _progress = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasProgress));
        }
    }

    /// <summary>
    /// "True" while the outlooks are being scored.
    /// </summary>
    public bool HasProgress => !string.IsNullOrEmpty(_progress);

    /// <summary>
    /// What has kept the scoring from scoring everything; "null" if nothing has.
    /// </summary>
    public string Problem
    {
        get => _problem;
        private set
        {
            if (_problem == value)
                return;

            _problem = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasProblem));
        }
    }

    /// <summary>
    /// "True" if something has kept the scoring from scoring everything.
    /// </summary>
    public bool HasProblem => !string.IsNullOrEmpty(_problem);

    /// <summary>
    /// What is to be kept in mind when the figures are read.
    /// </summary>
    public string Reminder =>
        $"Shares of fewer than {TrackRecordModel.FewOutlooks} outlooks are marked \"(few)\": they say little. " +
        "Compare \"Right\" with \"Up\" every time, not with one half.";

    /// <summary>
    /// Scores the outlooks whose time has passed, and shows the journal anew as they are scored.
    /// </summary>
    private async Task ScoreAsync()
    {
        _isScoring = _journal.Records.Any(x => x.Result == VerdictResult.Pending && x.DueUtc <= DateTime.UtcNow);

        if (!_isScoring)
            return;

        Refresh();

        // The reports arrive after a delay, so one of them could otherwise come after the end.
        var progress = new Progress<string>(x =>
        {
            if (!_isScoring)
                return;

            Progress = x;
            Refresh();
        });
        var token = _cancellation.Token;

        try
        {
            var outcome = await Task.Run(() => VerdictScorer.ScoreAsync(_journal, _client, DateTime.UtcNow, progress,
                token), token).ConfigureAwait(true);

            Problem = outcome.Waiting > 0
                ? $"⚠ Outlooks whose time has passed and that could not be scored: {outcome.Waiting}. " +
                  outcome.Problem
                : outcome.Problem != null ? "⚠ " + outcome.Problem : null;
        }
        catch (OperationCanceledException)
        {
            // The window is closed.
            return;
        }
        finally
        {
            _isScoring = false;
        }

        Progress = null;
        Refresh();
    }

    /// <summary>
    /// Shows what the journal holds now.
    /// </summary>
    private void Refresh()
    {
        _model = CreateModel();
        Synchronize(Rows, _model.Lines, x => x.Name);
        OnPropertyChanged(nameof(Summary));
        OnPropertyChanged(nameof(HasOutlooks));
        OnPropertyChanged(nameof(HasRegular));
        ShowOutlooks();
    }

    /// <summary>
    /// Lists the outlooks of the selected model.
    /// </summary>
    private void ShowOutlooks()
    {
        Synchronize(OutlookRows, _model.GetOutlooks(_selectedRow?.Line.Model), x => x.Id);
        OnPropertyChanged(nameof(OutlooksHeader));
    }

    /// <summary>
    /// Makes the given lines of a table show the given content. If they are lines of the same things in
    /// the same order, as they are while outlooks are being scored, each of them is given its new content
    /// and stays where it is; only otherwise the table is filled anew.
    /// </summary>
    private static void Synchronize<T, TKey>(ObservableCollection<TrackRecordRow<T>> rows, IReadOnlyList<T> lines,
        Func<T, TKey> getKey)
    {
        if (rows.Select(x => getKey(x.Line)).SequenceEqual(lines.Select(getKey)))
        {
            for (var i = 0; i < lines.Count; i++)
                rows[i].Line = lines[i];

            return;
        }

        rows.Clear();

        foreach (var line in lines)
            rows.Add(new TrackRecordRow<T>(line));
    }

    /// <summary>
    /// Lets the window be moved by its header.
    /// </summary>
    private void Header_OnMouseLeftButtonDown(object sender, MouseButtonEventArgs e) => DragMove();

    /// <inheritdoc/>
    public event PropertyChangedEventHandler PropertyChanged;

    /// <summary>
    /// Tells that the given property has changed.
    /// </summary>
    private void OnPropertyChanged([CallerMemberName] string propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
