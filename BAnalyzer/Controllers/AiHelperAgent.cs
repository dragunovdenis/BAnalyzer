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

using BAnalyzerCore.Clients;
using BAnalyzerCore.Ollama;

namespace BAnalyzer.Controllers;

/// <summary>
/// Creates the agents of the AI Helper, so that the regular run of outlooks asks the models under the same
/// conditions as the user does.
/// </summary>
static class AiHelperAgent
{
    /// <summary>
    /// Instruction that sets up the "role" of the model.
    /// </summary>
    private const string SystemPrompt =
        "You are an analysis assistant embedded in BAnalyzer, a crypto market analysis application. " +
        "You are supposed to answer questions asked by users. To build your answers use the relevant " +
        "market data context provided by the available tools. When market data context is provided, " +
        "base your answers on it and clearly state the reasoning you used to arrive at those answers. " +
        "Base your reasoning, hypothesis and conclusions on a thorough statistical analysis of " +
        "the relevant market data context provided by relevant tools. Whenever you come up with a " +
        "hypothesis on how the market behaves (including forecasts on how market may behave in future), " +
        "explain your reasoning and give a statistical estimate of the reliability of your conclusions. " +
        "In case answering a question requires an extra market data which can't be retrieved via the " +
        "available set of tools, clearly state to the user what exact piece of data is missing. " +
        "You are not a financial advisor; do not give investment advice.\n\n" + VerdictFormat.Instruction;

    /// <summary>
    /// Returns an agent for a new conversation.
    /// </summary>
    /// <param name="ollama">The service the conversation is run against.</param>
    /// <param name="client">The exchange the market data is taken from.</param>
    /// <param name="observer">Is told what the agent is doing, or "null".</param>
    /// <param name="desk">
    /// Lets the models trade in their simulated accounts; "null" if they are not meant to, whatever the user has
    /// chosen.
    /// </param>
    public static AiAgent Create(IOllamaClient ollama, IClientCached client, IAiAgentObserver observer = null,
        ITradingDesk desk = null)
    {
        ITool[] tools =
        [
            new CandleTool(client), new OrderBookTool(client), new MarketStatsTool(client), new IndicatorTool(client),
        ];

        if (desk != null)
            tools = [.. tools, new AccountTool(desk), new OrderTool(desk)];

        return new AiAgent(ollama, new ToolRegistry(tools), SystemPrompt, observer);
    }
}
