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

using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using BAnalyzer.Controllers;
using BAnalyzer.Utils;
using BAnalyzerCore.Ollama;
using BAnalyzerCore.TradeSim;

namespace BAnalyzer.Controls;

/// <summary>
/// Interaction logic for TradingRulesWindow.xaml: what a model of the AI Helper can do with its simulated account.
/// </summary>
public partial class TradingRulesWindow
{
    /// <summary>
    /// Where the limits are kept.
    /// </summary>
    private readonly TradingSettings _settings;

    /// <summary>
    /// What the window is for.
    /// </summary>
    public string Introduction => "What a model can do with its simulated account. The program enforces it, whatever " +
                                  "the model wants. Changes apply from the next question on.";

    /// <summary>
    /// Constructor.
    /// </summary>
    public TradingRulesWindow(TradingSettings settings)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        InitializeComponent();

        NumericTextBoxBehavior.Attach(CapitalBox, 2);
        NumericTextBoxBehavior.Attach(PurchaseBox, 2);
        NumericTextBoxBehavior.Attach(CoinBox, 2);
        NumericTextBoxBehavior.Attach(MinOrderBox, 2);
        NumericTextBoxBehavior.Attach(OrdersBox, 0);
        Show(settings.GetRules());
    }

    /// <summary>
    /// Fills the given rules in.
    /// </summary>
    private void Show(TradingRules rules)
    {
        CapitalBox.Text = DataFormatter.FormatAmount(rules.Capital, 2);
        PurchaseBox.Text = DataFormatter.FormatAmount(rules.MaxPurchaseShare * 100, 2);
        CoinBox.Text = DataFormatter.FormatAmount(rules.MaxCoinShare * 100, 2);
        MinOrderBox.Text = DataFormatter.FormatAmount(rules.MinOrder, 2);
        OrdersBox.Text = DataFormatter.FormatAmount(rules.MaxOrdersPerAnswer, 0);
    }

    /// <summary>
    /// Returns the rules as they are entered, or "null" if a field is empty.
    /// </summary>
    private TradingRules Read() =>
        NumericTextBoxBehavior.Parse(CapitalBox.Text) is { } capital &&
        NumericTextBoxBehavior.Parse(PurchaseBox.Text) is { } purchase &&
        NumericTextBoxBehavior.Parse(CoinBox.Text) is { } coin &&
        NumericTextBoxBehavior.Parse(MinOrderBox.Text) is { } minOrder &&
        NumericTextBoxBehavior.Parse(OrdersBox.Text) is { } orders
            ? new TradingRules
            {
                Capital = capital, MaxPurchaseShare = purchase / 100, MaxCoinShare = coin / 100, MinOrder = minOrder,
                // A number that does not fit is out of the allowed range anyway.
                MaxOrdersPerAnswer = (int)Math.Min(orders, int.MaxValue),
            }
            : null;

    /// <summary>
    /// "Defaults" click handler.
    /// </summary>
    private void Defaults_OnClick(object sender, RoutedEventArgs e) => Show(new TradingRules());

    /// <summary>
    /// "Save" click handler.
    /// </summary>
    private void Save_OnClick(object sender, RoutedEventArgs e)
    {
        var rules = Read();

        if ((rules == null ? "Enter a number in every field." : TradingRules.Validate(rules)) is { } problem)
        {
            ShowOutcome(null, problem);
            return;
        }

        _settings.SetRules(rules);

        try
        {
            ApplicationController.Instance.SaveSettings();
            ShowOutcome("Saved", null);
        }
        catch (Exception exception)
        {
            ShowOutcome(null, "The limits apply, but they could not be written to the disk now. It is tried again " +
                              $"when BAnalyzer is closed. {exception.Message}");
        }
    }

    /// <summary>
    /// Handles a change of a value: what was said about the former one does not hold for it.
    /// </summary>
    private void Box_OnTextChanged(object sender, TextChangedEventArgs e) => ShowOutcome(null, null);

    /// <summary>
    /// Says that the limits are saved, or what is wrong with them.
    /// </summary>
    private void ShowOutcome(string confirmation, string problem)
    {
        ConfirmationText.Text = confirmation;
        ProblemText.Text = problem;
        ProblemText.Visibility = problem != null ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>
    /// Moves the window.
    /// </summary>
    private void Header_OnMouseLeftButtonDown(object sender, MouseButtonEventArgs e) => DragMove();
}
