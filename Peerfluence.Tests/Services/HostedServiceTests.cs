using Microsoft.Extensions.Logging.Abstractions;
using Peerfluence.Core.Config;
using Peerfluence.Core.Services;
using Peerfluence.Services;
using Peerfluence.Services.Mcp;

namespace Peerfluence.Tests.Services;

/// <summary>
/// The opt-in exception-rate diagnostic, which is off unless an environment variable says otherwise.
/// </summary>
/// <remarks>
/// Worth pinning down precisely because of what it does when it is on: it subscribes to
/// <c>AppDomain.CurrentDomain.FirstChanceException</c>, which runs on every throw in the process.
/// Leaving that installed by accident would cost something on exactly the path it measures.
/// </remarks>
public sealed class ExceptionRateDiagnosticHostedServiceTests : IDisposable
{
    private const string EnabledVariable = "PEERFLUENCE_EXCEPTION_STATS";
    private readonly string? _original = Environment.GetEnvironmentVariable(EnabledVariable);

    [Fact]
    public async Task WithoutItsVariable_ItDoesNothingAtAll()
    {
        Environment.SetEnvironmentVariable(EnabledVariable, null);
        var sut = new ExceptionRateDiagnosticHostedService(NullLogger<ExceptionRateDiagnosticHostedService>.Instance);

        await sut.StartAsync(TestContext.Current.CancellationToken);

        // Stopping something that never started must not throw either: the host calls StopAsync
        // whether or not StartAsync did anything.
        await sut.StopAsync(TestContext.Current.CancellationToken);
        sut.Dispose();
    }

    [Fact]
    public async Task WithItsVariableSet_ItStartsAndStopsCleanly()
    {
        Environment.SetEnvironmentVariable(EnabledVariable, "1");
        var sut = new ExceptionRateDiagnosticHostedService(NullLogger<ExceptionRateDiagnosticHostedService>.Instance);

        await sut.StartAsync(TestContext.Current.CancellationToken);

        // Something for it to count, so the report path runs rather than returning early.
        try
        {
            throw new InvalidOperationException("counted");
        }
        catch (InvalidOperationException)
        {
        }

        await sut.StopAsync(TestContext.Current.CancellationToken);
        sut.Dispose();
    }

    [Fact]
    public void DisposingWithoutStarting_IsSafe()
    {
        Environment.SetEnvironmentVariable(EnabledVariable, null);
        var sut = new ExceptionRateDiagnosticHostedService(NullLogger<ExceptionRateDiagnosticHostedService>.Instance);

        sut.Dispose();
        sut.Dispose();
    }

    public void Dispose() => Environment.SetEnvironmentVariable(EnabledVariable, _original);
}

/// <summary>
/// The Transmission-compatible RPC listener, which is off until someone turns it on.
/// </summary>
public sealed class TransmissionRpcHostedServiceTests
{
    [Fact]
    public async Task WhenRemoteAccessIsOff_NoListenerIsOpened()
    {
        // The default, and the one that matters: this binds an HTTP listener on a port other
        // machines can reach, so it must stay shut until it is asked for.
        var settingsService = Substitute.For<IAppSettingsService>();
        settingsService.Current.Returns(new AppSettings { Remote = { Enabled = false } });

        var status = new RemoteControlStatus();
        var sut = new TransmissionRpcHostedService(
            Substitute.For<Peerfluence.Core.Services.Rpc.ITransmissionRpcHandler>(),
            settingsService,
            status,
            NullLogger<TransmissionRpcHostedService>.Instance);

        await sut.StartAsync(TestContext.Current.CancellationToken);
        // Said, rather than left for the settings screen to guess.
        Assert.Equal(RemoteControlState.Off, status.State);
        await sut.StopAsync(TestContext.Current.CancellationToken);
    }

    /// <summary>
    /// The settings screen writes as the user types, so the credentials can be cleared while a
    /// listener bound to every interface keeps running. Checked as usual, an empty username lets
    /// everyone in, so such a listener refuses everyone instead - right credentials or none.
    /// </summary>
    [Theory]
    [InlineData("", "")]
    [InlineData("admin", "")]
    public void AListenerOpenToTheNetwork_WhoseCredentialsWereCleared_RefusesEveryone(string username, string password)
    {
        var settings = new RemoteSettings { AllowRemoteConnections = false, Username = username, Password = password };

        Assert.Equal(System.Net.HttpStatusCode.Forbidden, TransmissionRpcHostedService.Admit(settings, listensBeyondThisMachine: true, authorization: null));
        Assert.Equal(System.Net.HttpStatusCode.Forbidden, TransmissionRpcHostedService.Admit(settings, listensBeyondThisMachine: true, Basic(username, password)));
    }

    [Fact]
    public void AListenerOnlyThisMachineCanReach_StillServesWithoutCredentials()
    {
        var settings = new RemoteSettings { Username = string.Empty, Password = string.Empty };

        Assert.Null(TransmissionRpcHostedService.Admit(settings, listensBeyondThisMachine: false, authorization: null));
    }

    [Fact]
    public void AListenerOpenToTheNetwork_AsksForCredentials_AndLetsTheRightOnesIn()
    {
        var settings = new RemoteSettings { AllowRemoteConnections = true, Username = "admin", Password = "secret" };

        Assert.Equal(System.Net.HttpStatusCode.Unauthorized, TransmissionRpcHostedService.Admit(settings, true, authorization: null));
        Assert.Equal(System.Net.HttpStatusCode.Unauthorized, TransmissionRpcHostedService.Admit(settings, true, Basic("admin", "wrong")));
        Assert.Null(TransmissionRpcHostedService.Admit(settings, true, Basic("admin", "secret")));
    }

    /// <summary>
    /// Trying another port used to mean quitting with downloads running, and finding out only on
    /// the next start whether it was free. A save now rebinds the listener, and it is reachable on
    /// the new port as soon as the save has finished.
    /// </summary>
    [Fact]
    public async Task SavingANewPort_RebindsTheListenerThere()
    {
        var (sut, settings, status, save) = Listener(enabled: true, port: FreePort());
        await sut.StartAsync(TestContext.Current.CancellationToken);
        try
        {
            Assert.Equal(RemoteControlState.Listening, status.State);
            var moved = FreePort();

            settings.Remote.Port = moved;
            await save();

            Assert.Equal(RemoteControlState.Listening, status.State);
            Assert.Equal(moved, status.Port);
            using var client = new HttpClient();
            using var response = await client.PostAsync(
                $"http://localhost:{moved}/transmission/rpc/", new StringContent("{}"), TestContext.Current.CancellationToken);
            // The session handshake: something is answering there.
            Assert.Equal(System.Net.HttpStatusCode.Conflict, response.StatusCode);
        }
        finally
        {
            await sut.StopAsync(TestContext.Current.CancellationToken);
        }
    }

    [Fact]
    public async Task SwitchingItOff_ClosesTheListenerOnTheSave()
    {
        var (sut, settings, status, save) = Listener(enabled: true, port: FreePort());
        await sut.StartAsync(TestContext.Current.CancellationToken);
        try
        {
            settings.Remote.Enabled = false;
            await save();

            Assert.Equal(RemoteControlState.Off, status.State);
        }
        finally
        {
            await sut.StopAsync(TestContext.Current.CancellationToken);
        }
    }

    /// <summary>
    /// A port something else holds is reported as such, at once, with the port it was - rather than
    /// discovered after a restart.
    /// </summary>
    [Fact]
    public async Task APortAlreadyInUse_IsReportedAsUnavailable()
    {
        var port = FreePort();
        using var squatter = new System.Net.HttpListener();
        squatter.Prefixes.Add($"http://localhost:{port}/transmission/rpc/");
        squatter.Start();
        var (sut, _, status, _) = Listener(enabled: true, port: port);

        await sut.StartAsync(TestContext.Current.CancellationToken);
        try
        {
            Assert.Equal(RemoteControlState.PortUnavailable, status.State);
            Assert.Equal(port, status.Port);
        }
        finally
        {
            await sut.StopAsync(TestContext.Current.CancellationToken);
        }
    }

    /// <summary>
    /// Credentials are read per request, so a new password changes nothing about the listener, and
    /// connected clients are not dropped for it.
    /// </summary>
    [Fact]
    public async Task ANewPassword_LeavesTheListenerAlone()
    {
        var (sut, settings, status, save) = Listener(enabled: true, port: FreePort());
        settings.Remote.Username = "admin";
        settings.Remote.Password = "old";
        await sut.StartAsync(TestContext.Current.CancellationToken);
        try
        {
            var changes = 0;
            status.Changed += (_, _) => changes++;

            settings.Remote.Password = "new";
            await save();

            Assert.Equal(0, changes);
            Assert.Equal(RemoteControlState.Listening, status.State);
        }
        finally
        {
            await sut.StopAsync(TestContext.Current.CancellationToken);
        }
    }

    /// <summary>
    /// Closing the listener is the only way to end a pending wait for the next request, and it ends
    /// it with an <see cref="ObjectDisposedException"/>. That is the loop being told to stop, so it
    /// must end there quietly - not reach the close as a failure, nor be logged as one - now that
    /// every save that moves the listener does it.
    /// </summary>
    [Fact]
    public async Task Rebinding_EndsTheOldLoopQuietly()
    {
        var log = new RecordingLogger();
        var (sut, settings, status, save) = Listener(enabled: true, port: FreePort(), log);
        await sut.StartAsync(TestContext.Current.CancellationToken);
        try
        {
            settings.Remote.Port = FreePort();
            await save();
            settings.Remote.Port = FreePort();
            await save();

            Assert.Equal(RemoteControlState.Listening, status.State);
            Assert.DoesNotContain(log.Entries, entry => entry.Exception is not null);
        }
        finally
        {
            await sut.StopAsync(TestContext.Current.CancellationToken);
        }

        Assert.DoesNotContain(log.Entries, entry => entry.Exception is not null);
    }

    private sealed class RecordingLogger : Microsoft.Extensions.Logging.ILogger<TransmissionRpcHostedService>
    {
        public System.Collections.Concurrent.ConcurrentQueue<(Microsoft.Extensions.Logging.LogLevel Level, Exception? Exception)> Entries { get; } = new();

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => true;

        public void Log<TState>(Microsoft.Extensions.Logging.LogLevel logLevel, Microsoft.Extensions.Logging.EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Entries.Enqueue((logLevel, exception));
    }

    private static (TransmissionRpcHostedService Sut, AppSettings Settings, RemoteControlStatus Status, Func<Task> Save) Listener(
        bool enabled, int port, Microsoft.Extensions.Logging.ILogger<TransmissionRpcHostedService>? logger = null)
    {
        var settings = new AppSettings { Remote = { Enabled = enabled, Port = port } };
        var settingsService = Substitute.For<IAppSettingsService>();
        settingsService.Current.Returns(settings);
        Func<CancellationToken, Task>? saved = null;
        settingsService.When(service => service.SettingsSaved += Arg.Any<Func<CancellationToken, Task>>())
            .Do(call => saved = call.Arg<Func<CancellationToken, Task>>());
        var status = new RemoteControlStatus();
        var sut = new TransmissionRpcHostedService(
            Substitute.For<Peerfluence.Core.Services.Rpc.ITransmissionRpcHandler>(),
            settingsService,
            status,
            logger ?? NullLogger<TransmissionRpcHostedService>.Instance);
        return (sut, settings, status, () => saved!(CancellationToken.None));
    }

    private static int FreePort()
    {
        var probe = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        probe.Start();
        var port = ((System.Net.IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        return port;
    }

    private static string Basic(string username, string password) =>
        "Basic " + Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes($"{username}:{password}"));
}

/// <summary>The clock that keeps scheduled bandwidth limits in force.</summary>
public sealed class BandwidthScheduleHostedServiceTests
{
    [Fact]
    public async Task Starting_AppliesTheCurrentLimitsBeforeTheFirstMinuteElapses()
    {
        var engine = Substitute.For<ITorrentEngineService>();
        var applied = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        engine.When(service => service.ApplySpeedLimits())
            .Do(_ => applied.TrySetResult());
        var sut = new BandwidthScheduleHostedService(engine, TimeProvider.System);

        await sut.StartAsync(TestContext.Current.CancellationToken);

        await applied.Task.WaitAsync(TestContext.Current.CancellationToken);
        engine.Received(1).ApplySpeedLimits();
        await sut.StopAsync(TestContext.Current.CancellationToken);
    }
}

/// <summary>
/// Where the MCP server writes the token a proxy has to present.
/// </summary>
public sealed class McpServerHostedServiceTests
{
    [Fact]
    public void TheTokenFile_SitsInTheProfileItBelongsTo()
    {
        // Beside the profile rather than in a shared location: two profiles running at once must
        // not be able to read each other's token.
        var paths = new FakePaths(
            Path.Combine("C:", "profiles", "alpha"),
            "downloads",
            "session",
            "settings.json");

        var tokenPath = McpServerHostedService.GetTokenPath(paths);

        Assert.Equal(Path.Combine(paths.AppDataDirectory, "mcp.token"), tokenPath);
    }

    private sealed record FakePaths(
        string AppDataDirectory,
        string DefaultDownloadDirectory,
        string SessionDirectory,
        string SettingsFilePath) : IAppPaths;
}
