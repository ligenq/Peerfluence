using System.Collections.ObjectModel;
using System.Globalization;
using Peerfluence.Core;
using Peerfluence.Services;
using Peerfluence.Theme.Controls;

namespace Peerfluence.Tests.Services;

/// <summary>
/// The list of notifications the window shows.
/// </summary>
public sealed class NotificationServiceTests
{
    [Fact]
    public void PublishingNothing_IsRejectedRatherThanStored()
    {
        var sut = new NotificationService(Substitute.For<IToastManager>());

        Assert.Throws<ArgumentNullException>(() => sut.Publish(null!));
    }

    /// <summary>
    /// A failure stays until dismissed, so three downloads finishing with the same broken action
    /// stacked three toasts. The latest replaces the one already there, and counts the others.
    /// </summary>
    [Fact]
    public void TheSameFailureAgain_ReplacesTheToastAndCountsTheEarlierOnes()
    {
        var (sut, toasts) = Service();

        sut.Show(new NotificationItem("Completion action failed", "Not run for A", NotificationType.Error), null);
        sut.Show(new NotificationItem("Completion action failed", "Not run for B", NotificationType.Error), null);
        sut.Show(new NotificationItem("Completion action failed", "Not run for C", NotificationType.Error), null);

        var toast = Assert.Single(toasts);
        Assert.Equal("Not run for C", toast.Message);
        // Apart from the message and quieter: a note about it, not part of it.
        Assert.Equal(string.Format(CultureInfo.CurrentCulture, Peerfluence.Properties.Resources.Notification_EarlierFailures, 2), toast.Footnote);
    }

    [Fact]
    public void DifferentFailures_EachKeepTheirOwnToast()
    {
        var (sut, toasts) = Service();

        sut.Show(new NotificationItem("Completion action failed", "Not run for A", NotificationType.Error), null);
        sut.Show(new NotificationItem("Could not save the session", "Disk full", NotificationType.Error), null);

        Assert.Equal(2, toasts.Count);
    }

    /// <summary>News that something worked passes on its own, so there is nothing to merge.</summary>
    [Fact]
    public void Successes_AreNotMerged()
    {
        var (sut, toasts) = Service();

        sut.Show(new NotificationItem("Download finished", "A", NotificationType.Success), TimeSpan.FromSeconds(10));
        sut.Show(new NotificationItem("Download finished", "B", NotificationType.Success), TimeSpan.FromSeconds(10));

        Assert.Equal(2, toasts.Count);
    }

    private static (NotificationService Sut, ObservableCollection<Toast> Toasts) Service()
    {
        var toasts = new ObservableCollection<Toast>();
        var manager = Substitute.For<IToastManager>();
        manager.Toasts.Returns(toasts);
        manager.When(m => m.Show(Arg.Any<Toast>(), Arg.Any<TimeSpan?>())).Do(call => toasts.Add(call.Arg<Toast>()));
        manager.When(m => m.Dismiss(Arg.Any<Toast>())).Do(call => toasts.Remove(call.Arg<Toast>()));
        return (new NotificationService(manager), toasts);
    }
}
