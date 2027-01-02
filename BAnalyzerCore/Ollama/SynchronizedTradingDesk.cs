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

using BAnalyzerCore.TradeSim;

namespace BAnalyzerCore.Ollama;

/// <summary>
/// Takes the calls of the tools, which run on any thread, to the one thread the given desk may be used from.
/// </summary>
/// <param name="desk">The desk.</param>
/// <param name="context">Runs code on its thread.</param>
public sealed class SynchronizedTradingDesk(ITradingDesk desk, SynchronizationContext context) : ITradingDesk
{
    /// <inheritdoc/>
    public TradingMode Mode => desk.Mode;

    /// <inheritdoc/>
    public TradingRules Rules => desk.Rules;

    /// <inheritdoc/>
    public Task<(ModelAccountView Account, string Problem)> GetAccountAsync(CancellationToken ct) =>
        RunAsync(() => desk.GetAccountAsync(ct), ct);

    /// <inheritdoc/>
    public Task<OrderOutcome> PlaceOrderAsync(string symbol, TradeSide side, int percent, string reason,
        CancellationToken ct) => RunAsync(() => desk.PlaceOrderAsync(symbol, side, percent, reason, ct), ct);

    /// <summary>
    /// Runs the given call on the thread of the desk, unless it was given up before its turn came.
    /// </summary>
    private Task<T> RunAsync<T>(Func<Task<T>> call, CancellationToken ct)
    {
        var result = new TaskCompletionSource<Task<T>>(TaskCreationOptions.RunContinuationsAsynchronously);
        context.Post(_ =>
        {
            try
            {
                ct.ThrowIfCancellationRequested();
                result.SetResult(call());
            }
            catch (Exception e)
            {
                result.SetException(e);
            }
        }, null);

        return result.Task.Unwrap();
    }
}
