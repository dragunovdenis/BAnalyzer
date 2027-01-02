//Copyright (c) 2024 Denys Dragunov, dragunovdenis@gmail.com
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
using System.Windows;
using System.Windows.Controls;
using BAnalyzer.Controllers;
using BAnalyzer.DataStructures;

namespace BAnalyzer.Controls;

/// <summary>
/// Interaction logic for MainWindow.xaml
/// </summary>
public partial class MainWindow
{
    private readonly IApplicationSettings _settings;

    /// <summary>
    /// Application settings.
    /// </summary>
    public IApplicationSettings Settings
    {
        get => _settings;

        init
        {
            _settings = value;
            _settings.PropertyChanged += Settings_PropertyChanged;
        }
    }

    /// <summary>
    /// Property-changed even handler of the settings instance.
    /// </summary>
    private void Settings_PropertyChanged(object sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(_settings.ControlSynchronization))
        {
            _chartSyncController.SynchronizationEnabled = _settings.ControlSynchronization;
        } else if (e.PropertyName is nameof(_settings.DarkMode))
        {
            ApplyTheme();
        }
    }

    /// <summary>
    /// Constructor.
    /// </summary>
    public MainWindow()
    {
        Settings = ApplicationController.Instance.ApplicationSettings;
        _chartSyncController.SynchronizationEnabled = Settings.ControlSynchronization;

        InitializeComponent();

        _exchangeControls = SetUpExchangeControls();
        
        ApplyTheme();
        BotController.Instance.Start(BinanceClientController.Client);
        ModelTradingController.Instance.Start(BinanceClientController.Client, Settings.AiHelper.Trading);
        OutlookController.Instance.Start(OllamaClientController.Client,
            BinanceClientController.Client[ExchangeId.Binance], Settings.AiHelper);

        Loaded += MainWindow_Loaded;
        Closing += MainWindow_Closing;
    }

    /// <summary>
    /// Loaded event: tells the user if the settings could not be read.
    /// </summary>
    private void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        if (ApplicationController.Instance.TakeLoadWarning() is { } warning)
            MessageBox.Show(this, warning, "BAnalyzer", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    /// <summary>
    /// Closing event.
    /// </summary>
    private void MainWindow_Closing(object sender, CancelEventArgs e)
    {
        try
        {
            ApplicationController.Instance.SaveSettings();
        }
        catch (Exception exception)
        {
            MessageBox.Show(this, $"The settings could not be saved: {exception.Message}", "BAnalyzer",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private readonly IReadOnlyList<string> _defaultExchangeStockNames =
        ["BTCUSDT", "ETHUSDT", "SOLUSDT", "RVNUSDT"];
        
    private readonly IList<CryptoExchangeControl> _exchangeControls;

    /// <summary>
    /// Creates (almost) default exchange settings.
    /// </summary>
    private static ExchangeSettings SetupExchangeSettings(string exchangeDescriptor) => new()
        {
            ExchangeDescriptor = exchangeDescriptor,
            CurrentAnalysisIndicator = AnalysisIndicatorType.None,
            MainAnalysisWindow = 10,
            StickRange = 75,
            TimeDiscretization = BinanceClientController.Client.Granularities.
                FirstOrDefault(x => x.Span.TotalMinutes.Equals(15)),
        };

    private readonly ChartSynchronizationController _chartSyncController = new();

    /// <summary>
    /// Sets up the exchange controls and returns them.
    /// </summary>
    private IList<CryptoExchangeControl> SetUpExchangeControls()
    {
        if (_defaultExchangeStockNames.Count != 4)
            throw new InvalidOperationException("Unexpected number of stock names");
            
        var result = new List<CryptoExchangeControl>();

        var settings = ApplicationController.Instance.ApplicationSettings.ExchangeSettings;

        for (var rowId = 0; rowId < 2; rowId++)
        for (var colId = 0; colId < 2; colId++)
        {
            var settingsId = $"ExchangeControl_{rowId}:{colId}";

            if (!settings.ContainsKey(settingsId) || !settings[settingsId].IsValid()) 
                settings[settingsId] = SetupExchangeSettings(_defaultExchangeStockNames[result.Count]);

            var exSettings = settings[settingsId];

            var exchangeControl = new CryptoExchangeControl(BinanceClientController.Client, exSettings, _chartSyncController)
            {
                BorderThickness = new Thickness(2, 2, colId == 1 ? 2 : 0, rowId == 1 ? 2 : 0),
            };

            Grid.SetColumn(exchangeControl, colId);
            Grid.SetRow(exchangeControl, rowId);
            ChartGrid.Children.Add(exchangeControl);
            result.Add(exchangeControl);
        }

        return result;
    }

    /// <summary>
    /// Applies current theme to the whole application.
    /// </summary>
    private void ApplyTheme() => AppThemeController.ApplyTheme(Settings.DarkMode);
    
    /// <summary>
    /// Closing event handler.
    /// </summary>
    private void MainWindow_OnClosing(object sender, CancelEventArgs e)
    {
        foreach (var ec in _exchangeControls)
            ec.Dispose();

        _exchangeControls.Clear();

        foreach (var window in OwnedWindows.OfType<FramedWindow>())
            window.CloseForGood();

        OutlookController.Instance.Shutdown();
        BotController.Instance.Shutdown();

        if (ModelTradingController.Instance.Shutdown() is { } problem)
            MessageBox.Show(this, $"{problem}\n\nIts last orders are lost.", "BAnalyzer", MessageBoxButton.OK,
                MessageBoxImage.Warning);
    }

    /// <summary>
    /// Returns the window of the given type. It is created on the first request; after that it is only
    /// hidden when the user closes it (see <see cref="FramedWindow"/>).
    /// </summary>
    private T GetToolWindow<T>(Func<T> create) where T : FramedWindow
    {
        var window = OwnedWindows.OfType<T>().FirstOrDefault() ?? create();
        window.Owner = this;

        return window;
    }

    /// <summary>
    /// Shows the window of the given type (see <see cref="GetToolWindow{T}"/>).
    /// </summary>
    private void ShowToolWindow<T>(Func<T> create) where T : FramedWindow
    {
        var window = GetToolWindow(create);
        window.Show();

        if (window.WindowState == WindowState.Minimized)
            SystemCommands.RestoreWindow(window);

        window.Activate();
    }

    /// <summary>
    /// On click event handler of the corresponding menu item.
    /// </summary>
    private void ShowAssetAnalysisMenuItem_OnClick(object sender, RoutedEventArgs e) => ShowToolWindow(() =>
    {
        const string settingsId = "AssetAnalysisWindow";
        var settings = Settings.ExchangeSettings;

        if (!settings.ContainsKey(settingsId))
            settings[settingsId] = SetupExchangeSettings("");

        return new AssetAnalysisWindow(BinanceClientController.Client, Settings.Assets, settings[settingsId],
            _chartSyncController);
    });

    /// <summary>
    /// On click event handler of the corresponding menu item.
    /// </summary>
    private void ShowAiHelperMenuItem_OnClick(object sender, RoutedEventArgs e) => ShowToolWindow(() =>
        new AiHelperWindow(OllamaClientController.Client, BinanceClientController.Client, Settings.AiHelper,
            VerdictJournalController.Journal, ModelTradingController.Instance));

    /// <summary>
    /// On click event handler of the corresponding menu item.
    /// </summary>
    private void ShowTradeSimMenuItem_OnClick(object sender, RoutedEventArgs e) => ShowToolWindow(() =>
        new TradeSimWindow(BinanceClientController.Client, Settings.TradeSim, TradeSimController.Instance,
            BotController.Instance, ModelTradingController.Instance));

    /// <summary>
    /// On click event handler of the corresponding menu item.
    /// </summary>
    private void ShowBacktestMenuItem_OnClick(object sender, RoutedEventArgs e) => ShowToolWindow(() =>
        new BacktestWindow(BinanceClientController.Client, Settings.Backtest));

    /// <summary>
    /// Handles click of the "build cache" menu item.
    /// </summary>
    private void BuildCacheMenuItem_OnClick(object sender, RoutedEventArgs e) =>
        GetToolWindow(() => new CacheManagerWindow(BinanceClientController.Client)).ShowDialog();

    /// <summary>
    /// Handles click of the "about" menu item.
    /// </summary>
    private void AboutMenuItem_OnClick(object sender, RoutedEventArgs e)
    {
        var aboutWindow = new AboutWindow
        {
            Owner = this,
            WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        aboutWindow.ShowDialog();
    }
}