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
using BAnalyzer;
using RnnPredictor.Controllers;
using RnnPredictor.Utils;

namespace RnnPredictor.Controls;

/// <summary>
/// Interaction logic for MainWindow.xaml
/// </summary>
public partial class MainWindow : INotifyPropertyChanged
{
    /// <summary>
    /// The shared state of the application.
    /// </summary>
    public PredictorWorkspace Workspace { get; }

    /// <summary>
    /// Constructor.
    /// </summary>
    public MainWindow()
    {
        Workspace = new PredictorWorkspace(Path.Combine(AppContext.BaseDirectory, "RnnPredictorData"));
        AppThemeController.ApplyTheme(Workspace.Settings.DarkMode);

        InitializeComponent();

        Width = Workspace.Settings.WindowWidth;
        Height = Workspace.Settings.WindowHeight;

        if (Workspace.Settings.WindowMaximized)
            WindowState = WindowState.Maximized;

        Workspace.PropertyChanged += Workspace_OnPropertyChanged;
        DataTab.Initialize(Workspace);
        TrainingTab.Initialize(Workspace);
        SearchTab.Initialize(Workspace, TrainingTab.Apply);
        ValidationTab.Initialize(Workspace);
        LiveTab.Initialize(Workspace);
        ModelsTab.Initialize(Workspace);
    }

    /// <summary>
    /// Dark/light theme.
    /// </summary>
    public bool DarkMode
    {
        get => Workspace.Settings.DarkMode;
        set
        {
            if (Workspace.Settings.DarkMode == value)
                return;

            Workspace.Settings.DarkMode = value;
            AppThemeController.ApplyTheme(value);
            DataTab.ApplyTheme(value);
            TrainingTab.ApplyTheme();
            SearchTab.ApplyTheme();
            ValidationTab.ApplyTheme(value);
            LiveTab.ApplyTheme(value);
            OnPropertyChanged();
        }
    }

    /// <summary>
    /// Text of the status bar.
    /// </summary>
    public string StatusText => Workspace.IsConnecting ? "Connecting to the exchanges…"
        : Workspace.ConnectionError ?? (Workspace.IsConnected ? $"Data folder: {Workspace.DataFolder}" : "");

    /// <summary>
    /// "True" if connecting to the exchanges has failed and can be retried.
    /// </summary>
    public bool CanRetryConnection => Workspace.ConnectionError != null && !Workspace.IsConnecting;

    /// <summary>
    /// Description of the active model.
    /// </summary>
    public string ActiveModelText
    {
        get
        {
            var active = Workspace.ActiveModel;

            if (active == null)
                return "No active model";

            var info = active.Model.Info;
            return $"Active model: {ReportFormatter.Model(info)} · test accuracy {ReportFormatter.Compact(info.TestReport?.Accuracy)}" +
                   (active.IsSaved ? "" : " · not saved");
        }
    }

    /// <summary>
    /// Handles changes of the workspace state.
    /// </summary>
    private void Workspace_OnPropertyChanged(object sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(PredictorWorkspace.IsConnecting):
            case nameof(PredictorWorkspace.IsConnected):
            case nameof(PredictorWorkspace.ConnectionError):
                OnPropertyChanged(nameof(StatusText));
                OnPropertyChanged(nameof(CanRetryConnection));
                break;
            case nameof(PredictorWorkspace.ActiveModel):
                OnPropertyChanged(nameof(ActiveModelText));
                break;
        }
    }

    /// <summary>
    /// Loaded event handler.
    /// </summary>
    private async void MainWindow_OnLoaded(object sender, RoutedEventArgs e)
    {
        if (Workspace.SettingsWarning != null)
            MessageBox.Show(this, Workspace.SettingsWarning, "RnnPredictor", MessageBoxButton.OK,
                MessageBoxImage.Warning);

        await Workspace.ConnectAsync();
    }

    /// <summary>
    /// Retry button click handler.
    /// </summary>
    private async void Retry_OnClick(object sender, RoutedEventArgs e) => await Workspace.ConnectAsync();

    private bool _closingAfterCleanup;
    private bool _exitConfirmed;

    /// <summary>
    /// Closing event handler.
    /// </summary>
    private async void MainWindow_OnClosing(object sender, CancelEventArgs e)
    {
        if (_closingAfterCleanup)
        {
            e.Cancel = true;
            return;
        }

        if (!_exitConfirmed && TrainingTab.IsTraining && MessageBox.Show(this, "Training is in progress. Stop it and exit?",
                "RnnPredictor", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
        {
            e.Cancel = true;
            return;
        }

        if (!_exitConfirmed && SearchTab.IsSearching && MessageBox.Show(this, "A hyper-parameter search is in progress. Stop it and exit? " +
                "It can be continued later.", "RnnPredictor", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
        {
            e.Cancel = true;
            return;
        }

        _exitConfirmed = true;
        TrainingTab.Stop();

        if (DataTab.IsDownloading || SearchTab.IsSearching || LiveTab.HasPredictor)
        {
            // Downloads, searches and live updates persist their data when they finish; wait for them before exiting.
            e.Cancel = true;
            _closingAfterCleanup = true;
            IsEnabled = false;

            try
            {
                await DataTab.StopDownloadAsync();
                await SearchTab.StopAsync();
                await LiveTab.ShutdownAsync();
            }
            catch (Exception exception)
            {
                MessageBox.Show(this, $"Failed to stop background work: {exception.Message}", "RnnPredictor",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            finally
            {
                _closingAfterCleanup = false;
            }

            // The cleanup may have completed synchronously, i.e. within this handler, where closing is not allowed.
            _ = Dispatcher.BeginInvoke(Close);
            return;
        }

        Workspace.Settings.WindowMaximized = WindowState == WindowState.Maximized;

        if (WindowState == WindowState.Normal)
        {
            Workspace.Settings.WindowWidth = Width;
            Workspace.Settings.WindowHeight = Height;
        }

        try
        {
            Workspace.SaveSettings();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, $"The settings could not be saved: {exception.Message}", "RnnPredictor",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        Workspace.Dispose();
    }

    /// <summary>
    /// Opens the data folder in the file explorer.
    /// </summary>
    private void OpenDataFolder_OnClick(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(Workspace.DataFolder);
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{Workspace.DataFolder}\"") { UseShellExecute = true });
    }

    /// <summary>
    /// Minimize button click event handler.
    /// </summary>
    private void Minimize_OnClick(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    /// <summary>
    /// Maximize button click event handler.
    /// </summary>
    private void Maximize_OnClick(object sender, RoutedEventArgs e) => ToggleMaximized();

    /// <summary>
    /// Switches the window between the maximized and the normal state.
    /// </summary>
    private void ToggleMaximized() =>
        WindowState = WindowState == WindowState.Normal ? WindowState.Maximized : WindowState.Normal;

    /// <summary>
    /// Close button click event handler.
    /// </summary>
    private void Close_OnClick(object sender, RoutedEventArgs e) => Close();

    /// <summary>
    /// Header left mouse button click event handler.
    /// </summary>
    private void Header_OnMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2)
            ToggleMaximized();
        else
            DragMove();
    }

    /// <inheritdoc/>
    public event PropertyChangedEventHandler PropertyChanged;

    /// <summary>
    /// Raises <see cref="PropertyChanged"/>.
    /// </summary>
    private void OnPropertyChanged([CallerMemberName] string propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
