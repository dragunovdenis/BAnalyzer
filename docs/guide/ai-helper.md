# AI Helper

[← Back to the overview](../../README.md)

**Tools → AI Helper** opens a chat with a language model that can look up market data. The model runs on an
[Ollama](https://ollama.com) server of your own, so your questions are not sent to a cloud service (unless you choose a cloud model
in Ollama).

## Set it up

1. Install Ollama: <https://ollama.com/download/windows>.
2. Download a model that supports both *tools* and *thinking*, e.g. `ollama pull qwen3`. Only such models appear in the AI Helper.
3. Open the AI Helper and select the model. If the server was not running, start it and press **Retry**.

If Ollama runs on **another computer**, set the environment variable `OLLAMA_HOST` to its address, e.g. `my-pc:11434`, before
starting BAnalyzer.

## Ask a question

Use the short names of the coins, e.g. *BTC* or *ETH*. Press Enter to send the question, or Shift+Enter for a new line.

![Choosing a model and asking a question](../../Image/AI_helper_prompt.png)
![Answer of the AI Helper](../../Image/AI_helper_response.png)

*(These pictures show an earlier version, without the controls for thinking and voice.)*

Every answer ends with a note that it is not financial advice and that anyone who uses it does so at their own risk.

The model decides which data it needs and gets it from **Binance**:

* candles of any size, up to 2,000 at a time
* the order book, up to 50 orders on each side
* the statistics of the last 24 hours
* technical indicators for candles of any size, each with the reading that its usual rule gives:
  * three trend rules, which read "bullish", "bearish" or "neutral": the price against its moving average of 20 candles, that
    average against the one of 50 candles, and MACD against its signal line
  * two overbought/oversold rules, which read "overbought", "oversold" or "neutral": Bollinger Bands and RSI

The indicators are calculated by BAnalyzer from the closed candles, so they do not depend on the arithmetic of the model. They are
shown with five significant digits. The readings are mechanical rules applied to past prices, not forecasts; a strong trend is
usually "bullish" and "overbought" at the same time.

The answer lists the data that was used, and **Reasoning** shows how the model came to its conclusions. You can ask follow-up questions,
because the model remembers the conversation until you press **Clear context**. **Terminate** stops an answer. An answer can be copied or
saved as text.

**Thinking** (low, medium, high) controls how much the model reasons before it answers. More thinking takes longer.

**Context** is how much the model can keep in view at once: the conversation together with the market data it has requested. It is
measured in tokens; a candle takes about 40 of them.

* The list goes up to what the selected model can handle, and the choice is remembered for each model. 32K is the start, and a good
  one for a graphics card with 24 GB of memory. "Server default" uses what the Ollama server is configured with.
* A larger context holds more data, but needs more memory. What a model can handle is often more than fits into the graphics card,
  and then it becomes several times slower; the AI Helper warns you when that happens.
* The bar shows how much of the context is used. It also moves while the model fetches data, turns yellow from 75 % on and red from
  90 % on, and then a line below says what you can do: choose a larger context, press **Clear context**, or choose a model that can
  have a larger one.
* The model gets only as much market data as fits, and at most 40 % of the context for one request. If it asks for more candles, it
  receives the most recent ones and is told so, and the line below the bar tells you. This can happen while the bar is still green:
  then a larger context helps, but **Clear context** does not. If it is the conversation that has used up the room, the bar turns
  yellow, and both help.

## Ask for an outlook

When you ask where the price of a coin is likely to go, for example *What is your outlook for BTC for the next week?*, the answer
ends with a **verdict**, which is shown in a frame below the answer:

> Outlook for BTCUSDT over 7 days: down, confidence -0.35

* **The direction** is up, down or sideways.
* **The confidence** runs from -1 to +1. +1 means that the model is certain the price will be higher at the end of the horizon than
  it is now, -1 that it is certain it will be lower, and 0 that it sees no lean either way. It is how sure the model says it is, not
  a measured probability.
* **The horizon** is the time the outlook is for, counted from the answer: from 5 minutes to a year.

The model writes the verdict as a line of a fixed form, which BAnalyzer reads and checks. A verdict that is incomplete, out of its
ranges or contradicts itself, such as "up" with a negative confidence, is marked with ⚠ and shown with the reason. It is not to be
relied on: ask again. Point at a verdict to see the line the model wrote. **Copy** and **Save as text** keep the answer as the model wrote
it, with that line, and add the note below it.

An answer to a question about the past or the present (a price, an indicator, the order book) has no verdict.

The verdict makes answers comparable: the same question on two days, or to two models, gives two lines that can be put side by side.
The verdict itself trades nothing. Every verdict is recorded, so that you can see later what it was worth.

## See what the outlooks were worth

Press **Track record** at the top of the window. Every verdict the helper has stated is recorded there with the model, the time and
the price of the coin at that moment, and is scored when its horizon has passed:

* **Up** is right if the price at the end of the horizon is higher than it was at the answer, **down** if it is lower.
* **Sideways** is right if the price has moved by less than half of what the coin usually moves in such a time. The usual move is
  taken from the coin's own history before the answer, so "sideways" means something else for Bitcoin over an hour than for a small
  coin over a month. Point at a "sideways" in the list to see the figure.

![Track record of the AI Helper](../../Image/BAnalyzer_track_record.png)

(The outlooks of the picture are made up to show the view; the prices are real.)

The upper table has a line for each model:

| Column | What it says |
|---|---|
| **Outlooks**, **Pending** | All recorded outlooks, and those that are not scored yet |
| **Took a side** | How many of the scored outlooks said up or down. A model that calls everything sideways risks little and tells little |
| **Right** | How many of the up and down were right |
| **"Up" every time** | How many of the same outlooks would have been right had the model said "up" each time. This is the yardstick: in a rising market most "up" are right without any skill |
| **Sideways right** | How many of the sideways were right |
| **Low confidence**, **High confidence** | The up and down again, split at a confidence of 0.3. If the confidence of a model means anything, the high ones are right more often |
| **Mean gain** | The average change of the price in the direction the model named, before fees |
| **Not usable** | Verdicts marked with ⚠ in the transcript, and outlooks that can't be scored, such as one for a coin Binance does not trade |

The lower table lists the outlooks, the newest first. Select the line of a model to see its outlooks only, and point at an outlook to
see the question it answered.

How to read it:

* A share of fewer than 20 outlooks is marked "(few)" and not given in percent. Even of 20 outlooks, a model that tosses a coin gets
  between 6 and 14 right about 19 times in 20. It takes weeks of questions before the table says something.
* Compare **Right** with **"Up" every time**, not with one half.
* Outlooks are not independent: five outlooks for five coins on one day are mostly one bet on the market.
* The record says how a model did with the questions it was asked. It is no forecast and no advice to trade.

The program scores an outlook within a minute or two after its horizon has passed, with prices from Binance; what has come due while it
was closed is scored when it is open again. An outlook whose prices can't be fetched shows "waiting for prices" and is tried again every
quarter of an hour, and when the view is opened. If the coin was not traded at the end of the horizon, its last price since the answer
counts. An outlook can't be scored if the coin was not traded at all in that time or if Binance does not trade the coin; point at it
to see the reason.

The outlooks can also be [marked on the charts](charts.md#outlooks-of-the-ai-helper) of the main window.

**Regular run only** leaves out the answers to your own questions and keeps those of the regular run, which is described next.

The record is kept in the file `verdicts.xml` next to the settings of BAnalyzer. All
conversations write to it, and **Clear context** does not touch it.

## Let it ask by itself

The record says something only after many outlooks, and two models can be compared only if they were asked the same. Press **Regular…**
at the top of the window to have that done for you:

* **Models**: tick those that are to be asked.
* **Coins** and **Horizons**: what they are asked about, separated by commas. At first these are BTC, ETH and SOL over 24 hours and 7
  days.
* **Run now** asks every model about every coin and records the outlooks in the track record. The answers themselves are not shown.
  You can close the window meanwhile; the line under the selectors shows how far the run is and, afterwards, how it has ended. **Stop**
  ends it and keeps what was answered.
* Each model is asked with the context size you have chosen for it in the window of the AI Helper (32K if you have not).
* **Save** keeps the choices without starting a run.
* **Run by itself once a day** starts the run each day, at the first minute from the chosen hour on at which BAnalyzer is open. It is
  off until you switch it on, because it makes the Ollama server load the chosen models one after the other.

A model is asked about a coin and a horizon once a day, however often the run is started. So a run that was interrupted goes on where
it stopped, and no model gets more outlooks than another. If the Ollama server is switched off, nothing is recorded, and the daily run
tries again every 15 minutes. If you change the choices after the run of the day, press **Run now** to have the new ones asked on the
same day.

You can use the AI Helper during a run. Your question comes first: the one the run is asking is given up and asked again after your
answer. Nothing is traded by a run.

## Let it trade pretend money

An outlook can be right and still not be worth following: it does not say how much to buy, when to sell, and what the fees cost. So a
model can have a **simulated account of its own** and decide that itself. It is pretend money. BAnalyzer has no way to place a real
order, and your own account in the Trade Simulator is never touched.

Choose in the box **Trading** at the top of the window:

| Choice | What happens with an order of the model |
|---|---|
| **Off** | The model can't trade and does not know of the account. This is how the program begins |
| **Ask me** | The order appears above the input field with the reason of the model. Press **Execute** or **Decline**. Without an answer within 5 minutes it counts as declined, and also if you press **Terminate** |
| **By itself** | Orders within the limits are executed at once |

Then ask for it, for example:

* *Look at BTC and ETH, and trade your account as you see fit.*
* *Should you still hold what is in your account? Act on it.*
* *Buy SOL for 10 % of your cash.*

A model is told to trade only if you ask it to, and that doing nothing can be the best decision. It names a coin, buy or sell, a
percentage and a reason; the program fetches the price from Binance and calculates the amounts. What was really done is shown in a frame
below the answer, in the words of the program. Believe the frame, not the text of the model, should they ever differ.

Good to know:

* Each model has its own account. It is opened with the first order of the model and does not belong to the conversation: **Clear
  context** does not touch it.
* The fee is 0.1 %. An order you have confirmed is not executed if the price has moved by more than 0.5 % since it was shown.
* There is no credit and no betting on falling prices: a model can only sell what it holds.
* If you close the window while an order waits, it goes on waiting; open the window again to answer.
* The regular run of outlooks never trades. It waits while an order waits for you.

### Limits

**Limits…** next to the box sets what a model can do. The program enforces the limits, whatever the model wants: an order beyond them is
refused, and the model is told what would be allowed.

| Limit | At first |
|---|---|
| **Capital** of a new account | 10,000 USDT |
| **Largest purchase** | 25 % of the value of the account |
| **Largest share of a coin** after a purchase | 50 % of the value of the account |
| **Smallest order** | 10 USDT; selling everything there is of a coin is always allowed |
| **Orders per answer** | 5, and one per coin |

### See how it does

Open the [Trade Simulator](trade-simulator.md#accounts-of-the-ai-helper) and choose *AI: …* under **Show**. You see the coins, the
performance against plain holding, the trades, and a journal with the reason of every order.

A few good trades are luck. It takes weeks, and several dozen trades, before the performance says something. The orders you have confirmed or
declined show your judgement as well; only **By itself** shows that of the model alone.

## Ask by voice

If the Ollama server has a model with the *audio* capability (e.g. `lfm3-audio`) and a microphone is connected, a microphone button appears
next to **Send**:

1. Hold the button (or hold the space bar while the button is selected) and speak. The level indicator shows that you are heard.
2. Release it. Your words are turned into text and put into the input box.
3. Check the text and send it.

A recording can be up to 60 seconds long. **Voice model** and **Microphone** select what is used; choose "(none)" as the voice model to
switch voice input off.

## If something doesn't work

| Problem | What to do |
|---|---|
| "Ollama service is not available" | Start Ollama and press **Retry**; check `OLLAMA_HOST` if you use it |
| "No suitable models are available" | Download a model that supports both tools and thinking |
| No microphone button | Download an audio model and connect a microphone |
| Recording fails | Allow desktop apps to use the microphone: **Windows Settings → Privacy & security → Microphone** |
| Answers are slow | Choose a smaller **Context**. Open **Ollama server** at the bottom: it shows the loaded models and whether they fit into the memory of the graphics card |
| "The answer was cut off" | The context is full: press **Clear context** or choose a larger **Context** |
| "The model can't trade in this answer" | Another BAnalyzer was started from the same folder and uses the accounts: close one of the two |
| "… exceeds the available context size" | The conversation no longer fits into the context: press **Clear context** or choose a larger **Context** |

> The AI Helper is a statistical analysis tool. Its predictions may never come true.
