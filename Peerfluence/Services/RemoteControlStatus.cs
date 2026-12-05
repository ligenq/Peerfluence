using System;
using System.Threading;

namespace Peerfluence.Services;

/// <summary>What the remote-control listener did when it last started or stopped.</summary>
public enum RemoteControlState
{
    /// <summary>Not running, because it was not asked to, or because it has stopped.</summary>
    Off,

    /// <summary>Asked to listen beyond this machine without a username and password, so refused.</summary>
    RefusedWithoutCredentials,

    /// <summary>Asked to start, but the port could not be opened.</summary>
    PortUnavailable,

    /// <summary>
    /// Asked to answer other machines, and Windows refused: that needs a URL reservation, made once
    /// by an administrator.
    /// </summary>
    NeedsUrlReservation,

    /// <summary>Running, and answering requests.</summary>
    Listening
}

/// <summary>
/// What the remote-control listener is actually doing, for the screen that configures it.
/// </summary>
/// <remarks>
/// The settings screen shows what is configured. The listener follows each save, but whether it
/// managed to - the port free, Windows willing - is only known once it has tried, and this is
/// where it says.
/// </remarks>
public interface IRemoteControlStatus
{
    RemoteControlState State { get; }

    /// <summary>The port it listens on, or tried to; 0 while <see cref="RemoteControlState.Off"/>.</summary>
    int Port { get; }

    /// <summary>Whether it is bound to every interface rather than to this machine alone.</summary>
    bool ReachableFromOtherMachines { get; }

    /// <summary>Raised on whichever thread the listener started or stopped on.</summary>
    event EventHandler? Changed;
}

/// <summary>
/// Written by the listener, read by the settings screen. A singleton of its own rather than the
/// hosted service itself, so the screen depends on what it reads and nothing else.
/// </summary>
public sealed class RemoteControlStatus : IRemoteControlStatus
{
    private readonly Lock _gate = new();

    public RemoteControlState State { get; private set; }

    public int Port { get; private set; }

    public bool ReachableFromOtherMachines { get; private set; }

    public event EventHandler? Changed;

    public void Report(RemoteControlState state, int port = 0, bool reachableFromOtherMachines = false)
    {
        lock (_gate)
        {
            State = state;
            Port = state == RemoteControlState.Off ? 0 : port;
            ReachableFromOtherMachines = state == RemoteControlState.Listening && reachableFromOtherMachines;
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }
}
