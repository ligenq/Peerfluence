using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;

namespace Peerfluence.Views;

public partial class SettingsView : UserControl
{
    private Window? _window;

    /// <summary>
    /// The fields whose value is acted on the moment it is saved, so a half-typed one would be acted
    /// on too: the folder the next torrent goes to, and the port and credentials the remote-control
    /// listener answers with. Typing 9092 used to move the listener to port 9, then 90, then 909.
    /// </summary>
    private readonly (Control Field, AvaloniaProperty Property)[] _committedWhenFinished;

    public SettingsView()
    {
        InitializeComponent();

        _committedWhenFinished =
        [
            (DownloadPathTextBox, TextBox.TextProperty),
            (RemotePortInput, NumericUpDown.ValueProperty),
            (RemoteUsernameTextBox, TextBox.TextProperty),
            (RemotePasswordTextBox, TextBox.TextProperty),
        ];

        // Each is handed over when it is finished rather than as it is typed. Leaving the field
        // finishes it (the bindings say so), and so do these two: Enter, which is how a value is
        // usually ended, and switching to another window, which leaves the field focused but the
        // edit plainly done.
        foreach (var (field, property) in _committedWhenFinished)
        {
            field.AddHandler(KeyDownEvent, (_, e) =>
            {
                if (e.Key is Key.Enter)
                {
                    Commit(field, property);
                }
            }, handledEventsToo: true);
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _window = TopLevel.GetTopLevel(this) as Window;
        _window?.Deactivated += OnWindowDeactivated;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _window?.Deactivated -= OnWindowDeactivated;
        _window = null;
        base.OnDetachedFromVisualTree(e);
    }

    private void OnWindowDeactivated(object? sender, EventArgs e)
    {
        foreach (var (field, property) in _committedWhenFinished)
        {
            Commit(field, property);
        }
    }

    private static void Commit(Control field, AvaloniaProperty property) =>
        BindingOperations.GetBindingExpressionBase(field, property)?.UpdateSource();
}
