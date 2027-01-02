//Copyright (c) 2024 Denys Dragunov, dragunovdenis@gmail.com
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

using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using BAnalyzer.Controllers;
using BAnalyzer.DataStructures;
using BAnalyzerCore.Ollama;

namespace BAnalyzer.Controls;

/// <summary>
/// Interaction logic for SettingsControl.xaml
/// </summary>
public partial class SettingsControl
{
    /// <summary>
    /// The choice that marks no outlooks.
    /// </summary>
    private static readonly OutlookHorizon NoOutlooks = new(TimeSpan.Zero, "Off");

    /// <summary>
    /// Constructor.
    /// </summary>
    public SettingsControl()
    {
        InitializeComponent();
    }

    /// <summary>
    /// Dependency property.
    /// </summary>
    public static readonly DependencyProperty OffersOutlooksProperty =
        DependencyProperty.Register(nameof(OffersOutlooks), typeof(bool), typeof(SettingsControl),
            new PropertyMetadata(false));

    /// <summary>
    /// "True" if the outlooks that are marked on the chart can be chosen.
    /// </summary>
    public bool OffersOutlooks
    {
        get => (bool)GetValue(OffersOutlooksProperty);
        set => SetValue(OffersOutlooksProperty, value);
    }

    /// <summary>
    /// The horizons of the outlooks that can be marked on the chart.
    /// </summary>
    public ObservableCollection<OutlookHorizon> OutlookChoices { get; } = [NoOutlooks];

    /// <summary>
    /// The chosen horizon of the outlooks.
    /// </summary>
    public OutlookHorizon SelectedOutlook
    {
        get => OutlookChoices.FirstOrDefault(x => x.Length == (Settings?.OutlookHorizon ?? TimeSpan.Zero));

        set
        {
            // The box has no selection for a moment while its list changes.
            if (value != null && Settings is { } settings)
                settings.OutlookHorizon = value.Length;
        }
    }

    public static readonly DependencyProperty SettingsProperty =
        DependencyProperty.Register(nameof(Settings), typeof(ExchangeSettings),
            typeof(SettingsControl), new PropertyMetadata(null, OnSettingsChanged));

    /// <summary>
    /// Settings.
    /// </summary>
    public ExchangeSettings Settings
    {
        get => (ExchangeSettings)GetValue(SettingsProperty);
        set => SetValue(SettingsProperty, value);
    }

    /// <summary>
    /// Follows the settings that are shown.
    /// </summary>
    private static void OnSettingsChanged(DependencyObject sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is not SettingsControl control)
            return;

        if (e.OldValue is ExchangeSettings oldSettings)
            oldSettings.PropertyChanged -= control.Settings_PropertyChanged;

        if (e.NewValue is ExchangeSettings newSettings)
            newSettings.PropertyChanged += control.Settings_PropertyChanged;

        control.ShowSelectedOutlook();
    }

    /// <summary>
    /// Shows the horizon of the outlooks when it has been changed, for example by another chart.
    /// </summary>
    private void Settings_PropertyChanged(object sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ExchangeSettings.OutlookHorizon))
            ShowSelectedOutlook();
    }

    /// <summary>
    /// Shows the chosen horizon of the outlooks; it is put on the list if it is not there.
    /// </summary>
    private void ShowSelectedOutlook()
    {
        if (SelectedOutlook == null)
            SetOutlookChoices([]);

        OnPropertyChanged(nameof(SelectedOutlook));
    }

    /// <summary>
    /// Offers the horizons of the outlooks that are recorded for the coin of the chart now.
    /// </summary>
    private void OutlookBox_OnDropDownOpened(object sender, EventArgs e) =>
        SetOutlookChoices(VerdictJournalController.Journal.Records);

    /// <summary>
    /// Offers the horizons of the given outlooks, and the chosen one in any case. The choices that stay are not
    /// touched, so the box keeps its selection.
    /// </summary>
    private void SetOutlookChoices(IReadOnlyList<VerdictRecord> records)
    {
        if (Settings is not { } settings)
            return;

        OutlookHorizon[] choices =
            [NoOutlooks, .. OutlookMarks.GetHorizons(records, settings.ExchangeDescriptor, settings.OutlookHorizon)];

        foreach (var gone in OutlookChoices.Except(choices).ToArray())
            OutlookChoices.Remove(gone);

        for (var i = 0; i < choices.Length; i++)
            if (i >= OutlookChoices.Count || OutlookChoices[i] != choices[i])
                OutlookChoices.Insert(i, choices[i]);
    }
}