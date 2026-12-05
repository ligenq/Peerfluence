# Peerfluence

Peerfluence is a cross-platform Avalonia desktop client for BitTorrent, with Windows
installers, portable Linux builds, and Debian packages. It is built on top of
[PeerSharp](https://github.com/ligenq/PeerSharp). It focuses on giving a local user full
control over torrent downloads while also exposing a local MCP interface that can be used
by AI agents for diagnostics, automation, and repeatable UI testing.

The application is written in C#/.NET, uses Avalonia Fluent with the Peerfluence theme for the desktop UI,
Material.Icons.Avalonia for icons, Microsoft.Extensions.Hosting for application
lifecycle, and PeerSharp for BitTorrent engine behavior.

## Main Capabilities

- Add torrents from `.torrent` files, magnet links, or the clipboard.
- Create `.torrent` files from a file or folder.
- Find torrents through a configured Torznab endpoint, such as Jackett or Prowlarr, and
  add a result without leaving the application. Nothing is shipped preconfigured.
- Optionally associate `.torrent` files and `magnet:` links with Peerfluence on Windows.
- Preview add-torrent options before adding, including torrent name, size, files,
  destination, limits, trackers, and metadata.
- Add a torrent for files you already have: they are checked first, so what is there is kept
  and only what is missing is downloaded.
- Fetch magnet metadata in the background so magnet links can show the same details as
  torrent files once metadata arrives.
- Optionally skip the add-torrent options dialog for future additions.
- Start, stop, resume, remove, and force-recheck torrents.
- Remove torrents with explicit choices: remove only, delete downloaded files, delete
  torrent metadata, or delete everything.
- Optionally remember the remove choice and skip the confirmation dialog.
- Choose between a simple and an advanced interface on first launch, and switch at any
  time from settings. Simple mode is one screen — add, watch, open the folder — with no
  dashboard, details pane or side menu.
- Show live aggregate download/upload speed, active torrent count, and peer count in a
  single status line above the list.
- Search downloads by name and filter by state: all, downloading, seeding, or completed.
- Show torrent details: files, trackers, peers, pieces, status, progress, paths, hash,
  limits, ratio rules, seed time rules, and queue priority. The details pane is opened from
  the toolbar and closed by default, so the list has the whole window until it is wanted.
- Select files, set file priorities, and apply per-file download choices.
- Rename a file within a torrent, taking what has already been downloaded with it.
- Add/remove trackers, manually announce, and scrape trackers for seeder/leecher counts.
- Add and remove BEP 19 web seeds, including ones a torrent's own metadata declared.
- Offer peer addresses by hand, for a peer no tracker, DHT node or exchange has mentioned.
- Save resume data.
- Change a torrent's download path, moving the downloaded data along with it.
- Pause and resume the whole session in one action, which starts back exactly the torrents
  it stopped rather than everything.
- Set per-torrent connection and upload-slot limits, and turn on BEP 16 super-seeding for
  an initial seed introducing content to an empty swarm.
- Stream eligible files through the configured external media player.
- Share token-protected streaming links with another device on a configured local address.
- Tune streaming read-ahead, buffering queues and timeouts without changing the torrent's
  configured download strategy.
- Show notifications for finished downloads, metadata readiness, torrent errors, and
  completion actions.
- Persist session data and settings across restarts.
- Use DHT, NAT-PMP, UPnP, proxy settings, encryption mode, blocklist, and GeoIP settings.
  Blocklists can be P2P, eMule DAT or CIDR lists.
- Keep the addresses a torrent names from reaching services on this device or its network.
- Download I2P torrents through a configured SAM router, and SSL torrents using a certificate
  issued by the torrent's embedded certificate authority.
- Use fixed or automatic OS-assigned listening ports for TCP/uTP.
- Bind every socket to a single local address, so traffic stops rather than leaving by
  another route when a VPN goes away.
- Limit how many connections one address may hold on a single torrent.
- Configure disk read/write limits separately from network settings.
- Configure queue management with maximum active downloads/seeds.
- Configure a completion action program/script that runs when a torrent finishes.
- Customize theme variant, accent color, and language.
- Self-update through Velopack for direct-download builds.
- Let Sonarr, Radarr and other tools drive Peerfluence over a Transmission-compatible RPC
  endpoint, off by default and bound to this machine unless opened up with a password.
- Expose a local MCP server for AI-assisted control and diagnostics.
- Run a UI-agent mode for natural-language, AI-executable UI test cases.
- Handle crashes with native platform dialogs and crash logs.

## User-Facing Workflows

### Streaming while downloading

Open the details pane and use Play beside a supported audio or video file. PeerSharp
prioritizes the pieces that open streams need and restores ordinary selection when the last
stream closes; playing a file does not overwrite the configured download strategy. Cancel
stops preparation, and Stop streaming closes the listener and its connections.

To play on another device, set this computer's address under Settings → Storage & session →
Media player, then use Copy streaming link beside the file. Sharing produces a link with a
generated access token. While the address is blank nothing is shared and Copy streaming link
reports what to set, rather than copying a loopback link no other device could reach. The link
remains available until streaming stops, another file starts streaming, the selected torrent
changes, or Peerfluence exits. Anyone with the link can access the stream while it is active. A
shared port of zero selects a free port automatically. Local Play always stays on loopback,
regardless of the sharing address.

The streaming options expand to show minimum read-ahead in MiB, adaptive read-ahead in seconds,
the peer queue while buffering, and data/metadata timeouts. Zero disables a timeout. Policy
changes apply to streams opened afterward. The MCP settings tool accepts the same policy as a
`Streaming` object with `ReadAheadBytes`, `ReadAheadSeconds`, `RequestQueueSecondsWhileBuffering`,
`DataWaitTimeoutSeconds`, `MetadataWaitTimeoutSeconds`, `BindAddress`, and `Port`.

### Adding Torrents

The main Downloads view supports adding `.torrent` files and magnet links. When the add
options dialog is enabled, Peerfluence shows the most useful details first: name, size,
destination, included files, and start-immediately choice. Advanced options are grouped
separately and include hash/version/piece metadata, limits, queue priority, ratio/seed
time limits, private flag, and trackers.

For magnet links, Peerfluence starts metadata discovery in the background. The dialog can
initially show pending metadata and then update once the network returns torrent metadata.

A torrent added over files that already hold data shows **Checking files** while they are hashed,
which can take a while on a large torrent, and transfers once that is done. The add does not wait
for it, and Stop or Remove ends the check.

On Windows, Settings can register Peerfluence as the per-user handler for `.torrent`
files and `magnet:` links. Launch arguments are forwarded to the running instance, so
double-clicking a torrent file or opening a browser magnet link adds it to the existing
Peerfluence window.

### Removing Torrents

Removal is deliberately explicit. The confirmation dialog offers:

- Remove torrent only.
- Remove and delete downloaded files.
- Remove and delete torrent metadata.
- Remove everything.

The user can remember the selected remove action and skip the dialog in the future. The
choice can be changed in Settings.

### Completion Actions

Peerfluence can run a configured program or script when a torrent finishes. The action can
use tokens such as `{name}`, `{hash}`, `{downloadPath}`, and `{totalSize}` in arguments
and working directory templates. The action supports a timeout and hidden-window mode.

## Settings

Settings are stored as JSON and loaded on startup. The major settings groups are:

- Storage and session: download folder, session folder, session persistence, add/remove
  dialog preferences.
- Network and connectivity: DHT, NAT-PMP, UPnP, whether several connections may share one
  IP address, how many connections one address may hold on a torrent, the local address to
  bind to, automatic or fixed listening port, listening-port hints, and port-mapping
  status.
- Performance: disk read/write limits.
- Queue management: enable queueing, max active downloads, max active seeds.
- Security and privacy: default encryption mode, independent incoming/outgoing overrides,
  encrypted MSE payload preference, local service protection, blocklist, GeoIP, proxy
  type/host/port, credentials, proxy peers, and proxy trackers.
- Search: Torznab endpoint URL and API key used by the Find Torrents page.
- Media player: external media player path.
- Completion action: program/script, arguments, working directory, timeout, run hidden.
- Remote control: Transmission RPC on/off, port, whether other machines may connect, and
  the username and password they must give.
- Updates: Velopack update URL and restart/apply controls for direct builds.
- Appearance: interface mode (simple or advanced), Midnight or Midnight Light theme,
  automatic switching with the system preference, accent color, and language.

Encryption changes apply to new peer connections. Incoming and outgoing policies inherit the
default mode unless explicitly overridden. Encrypted MSE payloads remain preferred by default;
turning off that preference permits negotiated plaintext only when encryption is optional.
The MCP settings tool accepts `Network.IncomingEncryptionMode`, `Network.OutgoingEncryptionMode`
(`Inherit`, `Allow`, `Require`, or `Refuse`) and `Network.PreferRc4` too, and applies them to new
connections after saving. The metadata wait timeout also controls magnet previews; zero waits
until the dialog is cancelled or the magnet is added.

A torrent chooses its own tracker and web seed addresses, so one could try to make Peerfluence
send requests to a service on this device or your network. **Keep torrents away from local
services** limits that: **This device**, the default, also covers redirects and host names that
lead to loopback; **This device and its local networks** extends that to private addresses, so a
tracker on an internal network has to be entered by IP address; **Off** removes the guard. A local
tracker at `/announce` keeps working on the default. Changes apply to the next request, and through
a proxy only the URLs themselves can be checked. The MCP settings tool accepts this as
`Network.SsrfMitigation` (`ThisDevice`, `LocalNetworks`, or `None`).

PeerSharp 5.3.0's faster downloading from and seeding to fast peers, faster rechecks and blocklist
loading, v2-only seeding fixes, and protocol/lifecycle fixes apply through the existing engine
integration. Session persistence uses PeerSharp's implementation directly. Downloading can use
more memory at its peak than it did before 5.3.0. PeerSharp 5.4.1 finishes or undoes a storage
move interrupted by a crash on the next start, so a torrent is never left split across two folders.

For I2P, enable **I2P** in Security and privacy and enter the SAM router host and port
(default `127.0.0.1:7656`). A running I2P router with SAM enabled is required. Restart Peerfluence
after changing I2P settings. I2P torrents stay isolated from public-network peers unless you
explicitly enable mixed networks, which can expose your public IP address. These options are also
available through MCP under `Network.EnableI2p`, `Network.I2pSamHost`, `Network.I2pSamPort`, and
`Network.I2pAllowMixedNetworks`.

For SSL torrents, open the `.torrent` file and select a `.pfx` or `.p12` certificate containing
its private key, signed by the torrent's authority and authorized for its name. The certificate
dialog appears even when ordinary add options are skipped. Passwords and private keys are not
stored in settings or session files. After restarting, SSL torrents remain stopped and visible;
press **Start** to select their certificate again. The certificate is given to the existing
torrent, so its downloaded files, progress, file selections and per-torrent limits are untouched,
and one that was not issued for the torrent is refused in the dialog so it can be corrected.

A completion action that is a `.bat` or `.cmd` script runs through `cmd.exe`, which cannot be
given a quote, a percent sign or a line break safely. An action whose own program path or arguments
contain one is flagged in Settings as it is written; one whose torrent's details would put one on
the command line is not run, and says which torrent and character. Use a `.ps1` script or a
program for those. A failed completion action stays on screen until dismissed, and repeats of the
same failure are counted in one notification rather than stacked.

Settings apply and persist as they are changed; there is no Save button. The download folder
and the remote-control port, username and password are handed over when the field is left, Enter
is pressed or the window loses focus, because what they hold is acted on at once. Reset restores
the defaults. In simple mode the screen shows only the download folder and appearance —
the rest is hidden rather than turned off, and comes back with advanced mode.

A torrent with several files gets a folder of its own, named after it, inside the folder it is
added to: the download folder, a category's folder, or one chosen in the add dialog. A torrent
with a single file goes directly in that folder. A magnet is placed in the folder and moved into
a folder of its own once its metadata names it; the add dialog says so under the folder while it
waits. A new download folder applies to torrents added from then on.

Default data locations use the operating system's application-data and Downloads folders.
On Linux, the configured XDG Downloads directory is honored. Typical Windows locations are:

- Settings: `%LocalAppData%\Peerfluence\settings.json`
- Session data: `%LocalAppData%\Peerfluence\Session`
- Downloads: `%UserProfile%\Downloads\Peerfluence`
- Logs: `%LocalAppData%\Peerfluence\peerfluence.log`

Use `--profile <path>` to run with an isolated profile. This is especially useful for
testing.

## Remote Control

Peerfluence can answer the Transmission RPC protocol at `/transmission/rpc`, so Sonarr, Radarr
and other tools written for Transmission can add, start, stop, move and remove torrents and read
their progress. Turn it on under Settings → Remote control. Changes apply as soon as they are
saved, with no restart: the tab shows where it is listening, or why it could not, such as a port
another program holds. The default port is Transmission's own, 9091.

It listens only on this machine unless **Reachable from other machines** is on, and then only
with both a username and a password set; without them it does not start, and the tab names the
one that is missing. On Windows, answering other machines needs a URL reservation made once by an
administrator; the tab shows the exact `netsh` command for the port and account, with a button
to copy it. `session-set` applies the global download and upload limits (`speed-limit-down`,
`speed-limit-up` and their `-enabled` flags, in KiB/s) and ignores session fields it does not
support.

Torrents are laid out as Transmission clients expect, at `downloadDir` joined with the torrent's
name: `torrent-add` with a `download-dir` puts a multi-file torrent in a folder of its own there
and a single file directly in it.

## MCP Integration

Peerfluence includes a local MCP server. It is disabled by default for normal use. Enable
it by setting `Mcp.Enabled` to `true` in `settings.json`.

Destructive MCP tools, such as torrent removal, settings updates, and application
shutdown, require `Mcp.AllowDestructiveTools` to be `true`, unless the app is launched in
UI-agent mode.

The app-side MCP server communicates over a local named pipe. The command-line `--mcp`
mode is a stdio JSON-RPC proxy that connects to the already-running app.

### MCP Tools

- `add_torrent`: add by magnet link, `.torrent` file path, or base64 `.torrent` data.
- `search_torrents`: search the configured Torznab endpoint for torrents.
- `manage_torrent`: pause, resume, or remove by info hash.
- `take_screenshot`: capture the current application window.
- `shutdown_application`: gracefully shut down Peerfluence.
- `update_settings`: update application settings from JSON, including the global speed limits
  (`Network.MaxDownloadSpeedBytesPerSecond`, `Network.MaxUploadSpeedBytesPerSecond`).
- `invoke_ui_action`: invoke UI actions such as `pause_all` or `resume_all`.
- `get_torrent_diagnostics`: inspect trackers, peers, missing pieces, and errors.
- `set_file_priority`: set the priority for a torrent file.
- `configure_torrent`: set super-seeding, maximum connections, and maximum upload slots.
- `manage_web_seeds`: list, add, or remove a torrent's BEP 19 web seed URLs.
- `scrape_trackers`: ask a torrent's trackers for current seeder and leecher counts.
- `rename_torrent_file`: store one of a torrent's files under a different name. Destructive.
- `move_torrent_storage`: move a torrent's data to a new directory. Destructive.

### MCP Resources

- `logs://latest`
- `engine://stats`
- `engine://torrents/active`
- `engine://alerts/recent`
- `torrent://{infoHash}/files`
- `torrent://{infoHash}/peers`

### MCP Prompts

- `performance_audit`
- `crash_investigator`
- `ui_test_case_runner`

## UI-Agent Testing

UI-agent mode is intended for AI-executable, natural-language test cases against the real
desktop app. It force-enables the local MCP server for that process, enables UI-agent
tools, skips the single-instance lock, and allows destructive test actions inside the
isolated profile.

Start the application:

```powershell
dotnet run --project Peerfluence/Peerfluence.csproj -- --ui-agent --profile C:\temp\peerfluence-ai-test
```

Start the proxy in a second process:

```powershell
dotnet run --project Peerfluence/Peerfluence.csproj -- --mcp --profile C:\temp\peerfluence-ai-test
```

The proxy uses newline-delimited JSON-RPC. Do not send `Content-Length` framing.

UI-agent tools include:

- `ui_agent_get_state`
- `ui_agent_load_torrent_file`
- `ui_agent_resume_torrent`
- `ui_agent_stop_torrent`
- `ui_agent_select_torrent`
- `ui_agent_wait_for_torrent`
- `ui_agent_assert_torrent`
- `ui_agent_get_timeline`
- `ui_agent_clear_timeline`
- `ui_agent_cleanup`

Natural-language test cases and runner guidance live in
[Testing/AI_UI_Test_Cases.md](Testing/AI_UI_Test_Cases.md). The `Testing` folder also contains fixture torrent data
and a magnet link used by the test cases.

## Development Quality Gates

The repository pins the .NET SDK in `global.json`, treats compiler and analyzer warnings as
errors in every configuration, audits NuGet dependencies during restore, and verifies formatting
with `dotnet format`. The normal CI workflow builds Debug and Release, runs unit/headless tests on
Linux and Windows, executes an isolated smoke test, and publishes Cobertura coverage artifacts.

Security and depth checks are separate workflows: CodeQL and dependency review run for pull
requests, while scheduled deep validation runs mutation analysis with Stryker and the interactive
Windows UI suite.

Before opening a pull request, the shortest local gate is:

```powershell
dotnet restore Peerfluence.slnx
dotnet format Peerfluence.slnx --verify-no-changes --no-restore
dotnet build Peerfluence.slnx --configuration Debug --warnaserror
dotnet test --project Peerfluence.Tests/Peerfluence.Tests.csproj --configuration Debug
dotnet test --project Peerfluence.HeadlessTests/Peerfluence.HeadlessTests.csproj --configuration Debug
```

Live Torznab contract tests are opt-in so a local configuration cannot make ordinary builds depend
on a running indexer. Set `PEERFLUENCE_RUN_LIVE_TESTS=1` when intentionally running them.

## Build And Run

Requirements:

- Windows, Linux, or macOS with the .NET SDK selected by `global.json` (10.0.403 or a
  compatible patch).

Run the app:

```shell
dotnet run --project Peerfluence/Peerfluence.csproj
```

Builds use the published **PeerSharp 5.4.1** NuGet package, including when a sibling engine
checkout exists. No local package feed is needed. For engine development, explicitly opt into
the sibling checkout (including the headless tests):

```shell
dotnet run --project Peerfluence/Peerfluence.csproj -p:UseLocalPeerSharp=true
```

Set `-p:PeerSharpProjectPath=/path/to/PeerSharp.csproj` as well to use another checkout.

Visual Studio takes no `-p` arguments, so set the same properties in a `Directory.Build.props.user`
beside `Directory.Build.props`, which git ignores:

```xml
<Project>
  <PropertyGroup>
    <UseLocalPeerSharp>true</UseLocalPeerSharp>
  </PropertyGroup>
</Project>
```

Run with an isolated profile:

```shell
dotnet run --project Peerfluence/Peerfluence.csproj -- --profile /path/to/peerfluence-profile
```

Run tests:

```shell
dotnet test --project Peerfluence.Tests/Peerfluence.Tests.csproj
dotnet test --project Peerfluence.HeadlessTests/Peerfluence.HeadlessTests.csproj
```

Create a self-contained portable build by selecting a runtime identifier:

```shell
dotnet publish Peerfluence/Peerfluence.csproj -c Release -r linux-x64 --self-contained
```

Supported publish targets include `win-x64`, `win-arm64`, `linux-x64`, `linux-arm64`,
`osx-x64`, and `osx-arm64`. Native AOT publishing must be performed on the target OS (or
in a matching CI runner with the required native toolchain). A direct publish for Linux or macOS
produces a portable application directory; use the packaging scripts below for Linux
archives and Debian desktop integration.

## Distribution

Windows direct-download builds use Velopack for installation and self-updates. The Settings
Updates panel shows the update URL, update check, and restart/apply controls when the app
is installed through Velopack.

Linux releases provide portable AppDir archives and Debian packages for x64 and ARM64.
The Debian package registers the application launcher, `.torrent` MIME handler, and
`magnet:` URL handler. The same builds are published to the Snap Store as `peerfluence`
(`sudo snap install peerfluence`). All of them are Native AOT builds, so build on a host of the target
architecture with `clang` and `zlib1g-dev` installed:

```shell
./ReleasePackaging/build-linux.sh --version 2.4.0 --rid linux-x64
```

Build a Velopack release:

```powershell
.\ReleasePackaging\build-velopack.ps1 -Version 2.4.0
```

The script publishes the app, creates the Velopack release, and writes artifacts to
`artifacts\velopack\releases\win-x64`. Upload the full contents of that directory to a
GitHub release on [ligenq/Peerfluence](https://github.com/ligenq/Peerfluence). Users
download `Peerfluence.Desktop-win-Setup.exe`; the remaining files are used by the
auto-update feed. The default update URL is `https://github.com/ligenq/Peerfluence`.

See [ReleasePackaging/README.md](ReleasePackaging/README.md) for Linux formats, AppImage generation, MSI generation,
release notes, update hosting, and optional signing details. GitHub Actions workflows run
the unit/headless test suite on Windows and Linux and can create a combined GitHub release.

## Project Layout

- `Peerfluence`: Avalonia UI, app startup, services, MCP server, notifications, dialogs.
- `Peerfluence.Core`: UI-independent settings, service contracts, messages, engine
  services.
- `Peerfluence.Theme`: shared Avalonia theme, palettes, and control styles.
- `Peerfluence.Theme.Gallery`: control gallery and visual capture tool.
- `Peerfluence.Tests`: unit tests.
- `Peerfluence.HeadlessTests`: Avalonia/headless UI tests.
- `Peerfluence.UiTests`: Windows UI Automation tests that drive the built application.
- `Testing`: AI-executable UI test cases and fixtures.
- `ReleasePackaging`: Windows and Linux packaging scripts and instructions.
- `DebuggerApp`: local helper/debug harness.

## Notes

- MCP is a local automation surface. Treat destructive MCP tools carefully.
- UI-agent tests should always use a disposable profile under `C:\temp` or another
  isolated location.
- Public swarm tests can be inconclusive when peers, trackers, NAT, or firewall conditions
  are unfavorable.
