using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Messaging;
using Material.Icons;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Peerfluence.Core.Messaging;
using Peerfluence.Properties;
using PeerSharp.Interfaces;

namespace Peerfluence.Services;

internal interface ICompletionActionRunner
{
    Task<CompletionActionResult> RunAsync(ITorrent torrent, CompletionActionSettings settings, CancellationToken cancellationToken);
}

internal sealed record CompletionActionResult(bool Started, int? ExitCode, string? Error);

internal sealed class TorrentCompletionActionHostedService : IHostedService, IDisposable
{
    private readonly IAppSettingsService _settingsService;
    private readonly ICompletionActionRunner _runner;
    private readonly INotificationService _notificationService;
    private readonly ILogger<TorrentCompletionActionHostedService> _logger;
    private readonly CancellationTokenSource _stopTokenSource = new();

    public TorrentCompletionActionHostedService(
        IAppSettingsService settingsService,
        ICompletionActionRunner runner,
        INotificationService notificationService,
        ILogger<TorrentCompletionActionHostedService> logger)
    {
        _settingsService = settingsService;
        _runner = runner;
        _notificationService = notificationService;
        _logger = logger;
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        WeakReferenceMessenger.Default.Register<TorrentAlertMessage>(this, (_, msg) => OnTorrentAlert(msg));
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        _stopTokenSource.Cancel();
        WeakReferenceMessenger.Default.Unregister<TorrentAlertMessage>(this);
        return Task.CompletedTask;
    }

    void IDisposable.Dispose()
    {
        WeakReferenceMessenger.Default.Unregister<TorrentAlertMessage>(this);
        _stopTokenSource.Dispose();
    }

    private void OnTorrentAlert(TorrentAlertMessage msg)
    {
        if (msg.Alert.Id != AlertId.TorrentFinished)
        {
            return;
        }

        var settings = _settingsService.Current.CompletionAction;
        if (!settings.Enabled || string.IsNullOrWhiteSpace(settings.ProgramPath))
        {
            return;
        }

        _ = RunAndNotifyAsync(msg.Torrent, settings, _stopTokenSource.Token);
    }

    private async Task RunAndNotifyAsync(ITorrent torrent, CompletionActionSettings settings, CancellationToken cancellationToken)
    {
        try
        {
            var result = await _runner.RunAsync(torrent, settings, cancellationToken).ConfigureAwait(false);
            if (!result.Started)
            {
                Publish(Resources.Notification_CompletionActionFailed, result.Error ?? torrent.Name, NotificationType.Error, MaterialIconKind.AlertCircleOutline);
                return;
            }

            if (result.ExitCode is 0)
            {
                Publish(Resources.Notification_CompletionActionFinished, torrent.Name, NotificationType.Success, MaterialIconKind.CheckCircleOutline);
            }
            else if (result.ExitCode is int exitCode)
            {
                Publish(Resources.Notification_CompletionActionFailed, string.Format(Resources.CompletionAction_ExitCode, torrent.Name, exitCode), NotificationType.Error, MaterialIconKind.AlertCircleOutline);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Completion action failed for {TorrentName}", torrent.Name);
            Publish(Resources.Notification_CompletionActionFailed, $"{torrent.Name}: {ex.Message}", NotificationType.Error, MaterialIconKind.AlertCircleOutline);
        }
    }

    private void Publish(string title, string message, Peerfluence.Core.NotificationType type, MaterialIconKind icon)
    {
        // A failure says what to change, often in two sentences, and nothing keeps it once it has
        // gone. So it stays until dismissed; news that something worked can pass on its own.
        var autoDismiss = type == Peerfluence.Core.NotificationType.Error ? (TimeSpan?)null : TimeSpan.FromSeconds(10);
        _notificationService.Publish(new NotificationItem(title, message, type, icon.ToString()), autoDismiss);
    }
}

internal sealed class CompletionActionRunner : ICompletionActionRunner
{
    private readonly ILogger<CompletionActionRunner> _logger;

    public CompletionActionRunner(ILogger<CompletionActionRunner> logger)
    {
        _logger = logger;
    }

    public async Task<CompletionActionResult> RunAsync(ITorrent torrent, CompletionActionSettings settings, CancellationToken cancellationToken)
    {
        var programPath = ExpandTokens(settings.ProgramPath, torrent).Trim();
        if (string.IsNullOrWhiteSpace(programPath))
        {
            return new CompletionActionResult(false, null, Resources.CompletionAction_ErrorNoProgram);
        }

        if (!File.Exists(programPath))
        {
            return new CompletionActionResult(false, null, string.Format(Resources.CompletionAction_ErrorProgramNotFound, programPath));
        }

        var arguments = ExpandTokens(settings.ArgumentsTemplate, torrent);
        var workingDirectory = ExpandTokens(settings.WorkingDirectoryTemplate, torrent).Trim();
        if (!string.IsNullOrWhiteSpace(workingDirectory) && !Directory.Exists(workingDirectory))
        {
            return new CompletionActionResult(false, null, string.Format(Resources.CompletionAction_ErrorWorkingDirectoryNotFound, workingDirectory));
        }

        var startInfo = BuildStartInfo(programPath, arguments, workingDirectory, settings.RunHidden);
        if (startInfo is null)
        {
            // Said of whichever put the character there, and which character: the action as written,
            // or the torrent whose details filled it in. Blaming the torrent for a %USERPROFILE% in
            // the template sent people looking at the wrong thing.
            return new CompletionActionResult(false, null, FindCommandScriptProblem(settings.ProgramPath, settings.ArgumentsTemplate) is { } problem
                ? string.Format(
                    problem.InProgramPath ? Resources.CompletionAction_ErrorProgramUnsafeForCommandScript : Resources.CompletionAction_ErrorArgumentsUnsafeForCommandScript,
                    torrent.Name,
                    DescribeCharacter(problem.Character))
                : string.Format(Resources.CompletionAction_ErrorUnsafeForCommandScript, torrent.Name));
        }

        using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutSource.CancelAfter(TimeSpan.FromSeconds(Math.Max(1, settings.TimeoutSeconds)));

        using var process = new Process
        {
            StartInfo = startInfo
        };

        _logger.LogInformation("Starting completion action for {TorrentName}: {ProgramPath}", torrent.Name, programPath);
        if (!process.Start())
        {
            return new CompletionActionResult(false, null, Resources.CompletionAction_ErrorCouldNotStart);
        }

        try
        {
            await process.WaitForExitAsync(timeoutSource.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            TryKill(process);
            return new CompletionActionResult(false, null, string.Format(Resources.CompletionAction_ErrorTimedOut, settings.TimeoutSeconds));
        }

        _logger.LogInformation("Completion action for {TorrentName} exited with code {ExitCode}", torrent.Name, process.ExitCode);
        return new CompletionActionResult(true, process.ExitCode, null);
    }

    internal static string ExpandTokens(string template, ITorrent torrent)
    {
        if (string.IsNullOrEmpty(template))
        {
            return string.Empty;
        }

        return template
            .Replace("{name}", torrent.Name, StringComparison.OrdinalIgnoreCase)
            .Replace("{hash}", torrent.PrimaryHash().ToHexString(), StringComparison.OrdinalIgnoreCase)
            .Replace("{downloadPath}", torrent.Files.DownloadPath, StringComparison.OrdinalIgnoreCase)
            .Replace("{totalSize}", torrent.TotalSize.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.OrdinalIgnoreCase);
    }

    /// <returns>
    /// <see langword="null"/> when the program is a command script and something to be put on its
    /// command line cannot be carried there safely.
    /// </returns>
    internal static ProcessStartInfo? BuildStartInfo(string programPath, string arguments, string workingDirectory, bool runHidden)
    {
        var extension = Path.GetExtension(programPath).ToLowerInvariant();
        var isWindowsCommandScript = OperatingSystem.IsWindows()
            && (extension.Equals(".bat", StringComparison.OrdinalIgnoreCase) || extension.Equals(".cmd", StringComparison.OrdinalIgnoreCase));

        var startInfo = extension switch
        {
            ".bat" or ".cmd" when isWindowsCommandScript => BuildWindowsCommandScriptStartInfo(programPath, arguments),
            ".ps1" when OperatingSystem.IsWindows() => BuildPowerShellScriptStartInfo(programPath, arguments),
            ".sh" when !OperatingSystem.IsWindows() => BuildShellScriptStartInfo(programPath, arguments),
            _ => BuildExecutableStartInfo(programPath, arguments)
        };

        if (startInfo is null)
        {
            return null;
        }

        startInfo.UseShellExecute = false;
        startInfo.CreateNoWindow = runHidden;

        if (runHidden)
        {
            startInfo.WindowStyle = ProcessWindowStyle.Hidden;
        }

        if (!string.IsNullOrWhiteSpace(workingDirectory))
        {
            startInfo.WorkingDirectory = workingDirectory;
        }

        return startInfo;
    }

    private static ProcessStartInfo BuildExecutableStartInfo(string programPath, string arguments)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = programPath
        };

        foreach (var argument in SplitArguments(arguments))
        {
            startInfo.ArgumentList.Add(argument);
        }

        return startInfo;
    }

    /// <summary>
    /// Runs a batch file through cmd.exe, which has its own command-line rules rather than the C
    /// runtime's that <see cref="ProcessStartInfo.ArgumentList"/> quotes for.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The command line is written out whole. Handing it to <see cref="ProcessStartInfo.ArgumentList"/>
    /// quoted it a second time, turning every quote into <c>\"</c>, which cmd.exe does not
    /// understand. It looked for a program named with the quotes in, so no script ever ran.
    /// </para>
    /// <para>
    /// Inside double quotes, cmd.exe takes <c>&amp;</c>, <c>|</c>, <c>&lt;</c>, <c>&gt;</c> and
    /// <c>^</c> literally, but it has no way to escape a quote, and it expands <c>%name%</c>
    /// wherever it appears. A torrent's name is chosen by whoever made the torrent, so a quote in it
    /// would end the quoting and let the rest of the name run as commands. Anything containing one
    /// of those is refused rather than escaped, because there is no escaping that cmd.exe honours.
    /// </para>
    /// </remarks>
    private static ProcessStartInfo? BuildWindowsCommandScriptStartInfo(string programPath, string arguments)
    {
        var parts = new List<string> { programPath };
        parts.AddRange(SplitArguments(arguments));

        var command = new StringBuilder();
        foreach (var part in parts)
        {
            if (!IsSafeForCommandShell(part))
            {
                return null;
            }

            if (command.Length > 0)
            {
                command.Append(' ');
            }

            command.Append('"').Append(part).Append('"');
        }

        // /s: strip only the outer pair of quotes and keep the rest of the line exactly as written.
        // /v:off: delayed expansion can be switched on for every cmd.exe in the registry, and would
        // then expand !name! anywhere on the line and drop a lone ! from a name.
        return new ProcessStartInfo
        {
            FileName = Environment.GetEnvironmentVariable("ComSpec") ?? "cmd.exe",
            Arguments = $"/d /v:off /s /c \"{command}\""
        };
    }

    internal static bool IsSafeForCommandShell(string value) =>
        value.AsSpan().IndexOfAny("\"%\r\n\0") < 0;

    private static readonly char[] UnsafeForCommandShell = ['"', '%', '\r', '\n', '\0'];

    /// <summary>
    /// What, in the action as written and before any torrent's details are filled in, a command
    /// script cannot be given; <see langword="null"/> if nothing, or if the program is not a command
    /// script on this system. The quotes that group the template's arguments are not part of them.
    /// </summary>
    /// <remarks>
    /// Shared by the run, which says it after the fact, and the settings screen, which says it while
    /// the action is being written - so the action is not found to be unrunnable one finished
    /// download at a time.
    /// </remarks>
    internal static CommandScriptProblem? FindCommandScriptProblem(string programPath, string argumentsTemplate)
    {
        var path = programPath.Trim();
        var extension = Path.GetExtension(path);
        if (!OperatingSystem.IsWindows()
            || !(extension.Equals(".bat", StringComparison.OrdinalIgnoreCase) || extension.Equals(".cmd", StringComparison.OrdinalIgnoreCase)))
        {
            return null;
        }

        if (path.IndexOfAny(UnsafeForCommandShell) is var inPath and >= 0)
        {
            return new CommandScriptProblem(InProgramPath: true, path[inPath]);
        }

        foreach (var part in SplitArguments(argumentsTemplate))
        {
            if (part.IndexOfAny(UnsafeForCommandShell) is var inPart and >= 0)
            {
                return new CommandScriptProblem(InProgramPath: false, part[inPart]);
            }
        }

        return null;
    }

    /// <summary>The character, as a reader would name it.</summary>
    internal static string DescribeCharacter(char character) => character switch
    {
        '"' => Resources.CompletionAction_CharacterQuote,
        '%' => Resources.CompletionAction_CharacterPercent,
        '\r' or '\n' => Resources.CompletionAction_CharacterLineBreak,
        _ => Resources.CompletionAction_CharacterControl
    };

    private static ProcessStartInfo BuildPowerShellScriptStartInfo(string programPath, string arguments)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = "powershell.exe"
        };

        startInfo.ArgumentList.Add("-NoProfile");
        startInfo.ArgumentList.Add("-ExecutionPolicy");
        startInfo.ArgumentList.Add("Bypass");
        startInfo.ArgumentList.Add("-File");
        startInfo.ArgumentList.Add(programPath);
        foreach (var argument in SplitArguments(arguments))
        {
            startInfo.ArgumentList.Add(argument);
        }

        return startInfo;
    }

    private static ProcessStartInfo BuildShellScriptStartInfo(string programPath, string arguments)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = "/bin/sh"
        };

        startInfo.ArgumentList.Add(programPath);
        foreach (var argument in SplitArguments(arguments))
        {
            startInfo.ArgumentList.Add(argument);
        }

        return startInfo;
    }

    internal static IReadOnlyList<string> SplitArguments(string arguments)
    {
        var result = new List<string>();
        if (string.IsNullOrWhiteSpace(arguments))
        {
            return result;
        }

        var current = new StringBuilder();
        char? quote = null;
        var argumentStarted = false;
        for (var i = 0; i < arguments.Length; i++)
        {
            var c = arguments[i];
            if (c == '\\' && i + 1 < arguments.Length &&
                (arguments[i + 1] == '"' || arguments[i + 1] == '\''))
            {
                current.Append(arguments[i + 1]);
                argumentStarted = true;
                i++;
                continue;
            }

            if (c is '"' or '\'')
            {
                if (quote == null)
                {
                    quote = c;
                    argumentStarted = true;
                    continue;
                }

                if (quote == c)
                {
                    quote = null;
                    continue;
                }

                current.Append(c);
                continue;
            }

            if (char.IsWhiteSpace(c) && quote == null)
            {
                AddCurrentArgument(result, current, ref argumentStarted);
                continue;
            }

            current.Append(c);
            argumentStarted = true;
        }

        AddCurrentArgument(result, current, ref argumentStarted);
        return result;
    }

    private static void AddCurrentArgument(ICollection<string> arguments, StringBuilder current, ref bool argumentStarted)
    {
        if (!argumentStarted)
        {
            return;
        }

        arguments.Add(current.ToString());
        current.Clear();
        argumentStarted = false;
    }

    private static void TryKill(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch
        {
            // Best-effort cleanup after timeout.
        }
    }
}

/// <summary>Something in a completion action that a command script cannot be given, and where.</summary>
internal readonly record struct CommandScriptProblem(bool InProgramPath, char Character);
