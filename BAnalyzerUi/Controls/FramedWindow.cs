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

using System.Collections;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace BAnalyzer.Controls;

/// <summary>
/// A window with the frame of the application: a header, that the window can be moved and maximized with,
/// and the buttons "minimize", "maximize" and "close".
/// </summary>
/// <remarks>
/// A window that belongs to another one is only hidden when the user closes it, by whatever means, so that nothing in it
/// is lost and it can be shown again. See <see cref="CloseForGood"/> for the way to really close it.
/// </remarks>
public class FramedWindow : Window
{
    /// <summary>
    /// Constructor.
    /// </summary>
    public FramedWindow() => SetResourceReference(StyleProperty, typeof(FramedWindow));

    /// <summary>
    /// Dependency property.
    /// </summary>
    public static readonly DependencyProperty HeaderProperty = DependencyProperty.Register(nameof(Header),
        typeof(object), typeof(FramedWindow), new PropertyMetadata(null, OnHeaderChanged));

    /// <summary>
    /// What is shown in the header beside the buttons; the title of the window if nothing is set.
    /// </summary>
    public object Header
    {
        get => GetValue(HeaderProperty);
        set => SetValue(HeaderProperty, value);
    }

    /// <summary>
    /// Makes the header a part of the window, so that bindings and resources are found from there.
    /// </summary>
    private static void OnHeaderChanged(DependencyObject sender, DependencyPropertyChangedEventArgs e)
    {
        var window = (FramedWindow)sender;
        window.RemoveLogicalChild(e.OldValue);
        window.AddLogicalChild(e.NewValue);
    }

    /// <inheritdoc/>
    protected override IEnumerator LogicalChildren =>
        new[] { Header, Content }.Where(x => x != null).GetEnumerator();

    /// <summary>
    /// Determines whether the header has the button "minimize".
    /// </summary>
    public bool HasMinimizeButton { get; set; } = true;

    /// <summary>
    /// "True" if the window can be maximized.
    /// </summary>
    private bool CanMaximize => ResizeMode is ResizeMode.CanResize or ResizeMode.CanResizeWithGrip;

    /// <inheritdoc/>
    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();

        if (GetTemplateChild("HeaderPanel") is UIElement header)
            header.MouseLeftButtonDown += Header_OnMouseLeftButtonDown;

        SetUpButton("MinimizeButton", HasMinimizeButton, () => WindowState = WindowState.Minimized);
        SetUpButton("MaximizeButton", CanMaximize, ToggleMaximized);
        SetUpButton("CloseButton", true, CloseByUser);
    }

    /// <summary>
    /// Connects a button of the header with its action or hides the button if it is not available.
    /// </summary>
    private void SetUpButton(string name, bool isAvailable, Action action)
    {
        if (GetTemplateChild(name) is not Button button)
            return;

        button.Visibility = isAvailable ? Visibility.Visible : Visibility.Collapsed;
        button.Click += (_, _) => action();
    }

    /// <summary>
    /// Switches the window between the maximized and the normal state.
    /// </summary>
    private void ToggleMaximized() =>
        WindowState = WindowState == WindowState.Normal ? WindowState.Maximized : WindowState.Normal;

    /// <summary>
    /// Header left mouse button click event handler.
    /// </summary>
    private void Header_OnMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2 && CanMaximize)
            ToggleMaximized();
        else if (Mouse.LeftButton == MouseButtonState.Pressed) // may have been released already
            DragMove();
    }

    /// <summary>
    /// Closes the window on behalf of the user or, if it belongs to another one, hides it.
    /// </summary>
    protected virtual void CloseByUser()
    {
        if (Owner == null)
        {
            Close();
            return;
        }

        // Otherwise Windows may bring another program to the front, e.g. after a dialog of this window.
        if (IsActive)
            Owner.Activate();

        Hide();
    }

    private bool _closesForGood;

    /// <summary>
    /// Closes the window so that it can't be shown again.
    /// </summary>
    public void CloseForGood()
    {
        _closesForGood = true;
        Close();
    }

    /// <summary>
    /// Makes the other means of closing (e.g. "Alt+F4") do the same as the button of the header.
    /// </summary>
    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);

        if (Owner == null || _closesForGood || e.Cancel)
            return;

        e.Cancel = true;

        // A window can't be hidden while it is closing. It is not visible anymore if it has been closed
        // nevertheless, which happens together with its owner.
        Dispatcher.BeginInvoke(() =>
        {
            if (IsVisible)
                CloseByUser();
        });
    }
}
