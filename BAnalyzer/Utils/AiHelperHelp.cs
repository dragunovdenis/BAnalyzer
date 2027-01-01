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

namespace BAnalyzer.Utils;

/// <summary>
/// The explanations behind the "?" buttons of the AI Helper.
/// </summary>
public static class AiHelperHelp
{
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
            "The outlooks whose time has passed are scored when this view is opened."),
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
            "\"waiting for prices\": the time has passed, but the prices could not be fetched. Opening the " +
            "view again tries once more.\n" +
            "\"not judged\": a sideways for a coin with too little history to say what it usually moves.\n" +
            "If the exchange can't be reached, the scoring stops after a few tries and says so."),
        new HelpSection("Where it is kept",
            "In the file \"verdicts.xml\" next to the settings of the program. All conversations write to the " +
            "same record, and \"Clear context\" does not touch it."));
}
