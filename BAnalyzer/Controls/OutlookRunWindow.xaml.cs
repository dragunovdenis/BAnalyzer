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
using BAnalyzer.Controllers;
using BAnalyzer.DataStructures;
using BAnalyzerCore.Clients;
using BAnalyzerCore.Ollama;

namespace BAnalyzer.Controls;

/// <summary>
/// A model that can be chosen for the regular run.
/// </summary>
/// <param name="name">The name of the model.</param>
/// <param name="text">The name with the details that are shown.</param>
/// <param name="isChosen">"True" if the model is chosen.</param>
/// <param name="changed">Is called when the choice has changed.</param>
public sealed class OutlookModelChoice(string name, string text, bool isChosen, Action changed)
{
    private bool _isChosen = isChosen;

    /// <summary>
    /// The name of the model.
    /// </summary>
    public string Name => name;

    /// <summary>
    /// The name with the details that are shown.
    /// </summary>
    public string Text => text;

    /// <summary>
    /// "True" if the model is chosen.
    /// </summary>
    public bool IsChosen
    {
        get => _isChosen;
        set
        {
            _isChosen = value;
            changed();
        }
    }
}

/// <summary>
/// The choices for the regular run of outlooks, and its start.
/// </summary>
public partial class OutlookRunWindow : INotifyPropertyChanged
{
    private readonly IOllamaClient _ollama;
    private readonly IClientCached _client;
    private readonly AiHelperSettings _settings;
    private readonly CancellationTokenSource _cancellation = new();
    private string _coins;
    private string _horizons;
    private bool _isDaily;
    private int _dailyHour;
    private bool _isBusy;
    private string _problem;
    private string _confirmation;
    private string _modelsHint = "Looking for the models…";

    /// <summary>
    /// Constructor.
    /// </summary>
    /// <param name="ollama">The Ollama service.</param>
    /// <param name="client">The exchange, which knows the trading pairs.</param>
    /// <param name="settings">The settings of the AI Helper.</param>
    public OutlookRunWindow(IOllamaClient ollama, IClientCached client, AiHelperSettings settings)
    {
        _ollama = ollama ?? throw new ArgumentNullException(nameof(ollama));
        _client = client ?? throw new ArgumentNullException(nameof(client));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));

        var outlooks = _settings.Outlooks;
        _coins = string.Join(", ", outlooks.Coins ?? []);
        _horizons = string.Join(", ", outlooks.Horizons ?? []);
        _isDaily = outlooks.IsDaily;
        _dailyHour = Math.Clamp(outlooks.DailyHour, 0, 23);
        InitializeComponent();

        Controller.PropertyChanged += Controller_OnPropertyChanged;
        Loaded += async (_, _) => await LoadModelsAsync().ConfigureAwait(true);
        Closed += (_, _) =>
        {
            Controller.PropertyChanged -= Controller_OnPropertyChanged;
            _cancellation.Cancel();
        };
    }

    /// <summary>
    /// Does the run.
    /// </summary>
    public OutlookController Controller => OutlookController.Instance;

    /// <summary>
    /// What the run is for.
    /// </summary>
    public string Introduction => "Asks each chosen model the same once a day and records the outlooks in the track " +
                                  "record, so that the models can be compared. Nothing is traded.";

    /// <summary>
    /// The models to choose from.
    /// </summary>
    public ObservableCollection<OutlookModelChoice> Models { get; } = [];

    /// <summary>
    /// What is to be said about the models; "null" if nothing is.
    /// </summary>
    public string ModelsHint
    {
        get => _modelsHint;
        private set => SetField(ref _modelsHint, value);
    }

    /// <summary>
    /// The coins as they are entered.
    /// </summary>
    public string Coins
    {
        get => _coins;
        set
        {
            SetField(ref _coins, value);
            OnChoicesChanged();
        }
    }

    /// <summary>
    /// The horizons as they are entered.
    /// </summary>
    public string Horizons
    {
        get => _horizons;
        set
        {
            SetField(ref _horizons, value);
            OnChoicesChanged();
        }
    }

    /// <summary>
    /// "True" if the run starts by itself once a day.
    /// </summary>
    public bool IsDaily
    {
        get => _isDaily;
        set
        {
            SetField(ref _isDaily, value);
            OnChoicesChanged();
        }
    }

    /// <summary>
    /// The hour from which on the daily run starts.
    /// </summary>
    public int DailyHour
    {
        get => _dailyHour;
        set
        {
            SetField(ref _dailyHour, value);
            OnChoicesChanged();
        }
    }

    /// <summary>
    /// The hours to choose from.
    /// </summary>
    public IReadOnlyList<string> Hours { get; } = Enumerable.Range(0, 24).Select(x => $"{x:00}:00").ToArray();

    /// <summary>
    /// "True" if the choices can be changed and the run can be started.
    /// </summary>
    public bool IsIdle => !_isBusy && !Controller.IsRunning;

    /// <summary>
    /// What a run asks with the present choices.
    /// </summary>
    public string Estimate => OutlookPlan.TryCreate(GetChosenModels(), Coins, Horizons, null, out var problem)
        is { } plan
        ? $"A run asks {plan.Models.Count * plan.Symbols.Count} questions (models: {plan.Models.Count}, coins: " +
          $"{plan.Symbols.Count}) and records up to " +
          $"{plan.Models.Count * plan.Symbols.Count * plan.Horizons.Count} outlooks a day."
        : problem;

    /// <summary>
    /// What keeps the choices from being saved; "null" if nothing does.
    /// </summary>
    public string Problem
    {
        get => _problem;
        private set => SetField(ref _problem, value);
    }

    /// <summary>
    /// Says that the choices are saved; "null" if they are not, or have been changed since.
    /// </summary>
    public string Confirmation
    {
        get => _confirmation;
        private set => SetField(ref _confirmation, value);
    }

    /// <summary>
    /// Returns the names of the chosen models.
    /// </summary>
    private string[] GetChosenModels() => Models.Where(x => x.IsChosen).Select(x => x.Name).ToArray();

    /// <summary>
    /// Fills in the list of models: those the helper can use, and those that were chosen and can't be.
    /// </summary>
    private async Task LoadModelsAsync()
    {
        var found = await _ollama.TryGetModelsAsync(_cancellation.Token).ConfigureAwait(true);

        if (_cancellation.IsCancellationRequested)
            return;

        // Until the user has chosen, the model of the helper is suggested.
        var chosen = _settings.Outlooks.Models ?? (_settings.ChatModel != null ? [_settings.ChatModel] : []);
        var models = found.Models ?? [];

        // A model the service has not described yet is listed as well: it may be that the server is waking up.
        // The chosen ones come first, because the list can be long.
        foreach (var model in models.Where(x => x.Capabilities is not { } caps || AiAgent.IsChatModel(caps))
                     .OrderByDescending(x => chosen.Contains(x.Name)))
            Models.Add(new OutlookModelChoice(model.Name, model.Name + (model.Capabilities == null
                ? " (not described by the server yet)"
                : string.IsNullOrEmpty(model.Description) ? string.Empty : $" ({model.Description})"),
                chosen.Contains(model.Name), OnChoicesChanged));

        var isAnyListed = Models.Count > 0;

        foreach (var name in chosen.Where(x => Models.All(y => y.Name != x)).ToArray())
            Models.Insert(0, new OutlookModelChoice(name, name + (!found.Available ? string.Empty
                : models.Any(x => x.Name == name) ? " (can't use the market data or think)" : " (not on the server)"),
                true, OnChoicesChanged));

        ModelsHint = !found.Available ? "The Ollama service can't be reached, so only the chosen models are shown."
            : !isAnyListed ? "The Ollama service has no model that can be used." : null;
        OnPropertyChanged(nameof(Estimate));
    }

    /// <summary>
    /// Handles a change of the choices: what was said about the former ones does not hold for these.
    /// </summary>
    private void OnChoicesChanged()
    {
        Confirmation = null;
        Problem = null;
        OnPropertyChanged(nameof(Estimate));
    }

    /// <summary>
    /// Checks the choices, puts them into the settings and writes those to the disk: the daily run is to work
    /// with them also if the program does not end the normal way. Returns "false" if something is wrong with the
    /// choices; they apply also if they can't be written.
    /// </summary>
    private async Task<bool> SaveAsync()
    {
        Problem = null;
        Confirmation = null;
        _isBusy = true;
        OnPropertyChanged(nameof(IsIdle));

        try
        {
            IList<string> listed;

            try
            {
                listed = await _client.GetSymbolsAsync().ConfigureAwait(true);
            }
            catch (Exception)
            {
                listed = null;
            }

            var outlooks = _settings.Outlooks;
            var pairs = listed is { Count: > 0 } ? listed.ToHashSet() : null;

            if (OutlookPlan.TryCreate(GetChosenModels(), Coins, Horizons, pairs, out var problem) is not { } plan)
            {
                Problem = problem;
                return false;
            }

            // The coins that are saved already were checked then, so the other choices can be changed all the same.
            if (pairs == null && !plan.Symbols.All(x => outlooks.Coins?.Contains(x) == true))
            {
                Problem = "The list of trading pairs could not be fetched from Binance, so the new coins can't be " +
                          "checked.";
                return false;
            }

            outlooks.Models = [.. plan.Models];
            outlooks.Coins = [.. plan.Symbols];
            outlooks.Horizons = plan.Horizons.Select(x => x.Text).ToList();
            outlooks.IsDaily = IsDaily;
            outlooks.DailyHour = DailyHour;

            // As they are understood, so that the user sees what will be asked.
            Coins = string.Join(", ", outlooks.Coins);
            Horizons = string.Join(", ", outlooks.Horizons);

            try
            {
                ApplicationController.Instance.SaveSettings();
                Confirmation = "Saved";
            }
            catch (Exception e)
            {
                Problem = "The choices apply, but they could not be written to the disk now. It is tried again " +
                          $"when BAnalyzer is closed. {e.Message}";
            }

            return true;
        }
        finally
        {
            _isBusy = false;
            OnPropertyChanged(nameof(IsIdle));
        }
    }

    /// <summary>
    /// Saves the choices.
    /// </summary>
    private async void Save_OnClick(object sender, RoutedEventArgs e) => await SaveAsync().ConfigureAwait(true);

    /// <summary>
    /// Saves the choices and starts the run.
    /// </summary>
    private async void Run_OnClick(object sender, RoutedEventArgs e)
    {
        // Also if the window was closed while the coins were checked: the run does not need it.
        if (await SaveAsync().ConfigureAwait(true))
            await Controller.RunAsync(isByUser: true).ConfigureAwait(true);
    }

    /// <summary>
    /// Stops the run.
    /// </summary>
    private void Stop_OnClick(object sender, RoutedEventArgs e) => Controller.Stop();

    /// <summary>
    /// Handles the start and the end of a run.
    /// </summary>
    private void Controller_OnPropertyChanged(object sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(OutlookController.IsRunning))
            OnPropertyChanged(nameof(IsIdle));
    }

    /// <summary>
    /// Lets the window be moved by its header.
    /// </summary>
    private void Header_OnMouseLeftButtonDown(object sender, MouseButtonEventArgs e) => DragMove();

    /// <inheritdoc/>
    public event PropertyChangedEventHandler PropertyChanged;

    /// <summary>
    /// Assigns the given value to the given field and tells that the property has changed.
    /// </summary>
    private void SetField<T>(ref T field, T value, [CallerMemberName] string propertyName = null)
    {
        field = value;
        OnPropertyChanged(propertyName);
    }

    /// <summary>
    /// Tells that the given property has changed.
    /// </summary>
    private void OnPropertyChanged([CallerMemberName] string propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
