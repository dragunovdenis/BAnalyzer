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

using System.Globalization;
using BAnalyzer.DataStructures;
using BAnalyzerCore.Ollama;
using BAnalyzerCore.TradeSim;

namespace BAnalyzer.Utils;

/// <summary>
/// The explanations behind the "?" buttons of the AI Helper.
/// </summary>
public static class AiHelperHelp
{
    /// <summary>
    /// The limits of the trading the program begins with.
    /// </summary>
    private static readonly TradingRules Defaults = new();

    /// <summary>
    /// How long an order waits for the user.
    /// </summary>
    private static readonly string Minutes =
        TradingDesk.DefaultConfirmationTimeout.TotalMinutes.ToString("0", CultureInfo.InvariantCulture);

    /// <summary>The view of what the outlooks of the models have been worth.</summary>
    public static HelpTopic TrackRecord { get; } = new("Track record",
        "Every outlook the helper states in the form the program can read is recorded with the model, the time " +
        "and the price of the coin at that moment. When the time the outlook was for has passed, it is scored " +
        "against what the price did. This view shows what the outlooks of each model have been worth so far.",
        new HelpSection("How an outlook is scored",
            "Up is right if the price at the end of its time is higher than it was when the outlook was stated, " +
            "down if it is lower.\n" +
            "Sideways is right if the price has moved by less than half of what the coin usually moves in such " +
            "a time. The usual move is the median size of the changes of the coin over times of that length, " +
            "before the outlook was stated. Point at a \"sideways\" in the list to see it.\n" +
            "The prices are those of Binance: the price at the moment the outlook was stated, and the closing " +
            "price of the last minute before the end of its time. If the coin was not traded then, its last " +
            "price since the outlook was stated counts; if it was not traded at all in that time, the outlook " +
            "can't be scored.\n" +
            $"An outlook for less than {VerdictFormat.MinHorizon.TotalMinutes:0} minutes is refused: the " +
            "prices of whole minutes are too coarse for it.\n" +
            "The program scores an outlook within a minute or two after its time has passed. What has come due " +
            "while the program was closed is scored when it is open again, and when this view is opened."),
        new HelpSection("The columns of the models",
            "Outlooks: all that were recorded. Pending: those whose time has not passed, or whose prices could " +
            "not be fetched yet.\n" +
            "Took a side: how many of the scored outlooks said up or down. A model that says sideways to " +
            "everything risks little and tells little.\n" +
            "Right: how many of the up and down were right.\n" +
            "\"Up\" every time: how many of the same outlooks would have been right, had the model said up " +
            "each time. This is the yardstick. In a rising market most \"up\" are right without any skill, so " +
            "compare \"Right\" with this column, not with one half.\n" +
            "Sideways right: how many of the sideways that could be judged were right.\n" +
            "Low and high confidence: the up and down again, split by how sure the model said it was: up to " +
            VerdictTrackRecord.StrongConfidence.ToString("0.0", CultureInfo.InvariantCulture) +
            " and above. If its confidence means anything, the high ones are right more often.\n" +
            "Mean gain: the average change of the price in the direction the model named. It is what following " +
            "each up and down with the same amount would have made per outlook, before fees.\n" +
            "Not usable: verdict lines that were refused, because they could not be read, contradicted " +
            "themselves or were for too short or too long a time, and outlooks that can't be scored, such as " +
            "one for a coin that is not traded on Binance. Point at such an outlook in the list to see why."),
        new HelpSection("How to read it",
            $"A share of fewer than {TrackRecordModel.FewOutlooks} outlooks says little, so it is marked " +
            $"\"(few)\" and not given in percent. Even of {TrackRecordModel.FewOutlooks} outlooks, a model that " +
            "tosses a coin gets between 6 and 14 right about 19 times in 20.\n" +
            "Outlooks are not independent. Five outlooks for five coins on one day are mostly one bet on the " +
            "market, and count as five.\n" +
            "The record says how a model did with the questions it was asked. It is no forecast of how it will " +
            "do, and no advice to trade."),
        new HelpSection("The list of outlooks",
            "Select the line of a model to see its outlooks only. Point at an outlook to see the question it " +
            "answered.\n" +
            "\"Regular run only\" leaves out the answers to your own questions, in both tables. What is left are " +
            "the outlooks of the regular run, which asks every model the same: the fairest way to compare " +
            "them.\n" +
            "\"waiting for prices\": the time has passed, but the prices could not be fetched. It is " +
            "tried again every quarter of an hour; opening the view again tries at once.\n" +
            "\"not judged\": a sideways for a coin with too little history to say what it usually moves.\n" +
            "If the exchange can't be reached, the scoring stops after a few tries and says so.\n" +
            "The outlooks can also be marked on the charts of the main window: choose a time in the box " +
            "\"Outlooks\" in the settings of a chart."),
        new HelpSection("Where it is kept",
            "In the file \"verdicts.xml\" next to the settings of the program. All conversations write to the " +
            "same record, and \"Clear context\" does not touch it."));

    /// <summary>The choices for the regular run of outlooks.</summary>
    public static HelpTopic RegularOutlooks { get; } = new("Regular outlooks",
        "Asks each of the chosen models for its outlook on the same coins over the same horizons, and records the " +
        "outlooks in the track record. So the record grows without your having to ask, and the models can be " +
        "compared by the same questions. Nothing is traded.",
        new HelpSection("What is asked",
            "One question per model and coin, which names all the horizons. Each is a conversation of its own, " +
            "with the instruction and the market data of the AI Helper, the context size you have chosen there for " +
            "the model, and medium thinking. The answers are not shown; what they state is in the track record.\n" +
            "An outlook for a coin or a horizon that was not asked for is not recorded."),
        new HelpSection("Once a day",
            "A model is asked about a coin and a horizon once a day, however often the run is started. So a run " +
            "that was stopped, or that the server interrupted, goes on where it stopped when you press \"Run " +
            "now\" again, and no model gets more outlooks than another. A run that goes on past midnight belongs to " +
            "the day it was started on.\n" +
            "An outlook that was not given in a usable form is asked for again when you press \"Run now\"."),
        new HelpSection("The daily run",
            "Switched on, the run starts by itself once a day, at the first minute from the chosen hour on at which " +
            "BAnalyzer is open. It is off until you switch it on, because it makes the Ollama server load the " +
            "models one after the other.\n" +
            "If the server can't be reached, nothing is recorded, and it is tried again every 15 minutes, for what " +
            "was not asked yet. If you stop the run, it does not start by itself again on that day.\n" +
            "A question at which the server was lost three times on a day is given up for that day, because it may " +
            "be what takes the server down. \"Run now\" asks it all the same.\n" +
            "If you change the choices after the run of the day, press \"Run now\" to have the new ones asked on " +
            "the same day."),
        new HelpSection("While it runs",
            "It goes on when you close this window. The line under the selectors of the AI Helper shows how far it " +
            "is and, afterwards, how it has ended; this window shows the details until BAnalyzer is closed. " +
            "Closing BAnalyzer stops the run; what was answered by then is recorded.\n" +
            "You can use the AI Helper meanwhile. Your question comes first: the one the run is asking is given up " +
            "and asked again after your answer."));

    /// <summary>The size of the context and how much of it is used.</summary>
    public static HelpTopic Context { get; } = new("Context",
        "The context is how much the model can keep in view at once: its instruction, the conversation and the " +
        "market data it has fetched. It is measured in tokens; a candle takes about 40 of them.",
        new HelpSection("Choosing the size",
            "The list goes up to what the selected model can handle. The choice is remembered for each model; a " +
            $"model without one starts with {ContextOption.Format(ContextOption.DefaultTokens)}. The regular " +
            "outlooks use the same sizes.\n" +
            "What a model can handle is not what the graphics card can hold: a larger context needs more memory, " +
            "and a model that no longer fits into it becomes several times slower. The AI Helper warns you when " +
            "that happens. Changing the size makes the server load the model anew.\n" +
            "\"Server default\" uses what the Ollama server is set up with. How much that is shows with the " +
            "next answer; until then the bar is empty."),
        new HelpSection("The bar",
            "It shows how much of the context the conversation occupies, and also moves while the model fetches " +
            "data. The reasoning of the model is only kept until its answer is complete, and is not included.\n" +
            $"From {ContextFill.HighPercent} % on it is yellow: the room for market data is short or used up, " +
            $"because a part of the context is kept free for the answer. From {ContextFill.FullPercent} % on it " +
            "is red. Then a line below says what you can do."),
        new HelpSection("If data did not fit",
            "A single request of the model can fill at most " +
            $"{ChatTurnRunner.MaxToolShare * 100:0} % of the context. If there is more data, the model gets the " +
            "most recent part and is told so, and so are you. This can happen while the bar is still green: then " +
            "a larger context helps, but \"Clear context\" does not.\n" +
            "If the conversation has left less room than that, the bar turns yellow, whatever it shows. Then both " +
            "help."),
        new HelpSection("Larger context or another model?",
            "If a larger size is left in the list, try it first. If the model becomes slow with it, or has no " +
            "larger one, choose a model that can have a larger context, or start over with \"Clear context\"."));

    /// <summary>The simulated trading of the models.</summary>
    public static HelpTopic Trading { get; } = new("Trading",
        "A model can trade pretend money in an account of its own. So you see not only how often its outlooks are " +
        "right, but whether following it would have paid after fees. Nothing here can place a real order, and your " +
        "own simulated account is never touched.",
        new HelpSection("The choices",
            "Off: the model can't trade and does not know of the account.\n" +
            "Ask me: every order appears above the input field, with the reason of the model. \"Execute\" lets it " +
            $"happen, \"Decline\" does not. Without an answer within {Minutes} minutes the order counts as " +
            "declined, and also if you press \"Terminate\". Until then the model waits.\n" +
            "By itself: orders within the limits are executed at once."),
        new HelpSection("How to use it",
            "Ask for it, for example: \"Look at BTC and ETH and trade your account as you see fit\", or \"Should " +
            "you still hold what is in your account? Act on it\". A model is told to trade only if you ask for it, " +
            "and that doing nothing can be the best decision.\n" +
            "Each model has its own account, which is opened with its first order. It belongs to the model, not to " +
            "the conversation: \"Clear context\" does not touch it."),
        new HelpSection("What is executed",
            "The model names a coin, buy or sell, a percentage and a reason. The program fetches the price from " +
            "Binance and calculates the amounts; the fee is 0.1 %. If the price has moved by more than 0.5 % while " +
            "the order waited for you, it is not executed.\n" +
            "An order against the limits is refused, and the model is told what would be allowed. What was " +
            "really done is shown in a frame in the conversation, in the words of the program: believe that, not " +
            "the text of the model, should they ever differ."),
        new HelpSection("Where to see the accounts",
            "In the Trade Simulator: choose \"AI: …\" under \"Show\". There are the coins, the performance against " +
            "plain holding, the trades, and a journal with the reason of each order."),
        new HelpSection("How to judge it",
            "A few good trades are luck. It takes weeks, and several dozen trades, before the performance says " +
            "something. The orders you have confirmed or declined show your judgement as well; only \"By " +
            "itself\" shows that of the model alone."));

    /// <summary>The money of a new account.</summary>
    public static HelpTopic Capital { get; } = new("Capital",
        "The pretend money (USDT) an account gets when it is opened, which is with the first order of a model. An " +
        "account that exists keeps what it has; \"Start over…\" in the Trade Simulator opens a new one with the " +
        "capital chosen here.",
        new HelpSection("How to choose",
            "The return in percent hardly depends on it. Keep it the same for all models, so that they can be " +
            "compared."),
        new HelpSection("Values", $"Default: {Defaults.Capital:N0}.\nAllowed: {TradingRules.LowestCapital:N0} to " +
                                  $"{TradingRules.HighestCapital:N0}."));

    /// <summary>The largest purchase.</summary>
    public static HelpTopic LargestPurchase { get; } = new("Largest purchase",
        "How much of the value of the account (free USDT and coins together) a single purchase may cost at most.",
        new HelpSection("How to choose",
            "It keeps one answer from putting everything into one coin. A smaller value makes the results steadier " +
            "and slower. Sales are not limited."),
        new HelpSection("Values", $"Default: {Defaults.MaxPurchaseShare * 100:0} %.\nAllowed: 1 to 100 %."));

    /// <summary>The largest share of one coin.</summary>
    public static HelpTopic LargestShare { get; } = new("Largest share of a coin",
        "How much of the value of the account one coin may make up after a purchase. It limits what several " +
        "purchases of the same coin add up to. A coin that grows beyond it by its price is not sold.",
        new HelpSection("Values", $"Default: {Defaults.MaxCoinShare * 100:0} %.\nAllowed: 1 to 100 %."));

    /// <summary>The smallest order.</summary>
    public static HelpTopic SmallestOrder { get; } = new("Smallest order",
        "What an order must be worth at least, in USDT. Exchanges have such a limit too. Selling everything there is " +
        "of a coin is always allowed.",
        new HelpSection("Values", $"Default: {Defaults.MinOrder:0}.\nAllowed: from 1 up to the largest purchase a " +
                                  "new account allows."));

    /// <summary>The number of orders in one answer.</summary>
    public static HelpTopic OrdersPerAnswer { get; } = new("Orders per answer",
        "How many orders a model can place while it answers one question. There can be only one per coin in any " +
        "case, which also stops a model that repeats an order because it has overlooked the result.",
        new HelpSection("Values", $"Default: {Defaults.MaxOrdersPerAnswer}.\nAllowed: 1 to " +
                                  $"{TradingRules.HighestMaxOrders}."));

    /// <summary>The journal of the account of a model.</summary>
    public static HelpTopic TradingJournal { get; } = new("Journal",
        "What has become of every order of the model, the newest first: what was traded, whether you have confirmed " +
        "it, why an order was not executed, the reason the model gave, and the question it was answering.",
        new HelpSection("Start over…",
            "Gives the model a new account with the capital that is chosen in the AI Helper. The old account is kept " +
            "in the folder \"ai-accounts\\old\" next to the settings of the program, and the new one says how often " +
            "the model was started over, so that a bad result does not disappear unnoticed."),
        new HelpSection("Length",
            $"The journal keeps the last {ModelAccount.MaxJournalLength:N0} records. The trades themselves are all " +
            "kept in the account."));
}
