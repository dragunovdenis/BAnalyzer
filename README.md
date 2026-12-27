A tool for crypto-market analysis:
<img width="1920" height="1087" alt="image" src="https://github.com/user-attachments/assets/fbc5c8ec-daa1-42db-8c8f-276908936e68" />

Main Menu => Tools => Asset analysis :

<img width="2560" height="1440" alt="image" src="https://github.com/user-attachments/assets/10b7588a-f50c-4bd5-8ee0-584af78490b8" />

**Ollama-based AI Helper**
Install Ollama service (https://ollama.com/download/windows), pull some models with both "tools" and "thinking" capabilities (e.g., "qwen3", "nemotron",...) and enjoy a possibility to use an **AI Helper** feature to analyze the crypto-market and build statistically backed up predictions on the future behavior of crypto assets. **Main Menu** -> **Tools** -> **AI Helper**. Use shortcut names of the coins you want to analyze in your request and AI agent will automatically fetch the data necessary for the analysis from "Binance" service. 

![AI Helper Menu](Image/AI_helper_menu.png)
![AI Helper Request](Image/AI_helper_prompt.png)
![AI Helper Response](Image/AI_helper_response.png)

The **Thinking** drop-down (low / medium / high) controls how much the model reasons before answering.

**Voice input**: if the Ollama server also has a model with "audio" capability (e.g., "lfm3-audio"), the first one is selected in the **Voice model** drop-down (choose "(none)" there to switch voice input off), and the **Microphone** drop-down lets you pick the recording device: the one you used last time, or the Windows default recording device at first. The drop-downs are hidden if there are no audio models or no microphones. A microphone button then appears next to **Send**: hold it (or hold the space bar while it is focused) and speak, then release it; a level indicator shows that the microphone picks up your voice. The recording is transcribed by the audio model and the text is placed into the input box for you to review before sending. Recordings are limited to 60 seconds. If recording fails, check that microphone access is allowed for desktop apps in Windows privacy settings. Where the models are loaded (GPU/CPU) and when they are unloaded is left up to the Ollama server. The collapsible **Ollama server** panel at the bottom of the window shows which models are loaded and how much GPU/CPU memory each of them uses.

**Disclaimer**: **AI Helper** is a statistics-based analysis tool, you are welcome to plan your investment activities based on its predictions but be aware of a risk that they may never come true.

**Trade Simulator**
**Main Menu** -> **Tools** -> **Trade Sim** opens a window where you can practise spot trading of USDT-quoted coins at live Binance or Bybit prices without risking real money.
* Choose the exchange and the coin (e.g., "BTCUSDT"); the current price is refreshed every second.
* Enter the amount either in the coin or in USDT. The field you are typing in (highlighted with a thicker border) keeps its value, and the other field is recalculated from the current price. The **Available** links fill in your whole balance.
* **Buy** and **Sell** are market orders at the latest price, which is re-fetched when you click. The trade is rejected if the price has moved by more than 0.5 % since the quote you saw, or if you don't have enough USDT (buy) or coins (sell). The buttons are disabled while the displayed price is more than 5 seconds old.
* A fee (0.1 % by default, adjustable in the account panel) is taken from the asset you receive.
* Use **Deposit** / **Withdraw** to change your USDT balance. The account panel shows all your holdings and their current value in USDT; click a holding to switch to its market. The history panel lists the trades of the selected coin.
* The account (balances, fee and trade history) is saved to `trade-sim.xml` next to `settings.xml` after every change, so you continue where you left off. **Reset…** clears the account after confirmation.

**RnnPredictor**
`RnnPredictor.exe` (built next to `BAnalyzer.exe`) is a separate application that trains a recurrent neural network to predict the **direction of the next candle** (up or down) of a USDT-quoted coin on Binance or Bybit, measures honestly how good the prediction is, and applies the network to the live market. Choose the exchange, the coin and the candle size (granularity) at the top of the window, optionally an **auxiliary coin** of the same exchange (e.g. BTCUSDT as context for an altcoin) whose price and volume data is fed to the network together with the data of the selected coin, then follow the tabs from left to right:
* **Data**: choose how much history to use (the last N candles or since a date), see how many training samples it gives, and press **Download / Update**. Only the missing candles are downloaded, and the history is kept in `RnnPredictorData\Cache` next to the executable (a regular cache folder that the Cache Manager of BAnalyzer can open).
* **Training**: set the depth (how many past candles the network sees), the hidden layers and the other hyper-parameters, and press **Train**. The history is split chronologically into training, validation and test periods; the learning curves are updated after each epoch, and **Stop** keeps the best network found so far. Save the model with an optional note.
* **Search**: looks for better hyper-parameters. Enter the ranges to try and press **Start**: many networks are trained and compared on several periods of the history, new candidates near the best ones are tried, and finally the winner and the current settings are compared on the newest part of the history, which the search has not seen. The verdict often is *no reliable difference*. The model of the winner is saved, and **Copy to Training tab** takes over the hyper-parameters. A stopped search can be continued later. The command-line program `RnnSearch.exe` does the same without the user interface; run it without arguments to see the options.
* **Validation**: the model's accuracy, log-loss and AUC on the three periods side by side with naive baselines (always predicting the more frequent direction, or repeating the last candle's direction) and a p-value that tells whether the model is better than them. The last column repeats the test metrics with the confidence corrected every month by the recent outcomes. Also a calibration diagram, a ROC curve, accuracy by confidence, an informational backtest and a chart of the test predictions (blue = correct, orange = wrong).
* **Live**: **Predict now** predicts the direction of the current candle from the closed candles before it; **Start live** does it automatically for every new candle and scores each prediction when its candle closes. The prediction card shows P(up), P(up) corrected for the recent over- or underconfidence of the model, the predicted direction, the typical move observed in the test period at the same confidence, and the time left until the candle closes. The journal (`RnnPredictorData\Journals`) keeps all predictions of a model, and a warning appears when the live accuracy becomes significantly lower than on the test period.
* **Models**: saved models (`RnnPredictorData\Models`) with their test metrics; **Load** makes a model active and switches to its exchange, coin and granularity.

The round **?** buttons next to the hyper-parameters, metrics, charts and other elements open a short explanation: what the element means and how to choose its value or read the result.

![RnnPredictor Data](Image/RnnPredictor_data.png)
![RnnPredictor Training](Image/RnnPredictor_training.png)
![RnnPredictor Validation](Image/RnnPredictor_validation.png)
![RnnPredictor Live](Image/RnnPredictor_live.png)

Note that the next-candle direction of liquid coins is close to a coin flip: a model that is right 51–53 % of the time is typical, and the Validation tab often says that a model is *not distinguishable from the naive baselines*. See `docs/rnn-predictor-design.md` for the details of the features, the training and the evaluation.

**Disclaimer**: RnnPredictor is a statistical experiment, not investment advice.







