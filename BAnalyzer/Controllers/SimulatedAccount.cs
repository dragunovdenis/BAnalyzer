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

using BAnalyzerCore.Bots;
using BAnalyzerCore.TradeSim;

namespace BAnalyzer.Controllers;

/// <summary>
/// A simulated account the Trade Simulator can show: that of the user, of a bot or of a model of the AI Helper.
/// </summary>
public interface ISimulatedAccount
{
    /// <summary>
    /// The account.
    /// </summary>
    TradeSimulator Simulator { get; }

    /// <summary>
    /// The bot that trades in the account, or "null" if it is not the account of a bot.
    /// </summary>
    RunningBot Bot => null;

    /// <summary>
    /// The account of the model that trades in it, or "null" if it is not the account of a model.
    /// </summary>
    ModelAccount ModelAccount => null;

    /// <summary>
    /// "True" if it is the account of the user.
    /// </summary>
    bool IsOwn => Bot == null && ModelAccount == null;

    /// <summary>
    /// Message of the last failed save or "null" if the last save succeeded.
    /// </summary>
    string LastSaveError { get; }

    /// <summary>
    /// Raised after the account has changed and the change has been (attempted to be) saved.
    /// </summary>
    event EventHandler Updated;

    /// <summary>
    /// Returns the warning produced when the account was loaded (if any), only once.
    /// </summary>
    string TakeLoadWarning();

    /// <summary>
    /// Saves the account if the last attempt to do so failed.
    /// </summary>
    void Flush();
}

/// <summary>
/// The account of a bot. Only the bot trades in it, and the <see cref="BotRunner"/> saves it.
/// </summary>
public sealed class BotAccount : ISimulatedAccount, IDisposable
{
    /// <summary>
    /// The number of trades <see cref="Updated"/> was last raised for.
    /// </summary>
    private int _tradeCount;

    /// <summary>
    /// The outcome of the last save <see cref="Updated"/> was last raised for.
    /// </summary>
    private string _saveError;

    /// <summary>
    /// Constructor.
    /// </summary>
    public BotAccount(RunningBot bot)
    {
        Bot = bot ?? throw new ArgumentNullException(nameof(bot));
        (_tradeCount, _saveError) = (Simulator.Trades.Count, LastSaveError);
        bot.Changed += Bot_Changed;
    }

    /// <inheritdoc/>
    public RunningBot Bot { get; }

    /// <inheritdoc/>
    public TradeSimulator Simulator => Bot.Simulator;

    /// <inheritdoc/>
    public string LastSaveError => Bot.SaveError;

    /// <inheritdoc/>
    public event EventHandler Updated;

    /// <inheritdoc/>
    public string TakeLoadWarning() => null;

    /// <inheritdoc/>
    public void Flush() {}

    /// <summary>
    /// Stops following the bot.
    /// </summary>
    public void Dispose() => Bot.Changed -= Bot_Changed;

    /// <summary>
    /// Handles changes of the bot, which are mostly changes of the price.
    /// </summary>
    private void Bot_Changed(object sender, EventArgs e)
    {
        if (_tradeCount == Simulator.Trades.Count && _saveError == LastSaveError)
            return;

        (_tradeCount, _saveError) = (Simulator.Trades.Count, LastSaveError);
        Updated?.Invoke(this, EventArgs.Empty);
    }
}

/// <summary>
/// The account of a model of the AI Helper. Only the model trades in it, and the <see cref="ModelTradingController"/>
/// saves it.
/// </summary>
public sealed class ModelSimulatedAccount : ISimulatedAccount, IDisposable
{
    /// <summary>
    /// Owns the account.
    /// </summary>
    private readonly ModelTradingController _controller;

    /// <summary>
    /// Constructor.
    /// </summary>
    public ModelSimulatedAccount(ModelAccount account, ModelTradingController controller)
    {
        ModelAccount = account ?? throw new ArgumentNullException(nameof(account));
        _controller = controller ?? throw new ArgumentNullException(nameof(controller));
        account.Changed += Account_Changed;
    }

    /// <inheritdoc/>
    public ModelAccount ModelAccount { get; }

    /// <inheritdoc/>
    public TradeSimulator Simulator => ModelAccount.Simulator;

    /// <inheritdoc/>
    public string LastSaveError => ModelAccount.SaveError;

    /// <inheritdoc/>
    public event EventHandler Updated;

    /// <inheritdoc/>
    public string TakeLoadWarning() => null;

    /// <inheritdoc/>
    public void Flush() => _controller.Flush(ModelAccount);

    /// <summary>
    /// Stops following the account.
    /// </summary>
    public void Dispose() => ModelAccount.Changed -= Account_Changed;

    /// <summary>
    /// Handles changes of the account.
    /// </summary>
    private void Account_Changed(object sender, EventArgs e) => Updated?.Invoke(this, EventArgs.Empty);
}
