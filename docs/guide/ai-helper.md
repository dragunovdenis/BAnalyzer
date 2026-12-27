# AI Helper

[← Back to the overview](../../README.md)

**Tools → AI helper** opens a chat with a language model that can look up market data. The model runs on an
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

The model decides which data it needs and gets it from **Binance**:

* candles of any size, up to 2,000 at a time
* the order book, up to 50 orders on each side
* the statistics of the last 24 hours

The answer lists the data that was used, and **Reasoning** shows how the model came to its conclusions. You can ask follow-up questions,
because the model remembers the conversation until you press **Clear context**. **Terminate** stops an answer. An answer can be copied or
saved as text.

**Thinking** (low, medium, high) controls how much the model reasons before it answers. More thinking takes longer.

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
| Answers are slow | Open **Ollama server** at the bottom: it shows the loaded models and whether they fit into the memory of the graphics card |

> The AI Helper is a statistical analysis tool. Its predictions may never come true.
