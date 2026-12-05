using System;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Peerfluence.Core.Services.Rpc;

namespace Peerfluence.Services;

/// <summary>
/// Serves the Transmission RPC endpoint over HTTP, so Sonarr, Radarr and anything else built to
/// drive a torrent client can drive this one.
///
/// <para>
/// <see cref="HttpListener"/> rather than a web framework. This is one route answering one verb, the
/// Windows build compiles ahead of time where a framework is a liability, and a desktop application
/// has no business carrying a web server it uses a hundredth of.
/// </para>
/// </summary>
public sealed class TransmissionRpcHostedService : IHostedService, IDisposable
{
    private const string Path = "/transmission/rpc";

    /// <summary>
    /// Transmission's cross-site protection, and not optional: every client implements the handshake,
    /// so a server that does not answer 409 with a session id is one they cannot talk to. It also
    /// does the job it was built for - a form posted from a web page cannot set this header.
    /// </summary>
    private const string SessionIdHeader = "X-Transmission-Session-Id";

    private readonly ITransmissionRpcHandler _handler;
    private readonly IAppSettingsService _settingsService;
    private readonly ILogger<TransmissionRpcHostedService> _logger;
    private readonly string _sessionId = Guid.NewGuid().ToString("N");

    private HttpListener? _listener;
    private CancellationTokenSource? _cts;
    private Task? _loop;

    /// <summary>
    /// What the listener was bound to when it started. The credentials are read per request, so
    /// this is what tells a cleared password on a listener open to the network apart from one on a
    /// listener only this machine can reach, in the moment before the save that rebinds it.
    /// </summary>
    private bool _listensBeyondThisMachine;

    private readonly RemoteControlStatus _status;

    /// <summary>One start or stop at a time: a save can arrive while the last one is still binding.</summary>
    private readonly SemaphoreSlim _gate = new(1, 1);

    /// <summary>What the listener was last started with, or tried to be; null before the first start.</summary>
    private ListenerShape? _applied;

    /// <summary>The settings that decide whether, where and to whom the listener answers.</summary>
    private readonly record struct ListenerShape(bool Enabled, int Port, bool BeyondThisMachine, bool Usable);

    public TransmissionRpcHostedService(
        ITransmissionRpcHandler handler,
        IAppSettingsService settingsService,
        RemoteControlStatus status,
        ILogger<TransmissionRpcHostedService> logger)
    {
        _handler = handler;
        _settingsService = settingsService;
        _status = status;
        _logger = logger;
    }

    /// <remarks>
    /// Rebound on every save that changes what it listens on, rather than at the next start. Asking
    /// for a restart meant quitting with downloads running to try a different port, and finding out
    /// only then that it was taken.
    /// </remarks>
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        _settingsService.SettingsSaved += OnSettingsSavedAsync;
        await ApplyAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        _settingsService.SettingsSaved -= OnSettingsSavedAsync;
        await _gate.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            await CloseListenerAsync().ConfigureAwait(false);
            _applied = null;
            _status.Report(RemoteControlState.Off);
        }
        finally
        {
            _gate.Release();
        }
    }

    void IDisposable.Dispose()
    {
        _settingsService.SettingsSaved -= OnSettingsSavedAsync;
        _cts?.Cancel();
        _listener?.Close();
        _cts?.Dispose();
        _cts = null;
        _listener = null;
        _loop = null;
        _gate.Dispose();
    }

    private Task OnSettingsSavedAsync(CancellationToken cancellationToken) => ApplyAsync(cancellationToken);

    /// <summary>
    /// Brings the listener in line with the settings, if they changed how it should listen. A new
    /// username or password changes nothing here: those are read per request.
    /// </summary>
    private async Task ApplyAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var settings = _settingsService.Current.Remote;
            var wanted = new ListenerShape(settings.Enabled, settings.Port, settings.AllowRemoteConnections, settings.IsUsable);
            if (_applied == wanted)
            {
                return;
            }

            await CloseListenerAsync().ConfigureAwait(false);
            _applied = wanted;
            Open(settings);
        }
        finally
        {
            _gate.Release();
        }
    }

    private void Open(RemoteSettings settings)
    {
        if (!settings.Enabled)
        {
            _status.Report(RemoteControlState.Off);
            return;
        }

        if (!settings.IsUsable)
        {
            // Listening on every interface with no password would hand anyone who can reach the port
            // the ability to add and delete downloads. Refused rather than served.
            _logger.LogWarning(
                "Remote control not started: listening beyond this machine requires a username and password.");
            _status.Report(RemoteControlState.RefusedWithoutCredentials, settings.Port);
            return;
        }

        // Loopback unless told otherwise, and the prefix is the whole of the access control at this
        // level: bound to localhost, nothing off this machine can reach it at all.
        var host = settings.AllowRemoteConnections ? "+" : "localhost";
        var prefix = $"http://{host}:{settings.Port}{Path}/";

        var listener = new HttpListener();
        try
        {
            listener.Prefixes.Add(prefix);
            listener.Start();
        }
        catch (HttpListenerException ex)
        {
            // Neither is a reason to fail startup: the rest of the application works without this.
            // Told apart, because the remedies are different: another port, or a reservation.
            _logger.LogError(ex, "Remote control could not listen on {Prefix}", prefix);
            listener.Close();
            _status.Report(
                ex.ErrorCode == AccessDenied && settings.AllowRemoteConnections
                    ? RemoteControlState.NeedsUrlReservation
                    : RemoteControlState.PortUnavailable,
                settings.Port);
            return;
        }

        _listener = listener;
        _listensBeyondThisMachine = settings.AllowRemoteConnections;
        _cts = new CancellationTokenSource();
        _loop = AcceptAsync(listener, _cts.Token);
        _status.Report(RemoteControlState.Listening, settings.Port, _listensBeyondThisMachine);
        _logger.LogInformation("Remote control listening on {Prefix}", prefix);
    }

    /// <summary>
    /// What Windows answers for a prefix on every interface that no URL reservation covers.
    /// </summary>
    private const int AccessDenied = 5;

    private async Task CloseListenerAsync()
    {
        _cts?.Cancel();
        _listener?.Close();

        if (_loop is { } loop)
        {
            try
            {
                await loop.ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Remote control loop ended with an exception while closing");
            }
        }

        _cts?.Dispose();
        _cts = null;
        _listener = null;
        _loop = null;
    }

    /// <summary>
    /// Accepts until its own listener closes. Given the listener rather than reading the field, which
    /// a rebind points at the next one while this loop is still winding down.
    /// </summary>
    private async Task AcceptAsync(HttpListener listener, CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested && listener.IsListening)
        {
            HttpListenerContext context;
            try
            {
                context = await listener.GetContextAsync().ConfigureAwait(false);
            }
            catch (Exception) when (cancellationToken.IsCancellationRequested || !listener.IsListening)
            {
                return;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Remote control failed to accept a request");
                continue;
            }

            // Not awaited: one slow client must not stop the next request being accepted.
            _ = RespondAsync(context, cancellationToken);
        }
    }

    private async Task RespondAsync(HttpListenerContext context, CancellationToken cancellationToken)
    {
        try
        {
            var settings = _settingsService.Current.Remote;

            if (Admit(settings, _listensBeyondThisMachine, context.Request.Headers["Authorization"]) is { } refusal)
            {
                context.Response.StatusCode = (int)refusal;
                if (refusal == HttpStatusCode.Unauthorized)
                {
                    context.Response.AddHeader("WWW-Authenticate", "Basic realm=\"Peerfluence\"");
                }

                context.Response.Close();
                return;
            }

            if (!string.Equals(context.Request.Headers[SessionIdHeader], _sessionId, StringComparison.Ordinal))
            {
                // The handshake: answer 409 and hand out the id, and the client repeats the request
                // with it. Every Transmission client does this without being told.
                context.Response.StatusCode = (int)HttpStatusCode.Conflict;
                context.Response.AddHeader(SessionIdHeader, _sessionId);
                context.Response.Close();
                return;
            }

            if (!string.Equals(context.Request.HttpMethod, "POST", StringComparison.OrdinalIgnoreCase))
            {
                context.Response.StatusCode = (int)HttpStatusCode.MethodNotAllowed;
                context.Response.Close();
                return;
            }

            string body;
            using (var reader = new System.IO.StreamReader(context.Request.InputStream, Encoding.UTF8))
            {
                body = await reader.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
            }

            var responseJson = await _handler.HandleAsync(body, cancellationToken).ConfigureAwait(false);
            var bytes = Encoding.UTF8.GetBytes(responseJson);

            context.Response.StatusCode = (int)HttpStatusCode.OK;
            context.Response.ContentType = "application/json";
            context.Response.ContentLength64 = bytes.Length;
            await context.Response.OutputStream.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
            context.Response.Close();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Remote control failed to answer a request");
            try
            {
                context.Response.Abort();
            }
            catch (Exception)
            {
                // The client is already gone; nothing to report to.
            }
        }
    }

    /// <summary>
    /// What a request is answered before anything it asks is looked at: refused outright, asked for
    /// credentials, or, with <see langword="null"/>, let through.
    /// </summary>
    /// <param name="listensBeyondThisMachine">What the listener was bound to when it started.</param>
    /// <param name="authorization">The request's Authorization header, if it sent one.</param>
    internal static HttpStatusCode? Admit(RemoteSettings settings, bool listensBeyondThisMachine, string? authorization)
    {
        if (!settings.MayServe(listensBeyondThisMachine))
        {
            // The credentials were cleared after this listener opened to the network. Checking them
            // as usual would now let anyone in, so nobody is until a restart rebinds it.
            return HttpStatusCode.Forbidden;
        }

        return IsAuthorised(authorization, settings) ? null : HttpStatusCode.Unauthorized;
    }

    private static bool IsAuthorised(string? header, RemoteSettings settings)
    {
        if (!settings.RequiresAuthentication)
        {
            return true;
        }

        if (header == null || !header.StartsWith("Basic ", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        string decoded;
        try
        {
            decoded = Encoding.UTF8.GetString(Convert.FromBase64String(header["Basic ".Length..].Trim()));
        }
        catch (FormatException)
        {
            return false;
        }

        var separator = decoded.IndexOf(':');
        if (separator < 0)
        {
            return false;
        }

        // Ordinal, and both halves checked: a comparison that stopped at the username would let
        // anyone in who knew it.
        return string.Equals(decoded[..separator], settings.Username, StringComparison.Ordinal) &&
               string.Equals(decoded[(separator + 1)..], settings.Password, StringComparison.Ordinal);
    }
}
