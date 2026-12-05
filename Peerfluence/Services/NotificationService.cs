using System;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using Avalonia.Threading;
using Peerfluence.Properties;
using Peerfluence.Theme.Controls;

namespace Peerfluence.Services;

public sealed class NotificationService : INotificationService
{
    private readonly IToastManager _toastManager;

    /// <summary>How many failures each merged toast stands for besides its own.</summary>
    private readonly ConditionalWeakTable<Toast, StrongBox<int>> _earlier = [];

    public NotificationService(IToastManager toastManager)
    {
        _toastManager = toastManager;
    }

    /// <summary>
    /// Shows a notification, from whichever thread happens to have something to say.
    /// </summary>
    /// <remarks>
    /// The marshalling is here rather than at the call sites. Most of them are hosted services -
    /// a torrent finishing, a completion action failing - which have no reason to know that saying
    /// so touches the interface, and a contract of "call me only from the UI thread" would be ten
    /// chances to forget.
    /// </remarks>
    public void Publish(NotificationItem notification, TimeSpan? autoDismiss = null)
    {
        ArgumentNullException.ThrowIfNull(notification);

        Dispatcher.UIThread.Post(() => Show(notification, autoDismiss));
    }

    /// <summary>
    /// Queues the toast. Must be on the UI thread.
    /// </summary>
    /// <remarks>
    /// <see cref="ToastManager"/> verifies this for itself, so a lost Post is an exception on the
    /// first notification in every build rather than a collection mutated from a background thread
    /// that misbehaves for somebody else, later, occasionally.
    /// </remarks>
    internal void Show(NotificationItem notification, TimeSpan? autoDismiss)
    {
        var severity = notification.Type switch
        {
            NotificationType.Success => ToastSeverity.Success,
            NotificationType.Warning => ToastSeverity.Warning,
            NotificationType.Error => ToastSeverity.Error,
            _ => ToastSeverity.Information,
        };

        // A failure stays until dismissed, so the same failure again - three downloads finishing with
        // the same broken action - used to stack one toast per download. It replaces the one already
        // there instead, keeping the latest details and counting the rest.
        // Counted as earlier failures, not as more of the same: they share a title, and the title can
        // cover more than one cause.
        var earlier = 0;
        if (severity == ToastSeverity.Error
            && _toastManager.Toasts.LastOrDefault(toast => toast.IsError && toast.Title == notification.Title) is { } previous)
        {
            earlier = 1 + (_earlier.TryGetValue(previous, out var count) ? count.Value : 0);
            _toastManager.Dismiss(previous);
        }

        var shown = new Toast
        {
            Title = notification.Title,
            Message = notification.Message,
            Footnote = earlier > 0 ? string.Format(CultureInfo.CurrentCulture, Resources.Notification_EarlierFailures, earlier) : null,
            Severity = severity,
            Clicked = notification.OnClick,
        };
        if (earlier > 0)
        {
            _earlier.Add(shown, new StrongBox<int>(earlier));
        }

        _toastManager.Show(shown, autoDismiss);
    }
}
