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

using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Input;
using BAnalyzerCore.Prediction;
using RnnPredictor.Controllers;
using RnnPredictor.DataStructures;
using RnnPredictor.Utils;

namespace RnnPredictor.Controls;

/// <summary>
/// A row of the models table.
/// </summary>
public sealed class ModelRow
{
    /// <summary>
    /// Constructor.
    /// </summary>
    public ModelRow(PredictorModelEntry entry, bool isActive)
    {
        Entry = entry;
        var info = entry.Info;
        ActiveMark = isActive ? "●" : "";
        Symbol = info.Symbol;
        Auxiliary = info.HasAuxiliary ? info.AuxiliarySymbol : "";
        Granularity = info.Granularity.Name;
        Exchange = info.Exchange;
        Depth = info.Depth;
        Hidden = string.Join(",", info.HiddenLayers ?? []);
        Features = info.FeatureSet.ToString();
        Created = info.CreatedUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm");
        TestAccuracy = ReportFormatter.Compact(info.TestReport?.Accuracy);
        PValue = ReportFormatter.PValue(info.TestReport?.PValue ?? double.NaN);
        LogLossSkill = ReportFormatter.Percent(info.TestReport?.LogLossSkill ?? double.NaN, 2);
        Note = info.Note;
    }

    /// <summary>The model file and its description.</summary>
    public PredictorModelEntry Entry { get; }

    /// <summary>Marks the active model.</summary>
    public string ActiveMark { get; }

    /// <summary>Symbol.</summary>
    public string Symbol { get; }

    /// <summary>Auxiliary coin (empty if none).</summary>
    public string Auxiliary { get; }

    /// <summary>Granularity.</summary>
    public string Granularity { get; }

    /// <summary>Exchange.</summary>
    public string Exchange { get; }

    /// <summary>Depth.</summary>
    public int Depth { get; }

    /// <summary>Hidden layer sizes.</summary>
    public string Hidden { get; }

    /// <summary>Feature set.</summary>
    public string Features { get; }

    /// <summary>Creation time (local).</summary>
    public string Created { get; }

    /// <summary>Accuracy on the test segment.</summary>
    public string TestAccuracy { get; }

    /// <summary>p-value of the test accuracy against the best naive baseline.</summary>
    public string PValue { get; }

    /// <summary>Log-loss skill on the test segment.</summary>
    public string LogLossSkill { get; }

    /// <summary>User's note.</summary>
    public string Note { get; }
}

/// <summary>
/// Models tab: list of the saved models.
/// </summary>
public partial class ModelsTabControl : INotifyPropertyChanged
{
    private PredictorWorkspace _workspace;

    /// <summary>
    /// Constructor.
    /// </summary>
    public ModelsTabControl() => InitializeComponent();

    /// <summary>
    /// Binds the control to the given workspace.
    /// </summary>
    public void Initialize(PredictorWorkspace workspace)
    {
        _workspace = workspace;
        workspace.ModelsChanged += async (_, _) => await RefreshAsync();
        workspace.PropertyChanged += async (_, e) =>
        {
            if (e.PropertyName == nameof(PredictorWorkspace.ActiveModel))
                await RefreshAsync();
        };

        _ = RefreshAsync();
    }

    private IReadOnlyList<ModelRow> _rows = [];

    /// <summary>Rows of the table.</summary>
    public IReadOnlyList<ModelRow> Rows
    {
        get => _rows;
        private set => SetField(ref _rows, value);
    }

    private ModelRow _selectedRow;

    /// <summary>Selected row.</summary>
    public ModelRow SelectedRow
    {
        get => _selectedRow;
        set
        {
            if (SetField(ref _selectedRow, value))
                OnPropertyChanged(nameof(HasSelection));
        }
    }

    /// <summary>"True" if a row is selected.</summary>
    public bool HasSelection => SelectedRow != null;

    private string _statusText;

    /// <summary>Status line.</summary>
    public string StatusText
    {
        get => _statusText;
        private set => SetField(ref _statusText, value);
    }

    /// <summary>
    /// Reloads the list of the saved models.
    /// </summary>
    private async Task RefreshAsync()
    {
        try
        {
            var selectedPath = SelectedRow?.Entry.FilePath;
            var entries = await Task.Run(() => _workspace.Models.List());
            var activePath = _workspace.ActiveModel?.FilePath;
            Rows = entries.Select(x => new ModelRow(x, string.Equals(x.FilePath, activePath, StringComparison.OrdinalIgnoreCase))).ToArray();
            SelectedRow = Rows.FirstOrDefault(x => x.Entry.FilePath == selectedPath);
            StatusText = Rows.Count == 0 ? $"No saved models in {_workspace.ModelsFolder}."
                : $"{Rows.Count} model(s) in {_workspace.ModelsFolder}. Double-click a model to load it.";
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            StatusText = $"Failed to list the models: {exception.Message}";
        }
    }

    /// <summary>
    /// Loads the selected model and makes it active.
    /// </summary>
    private async Task LoadSelectedAsync()
    {
        var entry = SelectedRow?.Entry;

        if (entry == null)
            return;

        try
        {
            var model = await Task.Run(() => PredictorModelStore.Load(entry.FilePath));
            _workspace.ActiveModel = new ActiveModel(model, null, null) { FilePath = entry.FilePath };

            if (PredictionTarget.FromModel(model.Info) is { } target)
                await _workspace.SelectAsync(target);

            StatusText = $"Loaded {Path.GetFileName(entry.FilePath)}.";
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
                                              or InvalidDataException or InvalidOperationException)
        {
            StatusText = $"Failed to load {Path.GetFileName(entry.FilePath)}: {exception.Message}";
        }
    }

    /// <summary>
    /// Load button click handler.
    /// </summary>
    private async void Load_OnClick(object sender, RoutedEventArgs e) => await LoadSelectedAsync();

    /// <summary>
    /// Double-click handler of the table.
    /// </summary>
    private async void Grid_OnMouseDoubleClick(object sender, MouseButtonEventArgs e) => await LoadSelectedAsync();

    /// <summary>
    /// Delete button click handler.
    /// </summary>
    private async void Delete_OnClick(object sender, RoutedEventArgs e)
    {
        var entry = SelectedRow?.Entry;

        if (entry == null || MessageBox.Show(Window.GetWindow(this)!, $"Delete {Path.GetFileName(entry.FilePath)}?",
                "RnnPredictor", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;

        try
        {
            PredictorModelStore.Delete(entry.FilePath);

            if (string.Equals(_workspace.ActiveModel?.FilePath, entry.FilePath, StringComparison.OrdinalIgnoreCase))
                _workspace.ActiveModel = _workspace.ActiveModel with { FilePath = null };
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            StatusText = $"Failed to delete the model: {exception.Message}";
            return;
        }

        await RefreshAsync();
    }

    /// <summary>
    /// Show-folder button click handler.
    /// </summary>
    private void ShowFolder_OnClick(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(_workspace.ModelsFolder);
        var arguments = SelectedRow != null ? $"/select,\"{SelectedRow.Entry.FilePath}\"" : $"\"{_workspace.ModelsFolder}\"";
        Process.Start(new ProcessStartInfo("explorer.exe", arguments) { UseShellExecute = true });
    }

    /// <summary>
    /// Refresh button click handler.
    /// </summary>
    private async void Refresh_OnClick(object sender, RoutedEventArgs e) => await RefreshAsync();

    /// <inheritdoc/>
    public event PropertyChangedEventHandler PropertyChanged;

    /// <summary>
    /// Raises <see cref="PropertyChanged"/>.
    /// </summary>
    private void OnPropertyChanged([CallerMemberName] string propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));

    /// <summary>
    /// Assigns the given value to the given field and raises <see cref="PropertyChanged"/> if the value has changed.
    /// </summary>
    private bool SetField<T>(ref T field, T value, [CallerMemberName] string propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
            return false;

        field = value;
        OnPropertyChanged(propertyName);
        return true;
    }
}
