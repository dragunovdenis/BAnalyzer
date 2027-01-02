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
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using BAnalyzer.Controllers;
using BAnalyzer.DataStructures;
using BAnalyzer.Utils;
using BAnalyzerCore.Bots;
using BAnalyzerCore.TradeSim;

namespace BAnalyzer.Controls;

/// <summary>
/// Interaction logic for BotsControl.xaml: the selector of the simulated account, the list of the bots
/// and what the selected bot has done.
/// </summary>
public partial class BotsControl
{
    /// <summary>
    /// An account in the selector.
    /// </summary>
    /// <param name="Account">The account.</param>
    /// <param name="Label">What the selector shows.</param>
    public sealed record AccountItem(ISimulatedAccount Account, string Label)
    {
        /// <inheritdoc/>
        public override string ToString() => Label;
    }

    /// <summary>
    /// A row of the journal; without a brush, the text has the color of the theme.
    /// </summary>
    public sealed record JournalRow(string Time, string Text, Brush Brush);

    /// <summary>
    /// A bot in the list. The row stays the same while the figures in it change, so that it stays selected.
    /// </summary>
    public sealed class BotRow(RunningBot bot) : ObservableObject
    {
        /// <summary>
        /// The bot.
        /// </summary>
        public RunningBot Bot { get; } = bot;

        /// <summary>
        /// The name of the bot.
        /// </summary>
        public string Name => Bot.Name;

        /// <summary>
        /// Where the bot trades.
        /// </summary>
        public string Market => $"{Bot.Symbol}, {Bot.Granularity.Name}, {Bot.Exchange}";

        /// <summary>
        /// Whether the bot trades, with a mark if something keeps it from deciding.
        /// </summary>
        public string State => (Problem != null ? "⚠ " : string.Empty) + Bot.Status;

        /// <summary>
        /// What is wrong at the moment, or "null".
        /// </summary>
        public string Problem => Bot.Problem ??
                                 (Bot.SaveError != null ? $"The bot could not be saved: {Bot.SaveError}" : null);

        /// <summary>
        /// The value of the account.
        /// </summary>
        public string Value => Bot.Value is { } value ? DataFormatter.FormatAmount(value, 2, true) : NoFigure;

        /// <summary>
        /// The return of the bot.
        /// </summary>
        public string Return => FormatPercent(Bot.Return);

        /// <summary>
        /// The return of holding the coin instead.
        /// </summary>
        public string Holding => FormatPercent(Bot.HoldingReturn);

        /// <summary>
        /// The number of trades.
        /// </summary>
        public string Trades => Bot.Simulator.Trades.Count.ToString("N0", CultureInfo.InvariantCulture);

        /// <summary>
        /// The last record of the journal.
        /// </summary>
        public string LastAction => Bot.Journal.Count > 0
            ? $"{FormatTime(Bot.Journal[^1].TimeUtc, "MM-dd HH:mm")}  {Bot.Journal[^1].Text}" : string.Empty;

        /// <summary>
        /// Shows the figures as they are now.
        /// </summary>
        public void Refresh() => OnPropertyChanged(string.Empty);
    }

    /// <summary>
    /// Shown instead of a figure that is not known.
    /// </summary>
    private const string NoFigure = "–";

    /// <summary>
    /// How often the prices the bots are valued at are updated.
    /// </summary>
    private static readonly TimeSpan PricePeriod = TimeSpan.FromSeconds(15);

    /// <summary>
    /// Updates the prices the bots are valued at.
    /// </summary>
    private readonly DispatcherTimer _priceTimer;

    /// <summary>
    /// The runner of the bots.
    /// </summary>
    private BotController _controller;

    /// <summary>
    /// Owns the accounts of the models of the AI Helper.
    /// </summary>
    private ModelTradingController _models;

    /// <summary>
    /// The exchanges.
    /// </summary>
    private IMultiExchange _client;

    /// <summary>
    /// The preferences of the Trade Simulator.
    /// </summary>
    private TradeSimSettings _settings;

    /// <summary>
    /// The runner whose bots are shown.
    /// </summary>
    private BotRunner _runner;

    /// <summary>
    /// "True" while the prices are being updated.
    /// </summary>
    private bool _isUpdatingPrices;

    /// <summary>
    /// The last record of the journal that is shown, which tells whether it has to be shown anew.
    /// </summary>
    private object _shownEntry;

    /// <summary>
    /// Constructor.
    /// </summary>
    public BotsControl()
    {
        InitializeComponent();

        _priceTimer = new DispatcherTimer { Interval = PricePeriod };
        _priceTimer.Tick += (_, _) =>
        {
            _models.Refresh();
            RefreshNotice();
            _ = UpdatePricesAsync();
        };
    }

    /// <summary>
    /// Raised after another account has been selected.
    /// </summary>
    public event EventHandler<ISimulatedAccount> AccountSelected;

    #region Bindable properties

    /// <summary>
    /// The accounts to choose from: that of the user, those of the bots and those of the models.
    /// </summary>
    public ObservableCollection<AccountItem> Accounts { get; } = new();

    /// <summary>
    /// The bots.
    /// </summary>
    public ObservableCollection<BotRow> Bots { get; } = new();

    /// <summary>
    /// The journal of the selected bot or model, the newest first.
    /// </summary>
    public ObservableCollection<JournalRow> Journal { get; } = new();

    private AccountItem _selectedAccount;

    /// <summary>
    /// The account that is shown.
    /// </summary>
    public AccountItem SelectedAccount
    {
        get => _selectedAccount;
        set
        {
            // The selector reports "null" while its list changes; an account is always shown.
            if (value == null || !SetField(ref _selectedAccount, value))
                return;

            OnPropertyChanged(nameof(SelectedBot));
            OnPropertyChanged(nameof(IsBotSelected));
            OnPropertyChanged(nameof(IsModelSelected));
            OnPropertyChanged(nameof(HasJournal));
            OnPropertyChanged(nameof(JournalHelp));
            _shownEntry = null;
            Journal.Clear();
            BotStatusLine.Show(null);
            RefreshSelectedBot();
            RefreshSelectedModel();
            AccountSelected?.Invoke(this, value.Account);
        }
    }

    /// <summary>
    /// The bot whose account is shown, or "null" if it is not the account of a bot.
    /// </summary>
    public BotRow SelectedBot
    {
        get => Bots.FirstOrDefault(x => x.Bot == Bot);
        set
        {
            if (value != null)
                SelectedAccount = Accounts.FirstOrDefault(x => x.Account.Bot == value.Bot);
        }
    }

    /// <summary>
    /// "True" if the account of a bot is shown.
    /// </summary>
    public bool IsBotSelected => Bot != null;

    /// <summary>
    /// "True" if the account of a model is shown.
    /// </summary>
    public bool IsModelSelected => Model != null;

    /// <summary>
    /// "True" if the account that is shown has a journal.
    /// </summary>
    public bool HasJournal => IsBotSelected || IsModelSelected;

    /// <summary>
    /// The explanation of the journal.
    /// </summary>
    public HelpTopic JournalHelp => IsModelSelected ? AiHelperHelp.TradingJournal : BotsHelp.Journal;

    /// <summary>
    /// "True" if the selected model can be started over.
    /// </summary>
    public bool CanStartOver => IsModelSelected && _models.Problem == null;

    /// <summary>
    /// Tool-tip of the button that starts the selected model over.
    /// </summary>
    public string StartOverToolTip => _models?.Problem ??
        "Give the model a new account; the old one is kept in a folder";

    /// <summary>
    /// "True" if there are bots.
    /// </summary>
    public bool HasBots => Bots.Count > 0;

    /// <summary>
    /// "True" if this instance of the application runs the bots.
    /// </summary>
    public bool CanRunBots => _runner != null;

    /// <summary>
    /// Tool-tip of the button that starts a bot.
    /// </summary>
    public string StartToolTip => CanRunBots
        ? "Let a bot trade by its rule, with pretend money in an account of its own" : _controller?.Problem;

    private string _notice;

    /// <summary>
    /// What is wrong with the bots or with the accounts of the models as a whole, or "null".
    /// </summary>
    public string Notice
    {
        get => _notice;
        private set
        {
            if (SetField(ref _notice, value))
                OnPropertyChanged(nameof(HasNotice));
        }
    }

    /// <summary>
    /// "True" if there is a <see cref="Notice"/>.
    /// </summary>
    public bool HasNotice => !string.IsNullOrEmpty(Notice);

    private string _description;

    /// <summary>
    /// What the selected bot is and what it is waiting for, or how the account of the selected model began.
    /// </summary>
    public string Description
    {
        get => _description;
        private set => SetField(ref _description, value);
    }

    /// <summary>
    /// "True" if the selected bot can be paused.
    /// </summary>
    public bool CanPause => Bot?.Status == BotRunStatus.Running;

    /// <summary>
    /// "True" if the selected bot can be resumed.
    /// </summary>
    public bool CanResume => Bot?.Status == BotRunStatus.Paused;

    /// <summary>
    /// "True" if the selected bot can be stopped.
    /// </summary>
    public bool CanStop => Bot != null && Bot.Status != BotRunStatus.Stopped;

    #endregion

    /// <summary>
    /// The selected bot, or "null".
    /// </summary>
    private RunningBot Bot => SelectedAccount?.Account.Bot;

    /// <summary>
    /// The account of the selected model, or "null".
    /// </summary>
    private ModelAccount Model => SelectedAccount?.Account.ModelAccount;

    /// <summary>
    /// Binds the control to the accounts; must be called once, before the control is activated.
    /// </summary>
    /// <param name="own">The account of the user.</param>
    /// <param name="controller">The runner of the bots.</param>
    /// <param name="models">Owns the accounts of the models of the AI Helper.</param>
    /// <param name="client">The exchanges.</param>
    /// <param name="settings">The preferences of the Trade Simulator.</param>
    public void Initialize(ISimulatedAccount own, BotController controller, ModelTradingController models,
        IMultiExchange client, TradeSimSettings settings)
    {
        _models = models ?? throw new ArgumentNullException(nameof(models));
        _controller = controller ?? throw new ArgumentNullException(nameof(controller));
        _client = client ?? throw new ArgumentNullException(nameof(client));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));

        Accounts.Add(new AccountItem(own ?? throw new ArgumentNullException(nameof(own)), "My account"));
        SelectedAccount = Accounts[0];
        controller.RunnerChanged += Controller_RunnerChanged;
        models.AccountsChanged += Models_AccountsChanged;
        RefreshModels();
        TakeRunner();
    }

    /// <summary>
    /// Starts updating the prices the bots are valued at.
    /// </summary>
    public void Activate()
    {
        _models.Refresh();
        TakeRunner();
        _ = UpdatePricesAsync();
        _priceTimer.Start();
    }

    /// <summary>
    /// Stops updating the prices.
    /// </summary>
    public void Deactivate() => _priceTimer.Stop();

    /// <summary>
    /// Forgets the bots; must be called when the control is not going to be shown again.
    /// </summary>
    public void Release()
    {
        Deactivate();
        _controller.RunnerChanged -= Controller_RunnerChanged;
        _models.AccountsChanged -= Models_AccountsChanged;

        if (_runner != null)
            _runner.ListChanged -= Runner_ListChanged;

        foreach (var row in Bots)
            row.Bot.Changed -= Bot_Changed;

        foreach (var account in Accounts)
            Forget(account.Account);
    }

    /// <summary>
    /// Stops following the given account of a bot or of a model.
    /// </summary>
    private void Forget(ISimulatedAccount account)
    {
        if (account.ModelAccount != null)
            account.Updated -= ModelAccount_Updated;

        (account as IDisposable)?.Dispose();
    }

    #region List

    /// <summary>
    /// Handles the appearance of the runner.
    /// </summary>
    private void Controller_RunnerChanged(object sender, EventArgs e) => TakeRunner();

    /// <summary>
    /// Shows the bots of the runner, or why there is none.
    /// </summary>
    private void TakeRunner()
    {
        if (_runner == null && _controller.Runner is { } runner)
        {
            _runner = runner;
            _runner.ListChanged += Runner_ListChanged;
            RefreshList();
        }

        RefreshNotice();
        OnPropertyChanged(nameof(CanRunBots));
        OnPropertyChanged(nameof(StartToolTip));
    }

    /// <summary>
    /// Shows what is wrong with the bots or with the accounts of the models.
    /// </summary>
    private void RefreshNotice()
    {
        string[] problems =
        [
            .. _runner != null ? _runner.LoadProblems : [_controller.Problem],
            .. _models.Problem != null ? [_models.Problem] : Array.Empty<string>(),
            .. _models.LoadProblems,
        ];
        Notice = problems.Length > 0 ? "⚠ " + string.Join(Environment.NewLine, problems) : null;
        OnPropertyChanged(nameof(CanStartOver));
        OnPropertyChanged(nameof(StartOverToolTip));
    }

    /// <summary>
    /// Handles a new or a removed bot.
    /// </summary>
    private void Runner_ListChanged(object sender, EventArgs e) => RefreshList();

    /// <summary>
    /// Brings the list and the selector in line with the bots of the runner.
    /// </summary>
    private void RefreshList()
    {
        var bots = _runner.Bots;

        // The account that is shown must not disappear from under the selector.
        if (Bot != null && !bots.Contains(Bot))
            SelectedAccount = Accounts[0];

        foreach (var row in Bots.Where(x => !bots.Contains(x.Bot)).ToArray())
        {
            row.Bot.Changed -= Bot_Changed;
            Bots.Remove(row);
            var item = Accounts.First(x => x.Account.Bot == row.Bot);
            Accounts.Remove(item);
            Forget(item.Account);
        }

        foreach (var bot in bots.Where(x => Bots.All(y => y.Bot != x)).ToArray())
        {
            bot.Changed += Bot_Changed;
            Bots.Add(new BotRow(bot));
            // The time tells two bots of the same kind on the same coin apart.
            InsertAccount(new AccountItem(new BotAccount(bot),
                $"{bot.Name} · {bot.Symbol} · {FormatTime(bot.CreatedUtc, "MM-dd HH:mm")}"));
        }

        OnPropertyChanged(nameof(HasBots));
    }

    /// <summary>
    /// Adds the given account to the selector: the bots stay before the models, which are in the order of their names.
    /// </summary>
    private void InsertAccount(AccountItem item)
    {
        var next = Accounts.FirstOrDefault(x => x.Account.ModelAccount is { } model &&
            (item.Account.ModelAccount is not { } added ||
             string.Compare(model.Model, added.Model, StringComparison.OrdinalIgnoreCase) > 0));
        Accounts.Insert(next != null ? Accounts.IndexOf(next) : Accounts.Count, item);
    }

    /// <summary>
    /// Handles a new account of a model, or another one for the same model.
    /// </summary>
    private void Models_AccountsChanged(object sender, EventArgs e) => RefreshModels();

    /// <summary>
    /// Brings the selector in line with the accounts of the models.
    /// </summary>
    private void RefreshModels()
    {
        var accounts = _models.Accounts;
        var shown = Model;

        foreach (var account in accounts.Where(x => Accounts.All(y => y.Account.ModelAccount != x)).ToArray())
        {
            var added = new ModelSimulatedAccount(account, _models);
            added.Updated += ModelAccount_Updated;
            InsertAccount(new AccountItem(added, $"AI: {account.Model}"));
        }

        // The account that is shown must not disappear from under the selector. The new one of its model takes over.
        if (shown != null && !accounts.Contains(shown))
            SelectedAccount = Accounts.FirstOrDefault(x => x.Account.ModelAccount is { } model && model != shown &&
                                                           model.Model == shown.Model) ?? Accounts[0];

        foreach (var item in Accounts.Where(x => x.Account.ModelAccount is { } model && !accounts.Contains(model))
                     .ToArray())
        {
            Accounts.Remove(item);
            Forget(item.Account);
        }
    }

    /// <summary>
    /// Handles a change of the account of a model.
    /// </summary>
    private void ModelAccount_Updated(object sender, EventArgs e)
    {
        if (sender == SelectedAccount?.Account)
            RefreshSelectedModel();
    }

    /// <summary>
    /// Handles a change of a bot.
    /// </summary>
    private void Bot_Changed(object sender, EventArgs e)
    {
        Bots.FirstOrDefault(x => x.Bot == sender)?.Refresh();

        if (sender == Bot)
            RefreshSelectedBot();
    }

    /// <summary>
    /// Updates the prices the bots are valued at.
    /// </summary>
    private async Task UpdatePricesAsync()
    {
        if (_runner == null || _isUpdatingPrices)
            return;

        _isUpdatingPrices = true;

        try
        {
            await _runner.RefreshPricesAsync();
        }
        finally
        {
            _isUpdatingPrices = false;
        }
    }

    #endregion

    #region Selected bot

    /// <summary>
    /// Shows the selected bot as it is now.
    /// </summary>
    private void RefreshSelectedBot()
    {
        OnPropertyChanged(nameof(CanPause));
        OnPropertyChanged(nameof(CanResume));
        OnPropertyChanged(nameof(CanStop));

        if (Bot is not { } bot)
            return;

        Description = $"{bot.Symbol} on {bot.Exchange}, {bot.Granularity.Name} candles · started " +
                      $"{FormatTime(bot.CreatedUtc)} with {DataFormatter.FormatAmount(bot.Capital, 8, true)} " +
                      $"{TradeSimulator.QuoteAsset} · {DescribeWait(bot)}";

        if (SelectedBot?.Problem is { } problem)
            BotStatusLine.Show("⚠ " + problem, Brushes.OrangeRed);
        else if (BotStatusLine.Text.StartsWith('⚠'))
            BotStatusLine.Show(null);

        var last = bot.Journal.LastOrDefault();

        if (ReferenceEquals(last, _shownEntry))
            return;

        _shownEntry = last;
        Journal.Clear();

        foreach (var entry in bot.Journal.Reverse())
            Journal.Add(new JournalRow(FormatTime(entry.TimeUtc, "yyyy-MM-dd HH:mm:ss"), entry.Text, entry.Kind switch
            {
                BotJournalKind.Bought => Brushes.Green,
                BotJournalKind.Sold => Brushes.Red,
                BotJournalKind.Refused or BotJournalKind.Gap => Brushes.OrangeRed,
                _ => null,
            }));
    }

    /// <summary>
    /// Shows the account of the selected model as it is now.
    /// </summary>
    private void RefreshSelectedModel()
    {
        OnPropertyChanged(nameof(CanStartOver));
        OnPropertyChanged(nameof(StartOverToolTip));

        if (Model is not { } account)
            return;

        Description = $"{account.Model} trades here when you ask it to in the AI Helper · opened " +
                      $"{FormatTime(account.CreatedUtc)} with {DataFormatter.FormatAmount(account.Capital, 8, true)} " +
                      TradeSimulator.QuoteAsset + account.Restarts switch
                      {
                          0 => string.Empty,
                          1 => " · started over once",
                          _ => $" · started over {account.Restarts} times",
                      };

        var last = account.Journal.LastOrDefault();

        if (ReferenceEquals(last, _shownEntry))
            return;

        _shownEntry = last;
        Journal.Clear();

        foreach (var record in account.Journal.Reverse())
            Journal.Add(new JournalRow(FormatTime(record.TimeUtc, "yyyy-MM-dd HH:mm:ss"),
                ModelAccountText.DescribeInFull(record), record.Kind switch
                {
                    ModelAccountEventKind.Bought => Brushes.Green,
                    ModelAccountEventKind.Sold => Brushes.Red,
                    ModelAccountEventKind.Refused or ModelAccountEventKind.Declined => Brushes.OrangeRed,
                    _ => null,
                }));
    }

    /// <summary>
    /// "Start over" click handler.
    /// </summary>
    private void StartOver_OnClick(object sender, RoutedEventArgs e)
    {
        if (Model is not { } account)
            return;

        var capital = DataFormatter.FormatAmount(_models.Settings.GetRules().Capital, 8, true);
        var answer = MessageBox.Show(Window.GetWindow(this),
            $"Give {account.Model} a new account with {capital} {TradeSimulator.QuoteAsset}? Its present account " +
            "with the coins, the trades and the journal is kept in the folder \"ai-accounts\\old\", but not shown " +
            "here any more. The new one says how often the model was started over.",
            "Trade Simulator", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);

        if (answer != MessageBoxResult.Yes)
            return;

        var problem = _models.StartOver(account);

        if (Model?.Model == account.Model)
            BotStatusLine.Show(problem != null ? "✖ " + problem : "✔ The model has a new account.",
                problem != null ? Brushes.Red : Brushes.Green);
    }

    /// <summary>
    /// Describes what the given bot is waiting for.
    /// </summary>
    private static string DescribeWait(RunningBot bot)
    {
        if (bot.Status != BotRunStatus.Running)
            return bot.Status == BotRunStatus.Paused ? "paused" : "stopped";

        if (bot.TradesAtLevel != false)
            return bot.TradesAtLevel == true ? "looks at the price every few seconds" : "getting ready";

        var next = FormatTime(bot.LastCandleUtc + 2 * bot.Granularity.Span);
        return bot.HasDecided ? $"decides next after {next}" : $"makes its first decision after {next}";
    }

    /// <summary>
    /// "Start a bot" click handler.
    /// </summary>
    private void Start_OnClick(object sender, RoutedEventArgs e)
    {
        var granularity = _client.Granularities.FirstOrDefault(x => x.Seconds == 3600);
        var window = new StartBotWindow(_controller, _client, null, _settings.Exchange, _settings.Symbol, granularity,
            0.1m) { Owner = Window.GetWindow(this) };

        if (window.ShowDialog() == true)
            SelectedBot = Bots.FirstOrDefault(x => x.Bot == window.Bot);
    }

    /// <summary>
    /// "Pause" click handler.
    /// </summary>
    private void Pause_OnClick(object sender, RoutedEventArgs e)
    {
        if (CanPause)
            _runner.Pause(Bot);
    }

    /// <summary>
    /// "Resume" click handler.
    /// </summary>
    private void Resume_OnClick(object sender, RoutedEventArgs e)
    {
        if (CanResume)
            ShowOutcome(Bot, _runner.Resume(Bot));
    }

    /// <summary>
    /// "Stop" click handler.
    /// </summary>
    private async void Stop_OnClick(object sender, RoutedEventArgs e)
    {
        if (!CanStop)
            return;

        var bot = Bot;
        bool? sell;

        // The bot goes on while the question is open: what was asked must still be what there is to decide.
        do
        {
            var coins = bot.Simulator.GetBalance(bot.Asset);
            sell = AskHowToStop(bot, coins);

            if (sell == null || !_runner.Bots.Contains(bot))
                return;

            if (bot.Simulator.GetBalance(bot.Asset) > 0 == coins > 0)
                break;
        } while (true);

        ShowOutcome(bot, await _runner.StopAsync(bot, sell.Value));
    }

    /// <summary>
    /// Asks whether to stop the given bot and to sell the given coins it holds. Returns whether to sell them,
    /// or "null" if the bot is not to be stopped.
    /// </summary>
    private bool? AskHowToStop(RunningBot bot, decimal coins)
    {
        var question = $"Stop {bot.Name} for good? It can't be resumed; its account and its journal stay.";

        if (coins == 0)
            return MessageBox.Show(Window.GetWindow(this), question, "Trade Simulator", MessageBoxButton.OKCancel,
                MessageBoxImage.Question, MessageBoxResult.Cancel) == MessageBoxResult.OK ? false : null;

        return MessageBox.Show(Window.GetWindow(this), question + Environment.NewLine + Environment.NewLine +
                $"The bot holds {DataFormatter.FormatAmount(coins, 8, true)} {bot.Asset}. Sell them now?" +
                Environment.NewLine + "Yes: sell them at the current price, so that the result of the bot is final." +
                Environment.NewLine + "No: keep them; the value of the account goes on following the price.",
                "Trade Simulator", MessageBoxButton.YesNoCancel, MessageBoxImage.Question, MessageBoxResult.Cancel) switch
            {
                MessageBoxResult.Yes => true,
                MessageBoxResult.No => false,
                _ => null,
            };
    }

    /// <summary>
    /// "Delete" click handler.
    /// </summary>
    private void Delete_OnClick(object sender, RoutedEventArgs e)
    {
        if (Bot is not { } bot)
            return;

        var answer = MessageBox.Show(Window.GetWindow(this),
            $"Delete {bot.Name} on {bot.Symbol}? Its account, its trades and its journal will be gone. " +
            "This cannot be undone.", "Trade Simulator", MessageBoxButton.YesNo, MessageBoxImage.Warning,
            MessageBoxResult.No);

        if (answer == MessageBoxResult.Yes && _runner.Bots.Contains(bot))
            ShowOutcome(bot, _runner.Delete(bot));
    }

    /// <summary>
    /// Says why a command could not be carried out ("null" if it was), if the bot is still the selected one.
    /// </summary>
    private void ShowOutcome(RunningBot bot, string problem)
    {
        if (bot == Bot)
            BotStatusLine.Show(problem != null ? "✖ " + problem : null, Brushes.Red);
    }

    #endregion

    #region Formatting

    /// <summary>
    /// Formats the given time (UTC) as local time.
    /// </summary>
    private static string FormatTime(DateTime timeUtc, string format = "yyyy-MM-dd HH:mm") =>
        timeUtc.ToLocalTime().ToString(format, CultureInfo.InvariantCulture);

    /// <summary>
    /// Formats the given fraction as percent with its sign; a missing one gives a dash.
    /// </summary>
    private static string FormatPercent(decimal? fraction) => fraction is { } value
        ? (value * 100).ToString("+0.00;-0.00;0.00", CultureInfo.InvariantCulture) + " %" : NoFigure;

    #endregion
}
