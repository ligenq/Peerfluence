using Microsoft.Extensions.Logging.Abstractions;
using Peerfluence.Core.Config;
using Peerfluence.Services;
using PeerSharp.Interfaces;

namespace Peerfluence.Tests.Services;

/// <summary>
/// The program a finished torrent runs, and the checks made before anything is started.
/// </summary>
/// <remarks>
/// These are the branches that matter: this launches an arbitrary executable the user named, so
/// every refusal to launch is a case where something was wrong with what they configured, and the
/// message has to say which. Only the paths that stop short of starting a process are exercised
/// here - starting one is the operating system's job, not this application's logic.
/// </remarks>
public sealed class CompletionActionRunnerTests
{
    private static ITorrent Torrent(string name = "Some Torrent")
    {
        var torrent = Substitute.For<ITorrent>();
        torrent.Name.Returns(name);
        return torrent;
    }

    private static CompletionActionRunner Runner() =>
        new(NullLogger<CompletionActionRunner>.Instance);

    [Fact]
    public async Task WithNoProgramConfigured_NothingIsStartedAndTheReasonSaysSo()
    {
        var result = await Runner().RunAsync(
            Torrent(),
            new CompletionActionSettings { ProgramPath = "   " },
            TestContext.Current.CancellationToken);

        Assert.False(result.Started);
        Assert.False(string.IsNullOrWhiteSpace(result.Error));
    }

    [Fact]
    public async Task WhenTheProgramIsNotThere_ItSaysWhichPathItLookedAt()
    {
        // The path is the whole content of the complaint: a completion action that silently does
        // nothing is indistinguishable from one that ran and did nothing.
        var missing = Path.Combine(Path.GetTempPath(), $"peerfluence-not-here-{Guid.NewGuid():N}.exe");

        var result = await Runner().RunAsync(
            Torrent(),
            new CompletionActionSettings { ProgramPath = missing },
            TestContext.Current.CancellationToken);

        Assert.False(result.Started);
        Assert.Contains(missing, result.Error);
    }

    [Fact]
    public async Task WhenTheWorkingDirectoryIsNotThere_NothingIsStarted()
    {
        // Checked before the process is created rather than left to fail on start, where the error
        // would come back as an opaque Win32 code.
        var program = Path.Combine(Path.GetTempPath(), $"peerfluence-runner-{Guid.NewGuid():N}.cmd");
        await File.WriteAllTextAsync(program, "@echo off", TestContext.Current.CancellationToken);

        try
        {
            var result = await Runner().RunAsync(
                Torrent(),
                new CompletionActionSettings
                {
                    ProgramPath = program,
                    WorkingDirectoryTemplate = Path.Combine(Path.GetTempPath(), $"gone-{Guid.NewGuid():N}")
                },
                TestContext.Current.CancellationToken);

            Assert.False(result.Started);
            Assert.False(string.IsNullOrWhiteSpace(result.Error));
        }
        finally
        {
            File.Delete(program);
        }
    }

    /// <summary>
    /// A batch file actually runs, and gets the arguments it was given. The command line used to be
    /// quoted twice over, so cmd.exe looked for a program with the quotes in its name and no script
    /// ever started.
    /// </summary>
    [Fact]
    public async Task ACommandScript_RunsAndReceivesItsArguments()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Skip("Batch files run only on Windows.");
        }

        var directory = Path.Combine(Path.GetTempPath(), $"peerfluence runner {Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        var program = Path.Combine(directory, "on finish.cmd");
        var output = Path.Combine(directory, "out.txt");
        await File.WriteAllTextAsync(program, "@echo off\r\n>\"%~2\" echo(%1\r\n", TestContext.Current.CancellationToken);

        try
        {
            var result = await Runner().RunAsync(
                Torrent("My Show S01 & more"),
                new CompletionActionSettings
                {
                    ProgramPath = program,
                    ArgumentsTemplate = $"\"{{name}}\" \"{output}\"",
                    TimeoutSeconds = 30
                },
                TestContext.Current.CancellationToken);

            Assert.True(result.Started, result.Error);
            Assert.Equal(0, result.ExitCode);
            // %1 keeps its quotes, so the script echoes the ampersand rather than running what follows it.
            Assert.Equal("\"My Show S01 & more\"", (await File.ReadAllTextAsync(output, TestContext.Current.CancellationToken)).Trim());
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    /// <summary>
    /// The torrent's name is chosen by whoever made the torrent. cmd.exe has no escape for a quote
    /// inside a quoted argument, so a quote in the name would end the quoting and run the rest of the
    /// name as commands. Such a name is refused, and nothing is started.
    /// </summary>
    [Theory]
    [InlineData("x\\\" & echo INJECTED & \\\"")]
    [InlineData("%COMSPEC%")]
    [InlineData("line\r\nbreak")]
    public async Task ACommandScript_IsNotRunWithANameItCannotBeGivenSafely(string name)
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Skip("Batch files run only on Windows.");
        }

        var program = Path.Combine(Path.GetTempPath(), $"peerfluence-runner-{Guid.NewGuid():N}.bat");
        await File.WriteAllTextAsync(program, "@echo off", TestContext.Current.CancellationToken);

        try
        {
            var result = await Runner().RunAsync(
                Torrent(name),
                new CompletionActionSettings { ProgramPath = program, ArgumentsTemplate = "\"{name}\"" },
                TestContext.Current.CancellationToken);

            Assert.False(result.Started);
            Assert.Contains(name, result.Error);
        }
        finally
        {
            File.Delete(program);
        }
    }

    /// <summary>
    /// A percent sign the user wrote into the action is theirs to remove, not the torrent's. The
    /// refusal used to name the torrent whichever it was, which sent people looking at the wrong thing.
    /// </summary>
    [Fact]
    public async Task ACommandScript_RefusedForItsOwnTemplate_SaysSoRatherThanBlamingTheTorrent()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Skip("Batch files run only on Windows.");
        }

        var program = Path.Combine(Path.GetTempPath(), $"peerfluence-runner-{Guid.NewGuid():N}.bat");
        await File.WriteAllTextAsync(program, "@echo off", TestContext.Current.CancellationToken);

        try
        {
            var result = await Runner().RunAsync(
                Torrent("Ordinary name"),
                new CompletionActionSettings { ProgramPath = program, ArgumentsTemplate = "\"%USERPROFILE%\\log.txt\" \"{name}\"" },
                TestContext.Current.CancellationToken);

            Assert.False(result.Started);
            // Which download, which field, and which character: everything needed to find it.
            Assert.Equal(
                string.Format(
                    Peerfluence.Properties.Resources.CompletionAction_ErrorArgumentsUnsafeForCommandScript,
                    "Ordinary name",
                    Peerfluence.Properties.Resources.CompletionAction_CharacterPercent),
                result.Error);
        }
        finally
        {
            File.Delete(program);
        }
    }

    [Fact]
    public void ATemplateThatOnlyGroupsItsArgumentsInQuotes_IsSafeAsWritten()
    {
        // The quotes that hold "{name}" together are the template's grouping, not part of what is
        // passed, so they are no reason to blame the template.
        Assert.Null(CompletionActionRunner.FindCommandScriptProblem(@"C:\scripts\done.cmd", "\"{name}\" \"{path}\""));
    }

    [Fact]
    public void ACommandScriptWhosePathHasAPercentSign_IsBlamedOnThePath()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Skip("Batch files run only on Windows.");
        }

        Assert.Equal(
            new CommandScriptProblem(InProgramPath: true, '%'),
            CompletionActionRunner.FindCommandScriptProblem(@"C:\100%\done.cmd", "\"{name}\""));
    }

    [Fact]
    public void AProgramThatIsNotACommandScript_IsNeverFlagged()
    {
        // Only cmd.exe has these rules; a program gets each argument as written.
        Assert.Null(CompletionActionRunner.FindCommandScriptProblem(@"C:\tools\done.exe", "%USERPROFILE% \"{name}\""));
    }

    /// <summary>
    /// Delayed expansion can be switched on for every cmd.exe in the registry. It would then expand
    /// !name! in a torrent's name and drop a lone !, so it is switched off for the action's shell.
    /// </summary>
    [Fact]
    public void ACommandScript_RunsWithDelayedExpansionOff()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Skip("Batch files run only on Windows.");
        }

        var startInfo = CompletionActionRunner.BuildStartInfo(@"C:\scripts\done.cmd", "\"Wow!Great!\"", string.Empty, runHidden: false);

        Assert.NotNull(startInfo);
        Assert.StartsWith("/d /v:off /s /c ", startInfo.Arguments, StringComparison.Ordinal);
        Assert.Contains("\"Wow!Great!\"", startInfo.Arguments, StringComparison.Ordinal);
    }

    [Fact]
    public void AProgram_IsGivenEveryArgumentAsWritten()
    {
        // Only command scripts go through cmd.exe. A program gets its arguments one by one, so a
        // quote or percent sign in a name reaches it unchanged and cannot start anything else.
        var startInfo = CompletionActionRunner.BuildStartInfo("tool.exe", "\"x\\\" & calc\" 100%", string.Empty, runHidden: false);

        Assert.NotNull(startInfo);
        Assert.Equal(["x\" & calc", "100%"], startInfo.ArgumentList);
    }
}
