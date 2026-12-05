using PeerSharp.Interfaces;

namespace Peerfluence.Core.Services;

public interface ITorrentEngineService : IAsyncDisposable
{
    IClientEngine Engine { get; }

    /// <summary>
    /// Whether the configured proxy cost this session DHT or uTP, because an HTTP proxy cannot
    /// carry UDP and PeerSharp refuses to send it directly.
    /// </summary>
    bool ProxyRestrictionApplied { get; }

    Task InitializeAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Pushes the current speed limits at the running engine.
    ///
    /// <para>
    /// Separate from creating the engine because these are the two settings people change while
    /// downloading - to get out of the way of a video call, and back afterwards - and restarting the
    /// engine to apply them would drop every connection. The engine re-reads them from its own loops,
    /// so this is a write rather than a restart.
    /// </para>
    /// </summary>
    void ApplySpeedLimits();

    /// <summary>Updates the streaming policy used by streams opened after this call.</summary>
    void ApplyStreamingSettings();

    /// <summary>Applies encryption preferences to future peer handshakes.</summary>
    void ApplyEncryptionSettings();

    /// <summary>Sets how far the next tracker and web seed requests are kept from local services.</summary>
    void ApplySsrfMitigation();

    Task LoadOptionalDataAsync(CancellationToken cancellationToken);

    Task ShutdownAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Waits for the disposal <see cref="ShutdownAsync"/> started, which saves the session and
    /// flushes files, to finish. Returns <see langword="false"/> if it was still running when
    /// <paramref name="timeout"/> ran out.
    /// </summary>
    /// <remarks>
    /// The host's stop has a short deadline shared by every service, and disposal carries on past it.
    /// The process ends when the entry point returns, wherever disposal has got to, so the entry
    /// point waits here first rather than lose what a slow disk had not yet been given.
    /// </remarks>
    Task<bool> WaitForShutdownAsync(TimeSpan timeout);
}
