using Peerfluence.Core.Config;

namespace Peerfluence.Tests.Services;

public sealed class RemoteSettingsTests
{
    [Fact]
    public void RemoteControl_IsOffUntilAskedFor()
    {
        var settings = new RemoteSettings();

        Assert.False(settings.Enabled);
        Assert.False(settings.AllowRemoteConnections);
        Assert.Equal(9091, settings.Port);
    }

    /// <summary>
    /// The one combination that must never start. Anyone who could reach the port would be able to
    /// add and delete downloads, so it is refused rather than served - and the settings screen says
    /// so while it is being typed rather than leaving it to a log nobody reads.
    /// </summary>
    [Fact]
    public void ListeningBeyondThisMachineWithoutAPassword_IsNotUsable()
    {
        var settings = new RemoteSettings { Enabled = true, AllowRemoteConnections = true };

        Assert.False(settings.IsUsable);

        settings.Username = "peerfluence";

        // A username alone lets in anyone who sends it with an empty password.
        Assert.False(settings.IsUsable);

        settings.Password = "secret";

        Assert.True(settings.IsUsable);
    }

    /// <summary>
    /// The settings screen writes as the user types, so the credentials can be cleared while a
    /// listener bound to every interface is still running. Checked per request, an empty username
    /// would then mean "no authentication" to anyone on the network.
    /// </summary>
    [Fact]
    public void ClearedCredentials_StopAListenerOpenToTheNetworkFromServing()
    {
        var settings = new RemoteSettings { Enabled = true, AllowRemoteConnections = true, Username = "peerfluence", Password = "secret" };
        Assert.True(settings.MayServe(listeningBeyondThisMachine: true));

        settings.Username = string.Empty;
        Assert.False(settings.MayServe(listeningBeyondThisMachine: true));

        settings.Username = "peerfluence";
        settings.Password = string.Empty;
        Assert.False(settings.MayServe(listeningBeyondThisMachine: true));
    }

    [Fact]
    public void ALoopbackListener_ServesWithoutCredentials()
    {
        var settings = new RemoteSettings { Enabled = true, AllowRemoteConnections = true };

        // Turning on network access later does not rebind a listener only this machine can reach.
        Assert.True(settings.MayServe(listeningBeyondThisMachine: false));
    }

    [Fact]
    public void LoopbackWithoutAPassword_IsFine()
    {
        // Nothing off this machine can reach it, which is the case the default exists for.
        var settings = new RemoteSettings { Enabled = true };

        Assert.True(settings.IsUsable);
        Assert.False(settings.RequiresAuthentication);
    }
}
