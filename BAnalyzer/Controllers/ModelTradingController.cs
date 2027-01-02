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
using BAnalyzer.DataStructures;
using BAnalyzerCore.Ollama;
using BAnalyzerCore.TradeSim;
using BAnalyzerCore.Utils;

namespace BAnalyzer.Controllers;

/// <summary>
/// Owns the simulated accounts of the models of the AI Helper and lets the models trade in them.
/// </summary>
/// <remarks>
/// All the calls must be made on the thread of the user interface, except for those of the tools, which
/// <see cref="Desk"/> takes there. The accounts belong to the folder of the application: if it is started twice from
/// the same folder, only one of the two may trade, and the other one only shows them.
/// </remarks>
public sealed class ModelTradingController
{
    /// <summary>
    /// The folder of the accounts, next to the settings of the application.
    /// </summary>
    private const string Folder = "ai-accounts";

    /// <summary>
    /// The exchange the models trade at, which is the one they get their market data from.
    /// </summary>
    private const ExchangeId Exchange = ExchangeId.Binance;

    /// <summary>
    /// Trades in the accounts.
    /// </summary>
    private TradingDesk _desk;

    /// <summary>
    /// Is kept while this instance of the application may trade.
    /// </summary>
    private FolderLock _lock;

    /// <summary>
    /// The only instance of the controller.
    /// </summary>
    public static ModelTradingController Instance { get; } = new();

    /// <summary>
    /// Private constructor to implement singleton pattern.
    /// </summary>
    private ModelTradingController()
    {
    }

    /// <summary>
    /// What the user has chosen.
    /// </summary>
    public TradingSettings Settings { get; private set; }

    /// <summary>
    /// What the tools of a model use; can be called on any thread.
    /// </summary>
    public ITradingDesk Desk { get; private set; }

    /// <summary>
    /// Asks the user to confirm an order; the token is canceled when the answer is not waited for any more. While it
    /// is "null", there is nobody to ask, and the orders count as declined.
    /// </summary>
    public Func<OrderProposal, CancellationToken, Task<bool>> Confirm { get; set; }

    /// <summary>
    /// The accounts, by the names of the models.
    /// </summary>
    public IReadOnlyList<ModelAccount> Accounts => _desk.Accounts;

    /// <summary>
    /// Why this instance of the application can't trade in the accounts, or "null" if nothing is known to be in
    /// the way.
    /// </summary>
    public string Problem { get; private set; }

    /// <summary>
    /// What is wrong with the files of the accounts that could not be read.
    /// </summary>
    public IReadOnlyList<string> LoadProblems { get; private set; } = [];

    /// <summary>
    /// Raised after <see cref="Accounts"/> has changed.
    /// </summary>
    public event EventHandler AccountsChanged;

    /// <summary>
    /// Raised after an order of the model that is answering has been dealt with.
    /// </summary>
    public event EventHandler<ModelAccountEvent> OrderRecorded;

    /// <summary>
    /// Loads the accounts; must be called once, before anything else.
    /// </summary>
    /// <param name="client">The exchanges.</param>
    /// <param name="settings">What the user has chosen.</param>
    public void Start(IMultiExchange client, TradingSettings settings)
    {
        ArgumentNullException.ThrowIfNull(client);

        if (_desk != null)
            return;

        Settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _desk = new TradingDesk(new ModelAccountFileStore(Folder), client[Exchange], Exchange.ToString(),
            (proposal, ct) => Confirm?.Invoke(proposal, ct) ?? Task.FromResult(false), TimeProvider.System)
        {
            Rules = settings.GetRules(),
        };
        _desk.AccountsChanged += (_, e) => AccountsChanged?.Invoke(this, e);
        _desk.OrderRecorded += (_, e) => OrderRecorded?.Invoke(this, e);
        Desk = new SynchronizedTradingDesk(_desk,
            new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        Refresh();
    }

    /// <summary>
    /// Gives the accounts up, so that another instance of the application can take them over. The answer that is
    /// being given must have been canceled before. Returns what could not be saved, or "null".
    /// </summary>
    public string Shutdown()
    {
        // An order that waited for the user is noted as stopped in a step that waits for this thread. It would never
        // come to that once the application has ended.
        if (_desk?.HasOpenOrder == true)
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Loaded);

        var problem = _desk != null ? EndAnswer() : null;
        _lock?.Dispose();
        _lock = null;

        return problem;
    }

    /// <summary>
    /// Tries to take the accounts over if there are any and another instance of the application had them; while it
    /// has them, shows what it has done.
    /// </summary>
    public void Refresh()
    {
        if (_lock == null && Directory.Exists(Folder))
            TakeOver();
    }

    /// <summary>
    /// Makes sure that this instance of the application is the one that trades in the accounts. Returns what keeps it
    /// from that, or "null".
    /// </summary>
    public string TakeOver()
    {
        if (_lock != null)
            return null;

        try
        {
            _lock = FolderLock.TryTake(Folder);
            Problem = _lock != null ? null
                : "The accounts of the models are in use by another BAnalyzer that was started from the same folder. " +
                  "The models can only trade there.";
        }
        catch (Exception e)
        {
            Problem = $"The accounts of the models can't be used: {e.Message}";
        }

        // What was loaded before can be outdated: the other instance has gone on trading.
        LoadProblems = _desk.LoadAccounts();

        return Problem;
    }

    /// <summary>
    /// Must be called before a model is asked a question of the user.
    /// </summary>
    /// <param name="model">The model.</param>
    /// <param name="question">The question.</param>
    /// <returns>Why the model can't trade although the user wants it to, or "null".</returns>
    public string BeginAnswer(string model, string question)
    {
        var mode = Settings.Mode;
        var problem = mode != TradingMode.Off ? TakeOver() : null;
        _desk.Rules = Settings.GetRules();
        _desk.BeginAnswer(model, question, problem == null ? mode : TradingMode.Off);

        return problem;
    }

    /// <summary>
    /// Must be called when the answer is over. Returns which account could not be saved, or "null".
    /// </summary>
    public string EndAnswer()
    {
        _desk.EndAnswer();
        return _lock != null ? _desk.FlushAll() : null;
    }

    /// <summary>
    /// Gives the model of the given account a new one. Returns why that is not possible, or "null" if it was done.
    /// </summary>
    public string StartOver(ModelAccount account)
    {
        if (TakeOver() is { } problem)
            return problem;

        _desk.Rules = Settings.GetRules();
        return _desk.StartOver(account);
    }

    /// <summary>
    /// Saves the given account if the last attempt to do so has failed.
    /// </summary>
    public void Flush(ModelAccount account)
    {
        if (_lock != null)
            _desk.Flush(account);
    }
}
