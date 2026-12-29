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
using BAnalyzer.Utils;
using BAnalyzerCore.Bots;
using BAnalyzerCore.Clients;
using BAnalyzerCore.Prediction;

namespace BAnalyzer.Controllers;

/// <summary>
/// Runs the bots of the Trade Simulator while the application is running.
/// </summary>
/// <remarks>
/// The bots belong to the folder of the application. If the application is started twice from the same folder,
/// only one of the two may run them, or both would trade the same bots: a file that is kept open tells which.
/// </remarks>
public sealed class BotController
{
    /// <summary>
    /// The folder of the bots, next to the settings of the application.
    /// </summary>
    private const string Folder = "bots";

    /// <summary>
    /// The code of Windows for a file that is in use by another process.
    /// </summary>
    private const int SharingViolation = 32;

    /// <summary>
    /// The code of Windows for a part of a file that is locked by another process.
    /// </summary>
    private const int LockViolation = 33;

    /// <summary>
    /// How often the bots are looked after.
    /// </summary>
    private static readonly TimeSpan Period = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Looks after the bots.
    /// </summary>
    private readonly DispatcherTimer _timer = new() { Interval = Period };

    /// <summary>
    /// The exchanges.
    /// </summary>
    private IMultiExchange _client;

    /// <summary>
    /// The file that is kept open while this instance of the application runs the bots.
    /// </summary>
    private FileStream _lock;

    /// <summary>
    /// The runner of the bots, or "null" while this instance of the application does not run them.
    /// </summary>
    public BotRunner Runner { get; private set; }

    /// <summary>
    /// Why there is no <see cref="Runner"/>, or "null" if there is one.
    /// </summary>
    public string Problem { get; private set; } = "The bots have not been loaded yet.";

    /// <summary>
    /// Raised after <see cref="Runner"/> has appeared.
    /// </summary>
    public event EventHandler RunnerChanged;

    /// <summary>
    /// The only instance of the controller.
    /// </summary>
    public static BotController Instance { get; } = new();

    /// <summary>
    /// Private constructor to implement singleton pattern.
    /// </summary>
    private BotController() => _timer.Tick += (_, _) => _ = TickAsync();

    /// <summary>
    /// Loads the bots and starts looking after them; must be called on the thread of the user interface.
    /// </summary>
    public void Start(IMultiExchange client)
    {
        if (_client != null)
            return;

        _client = client ?? throw new ArgumentNullException(nameof(client));
        _ = TickAsync();
        _timer.Start();
    }

    /// <summary>
    /// Saves the bots and stops looking after them.
    /// </summary>
    public void Shutdown()
    {
        _timer.Stop();
        Runner?.Shutdown();
        Runner = null;
        _lock?.Dispose();
        _lock = null;
    }

    /// <summary>
    /// Looks after the bots.
    /// </summary>
    private async Task TickAsync()
    {
        if (Runner == null && !TryCreateRunner())
            return;

        await Runner.TickAsync();
    }

    /// <summary>
    /// Takes the bots over unless another instance of the application runs them.
    /// </summary>
    private bool TryCreateRunner()
    {
        try
        {
            Directory.CreateDirectory(Folder);
            _lock ??= new FileStream(Path.Combine(Folder, ".lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite,
                FileShare.None, 1, FileOptions.DeleteOnClose);
            Runner = new BotRunner(GetClient, new HistoryStore(Path.Combine(Folder, "Cache")),
                new RunningBotFileStore(Folder), BotNetworks.Folder, TimeProvider.System);
            Problem = null;
        }
        catch (IOException e) when ((e.HResult & 0xFFFF) is SharingViolation or LockViolation)
        {
            Problem = "The bots are run by another BAnalyzer that was started from the same folder.";
            return false;
        }
        catch (Exception e)
        {
            Problem = $"The bots can't be run: {e.Message}";
            return false;
        }

        RunnerChanged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>
    /// Returns the client of the exchange with the given name, or "null" if it is not available.
    /// </summary>
    private IClientCached GetClient(string exchange) =>
        Enum.TryParse<ExchangeId>(exchange, out var id) ? _client[id] : null;
}
