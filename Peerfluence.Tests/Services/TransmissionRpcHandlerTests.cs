using System.Text.Json;
using Peerfluence.Core.Config;
using Peerfluence.Core.Services;
using Peerfluence.Core.Services.Rpc;
using PeerSharp.Config;
using PeerSharp.Core;
using PeerSharp.Interfaces;

namespace Peerfluence.Tests.Services;

/// <summary>
/// Asserts on the JSON an automation client would actually receive. The handler is string in, string
/// out precisely so these can be written without a socket, and so what they check is the protocol
/// rather than an internal shape that happens to serialize to it.
/// </summary>
public sealed class TransmissionRpcHandlerTests
{
    private static readonly InfoHash Hash = InfoHash.FromHex("AAAA1111BBBB2222CCCC3333DDDD4444EEEE5555");

    private readonly ITorrentService _torrentService = Substitute.For<ITorrentService>();
    private readonly IAppSettingsService _settingsService = Substitute.For<IAppSettingsService>();
    private readonly ITorrentCategoryService _categoryService = Substitute.For<ITorrentCategoryService>();
    private readonly AppSettings _settings = new();

    public TransmissionRpcHandlerTests()
    {
        _settingsService.Current.Returns(_settings);
        _torrentService.GetTorrents().Returns([]);
    }

    [Fact]
    public async Task SessionGet_ReportsAVersionClientsWillTalkTo()
    {
        var response = await CallAsync("""{"method":"session-get","tag":7}""");

        Assert.Equal("success", response.GetProperty("result").GetString());
        Assert.Equal(7, response.GetProperty("tag").GetInt32());

        var arguments = response.GetProperty("arguments");
        Assert.True(arguments.GetProperty("rpc-version").GetInt32() >= 14);
        Assert.False(string.IsNullOrWhiteSpace(arguments.GetProperty("version").GetString()));
    }

    /// <summary>
    /// The tag is how a client matches an answer to the question it asked, so it has to come back
    /// even when the answer is a failure.
    /// </summary>
    [Fact]
    public async Task AFailure_StillCarriesTheTagItWasAskedWith()
    {
        var response = await CallAsync("""{"method":"nonsense-method","tag":42}""");

        Assert.NotEqual("success", response.GetProperty("result").GetString());
        Assert.Equal(42, response.GetProperty("tag").GetInt32());
    }

    [Fact]
    public async Task MalformedJson_IsAnswered_NotThrown()
    {
        var response = await CallAsync("{ this is not json");

        Assert.Equal("invalid json", response.GetProperty("result").GetString());
    }

    [Fact]
    public async Task AMethodThatThrows_ComesBackAsAFailureResult()
    {
        _torrentService.AddMagnetAsync(Arg.Any<string>(), Arg.Any<AddTorrentOptions>(), Arg.Any<CancellationToken>())
            .Returns<Task<ITorrent>>(_ => throw new InvalidOperationException("engine is not running"));

        var response = await CallAsync("""{"method":"torrent-add","arguments":{"filename":"magnet:?xt=urn:btih:abc"}}""");

        // A dropped connection would leave the client guessing; a result it can read is the contract.
        Assert.Contains("engine is not running", response.GetProperty("result").GetString());
    }

    [Fact]
    public async Task TorrentGet_ReturnsOnlyTheFieldsAskedFor()
    {
        var torrent = Torrent();
        _torrentService.GetTorrents().Returns([torrent]);

        var response = await CallAsync("""{"method":"torrent-get","arguments":{"fields":["id","name","hashString"]}}""");

        var row = response.GetProperty("arguments").GetProperty("torrents")[0];
        Assert.Equal(["id", "name", "hashString"], row.EnumerateObject().Select(p => p.Name));
        Assert.Equal("ubuntu.iso", row.GetProperty("name").GetString());
    }

    /// <summary>
    /// Clients ask for supersets of what any one server implements. Refusing the whole call over one
    /// unknown name would break every one of them.
    /// </summary>
    [Fact]
    public async Task TorrentGet_SkipsFieldsItDoesNotKnow()
    {
        var torrent = Torrent();
        _torrentService.GetTorrents().Returns([torrent]);

        var response = await CallAsync("""{"method":"torrent-get","arguments":{"fields":["name","somethingInvented"]}}""");

        Assert.Equal("success", response.GetProperty("result").GetString());
        var row = response.GetProperty("arguments").GetProperty("torrents")[0];
        Assert.Equal(["name"], row.EnumerateObject().Select(p => p.Name));
    }

    [Fact]
    public async Task TorrentGet_WithoutFields_IsRefused()
    {
        var response = await CallAsync("""{"method":"torrent-get","arguments":{}}""");

        Assert.Equal("no fields specified", response.GetProperty("result").GetString());
    }

    /// <summary>
    /// Transmission's status numbers are what clients branch on, so the mapping is the contract.
    /// </summary>
    [Theory]
    [InlineData(false, TorrentState.Stopped, false, 0)]
    [InlineData(true, TorrentState.CheckingFiles, false, 2)]
    [InlineData(true, TorrentState.Active, false, 4)]
    [InlineData(true, TorrentState.Active, true, 6)]
    public async Task Status_IsReportedInTransmissionsNumbers(bool started, TorrentState state, bool finished, int expected)
    {
        var torrent = Torrent(started: started, state: state, finished: finished);
        _torrentService.GetTorrents().Returns([torrent]);

        var response = await CallAsync("""{"method":"torrent-get","arguments":{"fields":["status"]}}""");

        Assert.Equal(expected, response.GetProperty("arguments").GetProperty("torrents")[0].GetProperty("status").GetInt32());
    }

    [Fact]
    public async Task Ids_SelectByHashString()
    {
        var wanted = Torrent();
        var other = Torrent(hash: InfoHash.FromHex("FFFF6666AAAA7777BBBB8888CCCC9999DDDD0000"), name: "other");
        _torrentService.GetTorrents().Returns([wanted, other]);

        var response = await CallAsync(
            """{"method":"torrent-get","arguments":{"fields":["name"],"ids":["HASH"]}}"""
                .Replace("HASH", Hash.ToHexString()));

        var torrents = response.GetProperty("arguments").GetProperty("torrents");
        Assert.Equal(1, torrents.GetArrayLength());
        Assert.Equal("ubuntu.iso", torrents[0].GetProperty("name").GetString());
    }

    /// <summary>
    /// The protocol's rule, and the reason torrent-get with no ids is the ordinary polling call.
    /// </summary>
    [Fact]
    public async Task NoIds_MeansEveryTorrent()
    {
        var first = Torrent();
        var second = Torrent(name: "second");
        _torrentService.GetTorrents().Returns([first, second]);

        var response = await CallAsync("""{"method":"torrent-get","arguments":{"fields":["name"]}}""");

        Assert.Equal(2, response.GetProperty("arguments").GetProperty("torrents").GetArrayLength());
    }

    [Fact]
    public async Task TorrentAdd_TakesAMagnetAndReportsWhatItAdded()
    {
        var added = Torrent();
        _torrentService.AddMagnetAsync(Arg.Any<string>(), Arg.Any<AddTorrentOptions>(), Arg.Any<CancellationToken>())
            .Returns(added);

        var response = await CallAsync(
            """{"method":"torrent-add","arguments":{"filename":"magnet:?xt=urn:btih:abc","download-dir":"D:\\Films","paused":true}}""");

        var reported = response.GetProperty("arguments").GetProperty("torrent-added");
        Assert.Equal("ubuntu.iso", reported.GetProperty("name").GetString());
        Assert.Equal(Hash.ToHexString(), reported.GetProperty("hashString").GetString());

        await _torrentService.Received(1).AddMagnetAsync(
            "magnet:?xt=urn:btih:abc",
            Arg.Is<AddTorrentOptions>(o => o.DownloadPath == @"D:\Films" && !o.StartImmediately),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task TorrentAdd_TakesABase64Torrent()
    {
        var response = await CallAsync("""{"method":"torrent-add","arguments":{"metainfo":"not base64!!"}}""");

        Assert.Equal("metainfo is not valid base64", response.GetProperty("result").GetString());
    }

    [Fact]
    public async Task TorrentAdd_WithNothingToAdd_IsRefused()
    {
        var response = await CallAsync("""{"method":"torrent-add","arguments":{}}""");

        Assert.Equal("no metainfo or filename", response.GetProperty("result").GetString());
    }

    /// <summary>
    /// Labels are how the automation tools tell their own downloads from everyone else's, and
    /// categories are the nearest thing this application has to them.
    /// </summary>
    [Fact]
    public async Task ALabelOnAdd_BecomesACategory()
    {
        var added = Torrent();
        _torrentService.AddMagnetAsync(Arg.Any<string>(), Arg.Any<AddTorrentOptions>(), Arg.Any<CancellationToken>())
            .Returns(added);

        await CallAsync("""{"method":"torrent-add","arguments":{"filename":"magnet:?xt=urn:btih:abc","labels":["tv-sonarr"]}}""");

        await _categoryService.Received(1).AssignAsync(Hash, "tv-sonarr", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ACategory_IsReportedBackAsALabel()
    {
        var torrent = Torrent();
        _torrentService.GetTorrents().Returns([torrent]);
        _categoryService.GetCategory(Hash).Returns("tv-sonarr");

        var response = await CallAsync("""{"method":"torrent-get","arguments":{"fields":["labels"]}}""");

        var labels = response.GetProperty("arguments").GetProperty("torrents")[0].GetProperty("labels");
        Assert.Equal("tv-sonarr", labels[0].GetString());
    }

    [Fact]
    public async Task TorrentRemove_PassesOnWhetherToDeleteTheData()
    {
        var torrent = Torrent();
        _torrentService.GetTorrents().Returns([torrent]);

        await CallAsync("""{"method":"torrent-remove","arguments":{"delete-local-data":true}}""");

        await _torrentService.Received(1).RemoveAsync(torrent, RemoveOptions.DeleteFiles, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task TorrentRemove_KeepsTheDataByDefault()
    {
        var torrent = Torrent();
        _torrentService.GetTorrents().Returns([torrent]);

        await CallAsync("""{"method":"torrent-remove","arguments":{}}""");

        await _torrentService.Received(1).RemoveAsync(torrent, RemoveOptions.None, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task StartAndStop_ReachTheTorrent()
    {
        var torrent = Torrent();
        _torrentService.GetTorrents().Returns([torrent]);

        await CallAsync("""{"method":"torrent-start-now","arguments":{}}""");
        await CallAsync("""{"method":"torrent-stop","arguments":{}}""");

        await _torrentService.Received(1).StartAsync(torrent, Arg.Any<CancellationToken>());
        await _torrentService.Received(1).StopAsync(torrent, Arg.Any<CancellationToken>());
    }

    /// <summary>
    /// The engine cannot move a torrent's data. Reporting success would have the client believe files
    /// are somewhere they are not, which is worse than saying no.
    /// </summary>
    [Fact]
    public async Task MovingATorrent_IsRefusedRatherThanSilentlyIgnored()
    {
        var response = await CallAsync("""{"method":"torrent-set-location","arguments":{"location":"D:\\Elsewhere"}}""");

        Assert.NotEqual("success", response.GetProperty("result").GetString());
    }

    [Fact]
    public async Task Rates_ComeDirectlyFromTheTorrentWithoutAlerts()
    {
        var torrent = Torrent();
        _torrentService.GetTorrents().Returns([torrent]);
        torrent.GetTransferStats().Returns(new TransferStats { DownloadSpeed = 1024, UploadSpeed = 512, Downloaded = 4096, Uploaded = 2048, ConnectedPeers = 7 });

        var response = await CallAsync(
            """{"method":"torrent-get","arguments":{"fields":["rateDownload","rateUpload","peersConnected","eta"]}}""");

        var row = response.GetProperty("arguments").GetProperty("torrents")[0];
        Assert.Equal(1024, row.GetProperty("rateDownload").GetInt64());
        Assert.Equal(512, row.GetProperty("rateUpload").GetInt64());
        Assert.Equal(7, row.GetProperty("peersConnected").GetInt32());
        // 2048 bytes left at 1024 a second.
        Assert.Equal(2, row.GetProperty("eta").GetInt32());
    }

    [Fact]
    public async Task AnEtaThatCannotBeKnown_IsMinusOne()
    {
        var torrent = Torrent();
        _torrentService.GetTorrents().Returns([torrent]);
        torrent.GetTransferStats().Returns(default(TransferStats));

        var response = await CallAsync("""{"method":"torrent-get","arguments":{"fields":["eta"]}}""");

        Assert.Equal(-1, response.GetProperty("arguments").GetProperty("torrents")[0].GetProperty("eta").GetInt32());
    }


    // ---------------------------------------------------------------------------------------------
    // Everything below was added because mutation testing reported it unreached. session-stats and
    // free-space had no test at all; most torrent-get fields were never asked for, so the code that
    // writes them never ran; and torrent-set, integer ids and the non-magnet add branches were in
    // the same position.
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public async Task SessionStats_AddsUpWhatTheTorrentsAreDoing()
    {
        var running = Torrent();
        var stopped = Torrent(name: "stopped", started: false, state: TorrentState.Stopped);
        _torrentService.GetTorrents().Returns([running, stopped]);
        running.GetTransferStats().Returns(new TransferStats { DownloadSpeed = 1000, UploadSpeed = 250, ConnectedPeers = 3 });

        var response = await CallAsync("""{"method":"session-stats"}""");

        var arguments = response.GetProperty("arguments");
        Assert.Equal(2, arguments.GetProperty("torrentCount").GetInt32());
        Assert.Equal(1, arguments.GetProperty("activeTorrentCount").GetInt32());
        Assert.Equal(1, arguments.GetProperty("pausedTorrentCount").GetInt32());
        Assert.Equal(1000, arguments.GetProperty("downloadSpeed").GetInt64());
        Assert.Equal(250, arguments.GetProperty("uploadSpeed").GetInt64());
    }

    /// <summary>
    /// Clients check there is room before sending something large, so this has to answer with the
    /// real figure rather than a guess they would ignore.
    /// </summary>
    [Fact]
    public async Task FreeSpace_AnswersForARealPath()
    {
        var response = await CallAsync(
            """{"method":"free-space","arguments":{"path":"PATH"}}"""
                .Replace("PATH", Path.GetTempPath().Replace(@"\", @"\\")));

        var arguments = response.GetProperty("arguments");
        Assert.True(arguments.GetProperty("size-bytes").GetInt64() > 0);
        Assert.False(string.IsNullOrEmpty(arguments.GetProperty("path").GetString()));
    }

    [Fact]
    public async Task FreeSpace_ForSomewhereThatCannotBeMeasured_IsMinusOne()
    {
        // A null character, which is the one thing neither Windows nor Linux allows in a path.
        // "::not a path" is rejected by Windows and is a perfectly ordinary relative filename on
        // Linux, where the measurement then succeeded and returned the real free space.
        var response = await CallAsync(
            """{"method":"free-space","arguments":{"path":"cannot\u0000measure"}}""");

        Assert.Equal(-1, response.GetProperty("arguments").GetProperty("size-bytes").GetInt64());
    }

    /// <summary>
    /// One test asking for everything supported, because a field is only written when it is asked
    /// for - so a field nobody requests is a branch nobody runs.
    /// </summary>
    [Fact]
    public async Task EverySupportedField_IsWrittenWhenAskedFor()
    {
        var torrent = Torrent(finished: true);
        torrent.RatioLimit.Returns(1.5f);
        torrent.LastException.Returns(new InvalidOperationException("disk full"));
        _torrentService.GetTorrents().Returns([torrent]);
        torrent.GetTransferStats().Returns(new TransferStats { DownloadSpeed = 10, UploadSpeed = 20, Downloaded = 30, Uploaded = 40, ConnectedPeers = 5 });

        var response = await CallAsync("""
            {"method":"torrent-get","arguments":{"fields":[
              "id","hashString","name","status","totalSize","sizeWhenDone","leftUntilDone",
              "percentDone","isFinished","downloadDir","rateDownload","rateUpload","downloadedEver",
              "uploadedEver","peersConnected","eta","errorString","error","fileCount","addedDate",
              "isPrivate","labels","seedRatioLimit","seedRatioMode"]}}
            """);

        var row = response.GetProperty("arguments").GetProperty("torrents")[0];
        Assert.Equal(4096, row.GetProperty("totalSize").GetInt64());
        Assert.Equal(4096, row.GetProperty("sizeWhenDone").GetInt64());
        Assert.Equal(2048, row.GetProperty("leftUntilDone").GetInt64());
        Assert.Equal(0.5, row.GetProperty("percentDone").GetDouble(), 3);
        Assert.True(row.GetProperty("isFinished").GetBoolean());
        Assert.Equal(30, row.GetProperty("downloadedEver").GetInt64());
        Assert.Equal(40, row.GetProperty("uploadedEver").GetInt64());
        Assert.Equal("disk full", row.GetProperty("errorString").GetString());
        Assert.Equal(3, row.GetProperty("error").GetInt32());
        Assert.Equal(1, row.GetProperty("fileCount").GetInt32());
        Assert.Equal(0, row.GetProperty("addedDate").GetInt64());
        Assert.False(row.GetProperty("isPrivate").GetBoolean());
        Assert.Equal(1.5, row.GetProperty("seedRatioLimit").GetDouble(), 3);
        Assert.Equal(1, row.GetProperty("seedRatioMode").GetInt32());
        // Finished, so there is nothing left to wait for.
        Assert.Equal(0, row.GetProperty("eta").GetInt32());
    }

    [Fact]
    public async Task NoRatioLimit_IsReportedAsTheModeBeingOff()
    {
        var torrent = Torrent();
        torrent.RatioLimit.Returns((float?)null);
        _torrentService.GetTorrents().Returns([torrent]);

        var response = await CallAsync("""{"method":"torrent-get","arguments":{"fields":["seedRatioLimit","seedRatioMode"]}}""");

        var row = response.GetProperty("arguments").GetProperty("torrents")[0];
        Assert.Equal(0, row.GetProperty("seedRatioLimit").GetDouble());
        Assert.Equal(0, row.GetProperty("seedRatioMode").GetInt32());
    }

    /// <summary>
    /// Clients remember the integer between calls, so selecting by it has to work as well as
    /// selecting by hash does.
    /// </summary>
    [Fact]
    public async Task Ids_SelectByTheIntegerTheClientWasGiven()
    {
        var wanted = Torrent();
        var other = Torrent(hash: InfoHash.FromHex("FFFF6666AAAA7777BBBB8888CCCC9999DDDD0000"), name: "other");
        _torrentService.GetTorrents().Returns([wanted, other]);

        // The first call is what hands the numbers out.
        var all = await CallAsync("""{"method":"torrent-get","arguments":{"fields":["id","name"]}}""");
        var firstId = all.GetProperty("arguments").GetProperty("torrents")[0].GetProperty("id").GetInt32();

        var response = await CallAsync(
            """{"method":"torrent-get","arguments":{"fields":["name"],"ids":[ID]}}"""
                .Replace("ID", firstId.ToString()));

        var torrents = response.GetProperty("arguments").GetProperty("torrents");
        Assert.Equal(1, torrents.GetArrayLength());
        Assert.Equal("ubuntu.iso", torrents[0].GetProperty("name").GetString());
    }

    [Fact]
    public async Task RecentlyActive_MeansEverything()
    {
        var first = Torrent();
        var second = Torrent(name: "second");
        _torrentService.GetTorrents().Returns([first, second]);

        var response = await CallAsync("""{"method":"torrent-get","arguments":{"fields":["name"],"ids":"recently-active"}}""");

        Assert.Equal(2, response.GetProperty("arguments").GetProperty("torrents").GetArrayLength());
    }

    [Fact]
    public async Task SessionSet_ChangesTheSpeedLimitsAndSavesThem()
    {
        var response = await CallAsync("""
            {"method":"session-set","tag":3,"arguments":{
              "speed-limit-down-enabled":true,"speed-limit-down":500,
              "speed-limit-up-enabled":true,"speed-limit-up":64}}
            """);

        Assert.Equal("success", response.GetProperty("result").GetString());
        Assert.Equal(3, response.GetProperty("tag").GetInt32());
        Assert.Equal(500 * 1024, _settings.Network.MaxDownloadSpeedBytesPerSecond);
        Assert.Equal(64 * 1024, _settings.Network.MaxUploadSpeedBytesPerSecond);
        await _settingsService.Received(1).SaveAsync(Arg.Any<CancellationToken>());

        // What the client reads back is what it set, which is how it confirms the change took.
        var session = (await CallAsync("""{"method":"session-get"}""")).GetProperty("arguments");
        Assert.True(session.GetProperty("speed-limit-down-enabled").GetBoolean());
        Assert.Equal(500, session.GetProperty("speed-limit-down").GetInt64());
        Assert.Equal(64, session.GetProperty("speed-limit-up").GetInt64());
    }

    [Fact]
    public async Task SessionSet_ADisabledLimitIsUnlimited_AndLeavesTheOtherDirectionAlone()
    {
        _settings.Network.MaxDownloadSpeedBytesPerSecond = 100 * 1024;
        _settings.Network.MaxUploadSpeedBytesPerSecond = 20 * 1024;

        var response = await CallAsync("""
            {"method":"session-set","arguments":{"speed-limit-down-enabled":false,"speed-limit-down":300}}
            """);

        Assert.Equal("success", response.GetProperty("result").GetString());
        Assert.Equal(0, _settings.Network.MaxDownloadSpeedBytesPerSecond);
        Assert.Equal(20 * 1024, _settings.Network.MaxUploadSpeedBytesPerSecond);
        await _settingsService.Received(1).SaveAsync(Arg.Any<CancellationToken>());
    }

    /// <summary>
    /// Transmission keeps the value and the switch apart; here they are one number, so a value sent
    /// on its own moves a limit that is on and leaves one that is off unlimited, as Transmission would.
    /// </summary>
    [Theory]
    [InlineData(100 * 1024, 300L * 1024)]
    [InlineData(0, 0L)]
    public async Task SessionSet_AValueWithoutTheSwitch_ChangesOnlyALimitThatIsOn(long current, long expected)
    {
        _settings.Network.MaxDownloadSpeedBytesPerSecond = current;

        var response = await CallAsync("""{"method":"session-set","arguments":{"speed-limit-down":300}}""");

        Assert.Equal("success", response.GetProperty("result").GetString());
        Assert.Equal(expected, _settings.Network.MaxDownloadSpeedBytesPerSecond);
    }

    /// <summary>
    /// Clients send whatever session fields they know. One that is not implemented must not cost the
    /// ones that are.
    /// </summary>
    [Fact]
    public async Task SessionSet_IgnoresFieldsItDoesNotKnow()
    {
        var response = await CallAsync("""
            {"method":"session-set","arguments":{"alt-speed-enabled":true,"speed-limit-up-enabled":true,"speed-limit-up":10}}
            """);

        Assert.Equal("success", response.GetProperty("result").GetString());
        Assert.Equal(10 * 1024, _settings.Network.MaxUploadSpeedBytesPerSecond);
    }

    [Fact]
    public async Task SessionSet_WithNothingItKnows_SavesNothing()
    {
        var response = await CallAsync("""{"method":"session-set","arguments":{"alt-speed-enabled":true}}""");

        Assert.Equal("success", response.GetProperty("result").GetString());
        await _settingsService.DidNotReceive().SaveAsync(Arg.Any<CancellationToken>());
    }

    /// <summary>
    /// A wrong value anywhere in the call refuses all of it, including the valid parts, so a client
    /// never ends up with half of what it asked for. The last two are well typed but ask for what one
    /// number cannot hold: a zero limit, which Transmission takes as no transfer at all, and switching
    /// on a limit that has no value.
    /// </summary>
    [Theory]
    [InlineData("""{"speed-limit-up-enabled":true,"speed-limit-up":10,"speed-limit-down-enabled":"yes"}""")]
    [InlineData("""{"speed-limit-up-enabled":true,"speed-limit-up":10,"speed-limit-down":"500"}""")]
    [InlineData("""{"speed-limit-down-enabled":true,"speed-limit-down":10,"speed-limit-up":1.5}""")]
    [InlineData("""{"speed-limit-down-enabled":true,"speed-limit-down":10,"speed-limit-up":-1}""")]
    [InlineData("""{"speed-limit-down-enabled":true,"speed-limit-down":10,"speed-limit-up-enabled":1}""")]
    [InlineData("""{"speed-limit-down-enabled":true,"speed-limit-down":10,"speed-limit-up":null}""")]
    [InlineData("""{"speed-limit-down-enabled":true,"speed-limit-down":99999999999999999}""")]
    [InlineData("""{"speed-limit-up-enabled":true,"speed-limit-up":10,"speed-limit-down-enabled":true,"speed-limit-down":0}""")]
    [InlineData("""{"speed-limit-up-enabled":true,"speed-limit-up":10,"speed-limit-down-enabled":true}""")]
    public async Task SessionSet_RefusesBadValues_AndChangesNothing(string arguments)
    {
        var response = await CallAsync($$"""{"method":"session-set","tag":9,"arguments":{{arguments}}}""");

        Assert.NotEqual("success", response.GetProperty("result").GetString());
        Assert.Equal(9, response.GetProperty("tag").GetInt32());
        Assert.Equal(0, _settings.Network.MaxDownloadSpeedBytesPerSecond);
        Assert.Equal(0, _settings.Network.MaxUploadSpeedBytesPerSecond);
        await _settingsService.DidNotReceive().SaveAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task TorrentSet_FilesAndUnfilesByLabel()
    {
        var torrent = Torrent();
        _torrentService.GetTorrents().Returns([torrent]);

        await CallAsync("""{"method":"torrent-set","arguments":{"labels":["radarr"]}}""");
        await _categoryService.Received(1).AssignAsync(Hash, "radarr", Arg.Any<CancellationToken>());

        // An empty array is how a client clears one.
        await CallAsync("""{"method":"torrent-set","arguments":{"labels":[]}}""");
        await _categoryService.Received(1).AssignAsync(Hash, null, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task TorrentSet_CarriesARatioLimitThrough()
    {
        var torrent = Torrent();
        _torrentService.GetTorrents().Returns([torrent]);

        await CallAsync("""{"method":"torrent-set","arguments":{"seedRatioLimit":2.5}}""");

        Assert.Equal(2.5f, torrent.RatioLimit);
    }

    [Fact]
    public async Task ARatioLimitOfZero_TurnsTheLimitOff()
    {
        var torrent = Torrent();
        _torrentService.GetTorrents().Returns([torrent]);

        await CallAsync("""{"method":"torrent-set","arguments":{"seedRatioLimit":0}}""");

        Assert.Null(torrent.RatioLimit);
    }

    [Theory]
    [InlineData("https://example.invalid/a.torrent")]
    [InlineData("local-file.torrent")]
    public async Task TorrentAdd_TakesAnHttpLinkOrALocalPath(string filename)
    {
        var torrentFile = SeasonPack();
        _torrentService.LoadTorrentAsync(filename, Arg.Any<CancellationToken>()).Returns(torrentFile);
        var added = Torrent();
        _torrentService.AddTorrentAsync(Arg.Any<TorrentFile>(), Arg.Any<AddTorrentOptions>(), Arg.Any<CancellationToken>())
            .Returns(added);

        await CallAsync($$$"""{"method":"torrent-add","arguments":{"filename":"{{{filename}}}"}}""");

        // No download-dir, so the service chooses: the default folder, and the torrent's own in it.
        await _torrentService.Received(1).AddTorrentAsync(
            torrentFile, Arg.Is<AddTorrentOptions>(o => o.DownloadPath == null), Arg.Any<CancellationToken>());
    }

    /// <summary>
    /// Sonarr and Radarr look for a download at download-dir joined with its name. The engine puts
    /// files directly in the path it is given, so a season pack added with download-dir as its path
    /// spilled its episodes loose into that folder, and was then reported as sitting in its parent.
    /// </summary>
    [Fact]
    public async Task TorrentAdd_WithADownloadDir_PutsTheTorrentInItsOwnFolderThere()
    {
        var torrentFile = SeasonPack();
        _torrentService.LoadTorrentAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(torrentFile);
        var added = Torrent();
        _torrentService.AddTorrentAsync(Arg.Any<TorrentFile>(), Arg.Any<AddTorrentOptions>(), Arg.Any<CancellationToken>())
            .Returns(added);
        var tv = Path.Combine("D:", "tv");

        await CallAsync(
            $$$"""{"method":"torrent-add","arguments":{"filename":"https://example.invalid/a.torrent","download-dir":{{{JsonSerializer.Serialize(tv)}}}}}""");

        await _torrentService.Received(1).AddTorrentAsync(
            torrentFile,
            Arg.Is<AddTorrentOptions>(o => o.DownloadPath == Path.Combine(tv, "Show.S01")),
            Arg.Any<CancellationToken>());
    }

    /// <summary>
    /// A single file's name is the file, so download-dir joined with its name is the file itself, and
    /// download-dir is where it goes. Given a folder of its own as well, it went to
    /// download-dir/name/name, and a seeder whose file was already at download-dir/name never found it.
    /// </summary>
    [Fact]
    public async Task TorrentAdd_WithADownloadDir_PutsASingleFileDirectlyThere()
    {
        var torrentFile = new TorrentFileBuilder().WithName("ubuntu.iso").AddFile("ubuntu.iso", new byte[20]).Build();
        _torrentService.LoadTorrentAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(torrentFile);
        var added = Torrent();
        _torrentService.AddTorrentAsync(Arg.Any<TorrentFile>(), Arg.Any<AddTorrentOptions>(), Arg.Any<CancellationToken>())
            .Returns(added);
        var isos = Path.Combine("D:", "isos");

        await CallAsync(
            $$$"""{"method":"torrent-add","arguments":{"filename":"https://example.invalid/a.torrent","download-dir":{{{JsonSerializer.Serialize(isos)}}}}}""");

        await _torrentService.Received(1).AddTorrentAsync(
            torrentFile,
            Arg.Is<AddTorrentOptions>(o => o.DownloadPath == isos),
            Arg.Any<CancellationToken>());
    }

    /// <summary>
    /// A single-file magnet stays in the folder it was added to, with no folder of its own. Its
    /// content is at that folder joined with its name, so that folder is downloadDir - not its parent.
    /// </summary>
    [Fact]
    public async Task DownloadDir_OfATorrentWithoutItsOwnFolder_IsItsPath()
    {
        var torrent = Torrent();
        var files = Substitute.For<PeerSharp.Interfaces.IFiles>();
        files.DownloadPath.Returns(Path.Combine("D:", "Downloads"));
        torrent.Files.Returns(files);
        _torrentService.GetTorrents().Returns([torrent]);

        var response = await CallAsync("""{"method":"torrent-get","arguments":{"fields":["downloadDir"]}}""");

        var reported = response.GetProperty("arguments").GetProperty("torrents")[0]
            .GetProperty("downloadDir").GetString();
        Assert.Equal(Path.Combine("D:", "Downloads"), reported);
    }

    private static TorrentFile SeasonPack() =>
        new TorrentFileBuilder().WithName("Show.S01").AddFile("e01.mkv", new byte[20]).AddFile("e02.mkv", new byte[20]).Build();

    /// <summary>
    /// The engine holds a path including the torrent's own folder; clients want the directory it
    /// sits in, which is the parent.
    /// </summary>
    [Fact]
    public async Task DownloadDir_IsTheFolderTheDownloadSitsIn()
    {
        var torrent = Torrent();
        var files = Substitute.For<PeerSharp.Interfaces.IFiles>();
        files.DownloadPath.Returns(Path.Combine("D:", "Downloads", "ubuntu.iso"));
        torrent.Files.Returns(files);
        _torrentService.GetTorrents().Returns([torrent]);

        var response = await CallAsync("""{"method":"torrent-get","arguments":{"fields":["downloadDir"]}}""");

        var reported = response.GetProperty("arguments").GetProperty("torrents")[0]
            .GetProperty("downloadDir").GetString();
        Assert.Equal(Path.Combine("D:", "Downloads"), reported);
    }

    /// <summary>
    /// A single file added before it stopped getting a folder of its own sits at
    /// Downloads/ubuntu.iso/ubuntu.iso. Its path joined with its name is the file, so its path is
    /// downloadDir - not the parent, which would point a client at the folder.
    /// </summary>
    [Fact]
    public async Task DownloadDir_OfASingleFile_IsItsPath_EvenInAFolderOfItsOwn()
    {
        var torrent = Torrent();
        var files = Substitute.For<PeerSharp.Interfaces.IFiles>();
        files.DownloadPath.Returns(Path.Combine("D:", "Downloads", "ubuntu.iso"));
        torrent.Files.Returns(files);
        torrent.Name.Returns("ubuntu.iso");
        torrent.GetAllFileInfo().Returns([new TorrentFileInfo("ubuntu.iso", 20, 0)]);
        _torrentService.GetTorrents().Returns([torrent]);

        var response = await CallAsync("""{"method":"torrent-get","arguments":{"fields":["downloadDir"]}}""");

        var reported = response.GetProperty("arguments").GetProperty("torrents")[0]
            .GetProperty("downloadDir").GetString();
        Assert.Equal(Path.Combine("D:", "Downloads", "ubuntu.iso"), reported);
    }

    [Fact]
    public async Task V2Torrents_HaveDistinctRpcIdsAndLiveStatistics()
    {
        var first = Torrent(hash: InfoHash.Empty);
        first.HashV2.Returns(new InfoHash(Enumerable.Repeat((byte)0x11, InfoHash.V2Length).ToArray()));
        first.GetTransferStats().Returns(new TransferStats { DownloadSpeed = 100, Downloaded = 300 });
        var second = Torrent(hash: InfoHash.Empty);
        second.HashV2.Returns(new InfoHash(Enumerable.Repeat((byte)0x22, InfoHash.V2Length).ToArray()));
        second.GetTransferStats().Returns(new TransferStats { DownloadSpeed = 200, Downloaded = 400 });
        _torrentService.GetTorrents().Returns([first, second]);

        var response = await CallAsync(
            """{"method":"torrent-get","arguments":{"fields":["id","hashString","rateDownload","downloadedEver"]}}""");

        var rows = response.GetProperty("arguments").GetProperty("torrents");
        Assert.NotEqual(rows[0].GetProperty("id").GetInt32(), rows[1].GetProperty("id").GetInt32());
        Assert.Equal(first.HashV2.ToHexString(), rows[0].GetProperty("hashString").GetString());
        Assert.Equal(second.HashV2.ToHexString(), rows[1].GetProperty("hashString").GetString());
        Assert.Equal(100, rows[0].GetProperty("rateDownload").GetInt64());
        Assert.Equal(200, rows[1].GetProperty("rateDownload").GetInt64());
        Assert.Equal(300, rows[0].GetProperty("downloadedEver").GetInt64());
        Assert.Equal(400, rows[1].GetProperty("downloadedEver").GetInt64());
        first.Received(1).GetTransferStats();
        second.Received(1).GetTransferStats();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TorrentGet_ResolvesV2ByItsFullOrTruncatedHash(bool truncated)
    {
        var torrent = Torrent(hash: InfoHash.Empty);
        var hash = new InfoHash(Enumerable.Repeat((byte)0x22, InfoHash.V2Length).ToArray());
        torrent.HashV2.Returns(hash);
        var unrelated = Torrent();
        _torrentService.GetTorrents().Returns([unrelated, torrent]);
        var lookup = truncated ? hash.TruncateToV1() : hash;

        var response = await CallAsync(
            $$$"""{"method":"torrent-get","arguments":{"ids":["{{{lookup}}}"],"fields":["hashString"]}}""");

        var row = Assert.Single(response.GetProperty("arguments").GetProperty("torrents").EnumerateArray());
        Assert.Equal(hash.ToHexString(), row.GetProperty("hashString").GetString());
    }

    [Fact]
    public async Task TorrentRemove_AnAllZeroHashNeverSelectsV2Torrents()
    {
        var torrent = Torrent(hash: InfoHash.Empty);
        torrent.HashV2.Returns(new InfoHash(Enumerable.Repeat((byte)0x22, InfoHash.V2Length).ToArray()));
        _torrentService.GetTorrents().Returns([torrent]);

        await CallAsync(
            """{"method":"torrent-remove","arguments":{"ids":["0000000000000000000000000000000000000000"]}}""");

        await _torrentService.DidNotReceive().RemoveAsync(
            Arg.Any<ITorrent>(), Arg.Any<RemoveOptions>(), Arg.Any<CancellationToken>());
    }

    /// <summary>
    /// Categories are keyed by hash, and a v2 only torrent's v1 hash is empty. Reading and writing
    /// its label has to use the hash it actually has, or the assignment is dropped on the floor and
    /// the read answers with nothing - both without an error, which is the part that hides it.
    /// </summary>
    [Fact]
    public async Task TorrentSet_FilesALabelAgainstAV2OnlyTorrentsRealHash()
    {
        var torrent = Torrent(hash: InfoHash.Empty);
        var v2 = new InfoHash(Enumerable.Repeat((byte)0x33, InfoHash.V2Length).ToArray());
        torrent.HashV2.Returns(v2);
        _torrentService.GetTorrents().Returns([torrent]);

        await CallAsync(
            $$$"""{"method":"torrent-set","arguments":{"ids":["{{{v2}}}"],"labels":["movies"]}}""");

        await _categoryService.Received(1).AssignAsync(v2, "movies", Arg.Any<CancellationToken>());
        await _categoryService.DidNotReceive().AssignAsync(
            InfoHash.Empty, Arg.Any<string?>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task TorrentGet_ReadsAV2OnlyTorrentsLabelByItsRealHash()
    {
        var torrent = Torrent(hash: InfoHash.Empty);
        var v2 = new InfoHash(Enumerable.Repeat((byte)0x33, InfoHash.V2Length).ToArray());
        torrent.HashV2.Returns(v2);
        _torrentService.GetTorrents().Returns([torrent]);
        _categoryService.GetCategory(v2).Returns("movies");

        var response = await CallAsync(
            """{"method":"torrent-get","arguments":{"fields":["labels"]}}""");

        var row = Assert.Single(response.GetProperty("arguments").GetProperty("torrents").EnumerateArray());
        var label = Assert.Single(row.GetProperty("labels").EnumerateArray());
        Assert.Equal("movies", label.GetString());
    }

    /// <summary>
    /// Guards the id filter: entries that are not hashes at all must not stop the ones that are from
    /// matching, however the parsing is arranged.
    /// </summary>
    [Fact]
    public async Task TorrentGet_IgnoresUnparsableIds_WithoutDroppingTheValidOnes()
    {
        var wanted = Torrent();
        var other = Torrent(hash: InfoHash.FromHex("1111222233334444555566667777888899990000"), name: "other");
        _torrentService.GetTorrents().Returns([wanted, other]);

        var response = await CallAsync(
            $$$"""{"method":"torrent-get","arguments":{"ids":["not-a-hash","{{{Hash}}}"],"fields":["name"]}}""");

        var row = Assert.Single(response.GetProperty("arguments").GetProperty("torrents").EnumerateArray());
        Assert.Equal("ubuntu.iso", row.GetProperty("name").GetString());
    }

    private async Task<JsonElement> CallAsync(string request)
    {
        var handler = new TransmissionRpcHandler(_torrentService, _settingsService, _categoryService, "1.2.3");
        var json = await handler.HandleAsync(request, TestContext.Current.CancellationToken);
        return JsonElement.Parse(json);
    }

    private static ITorrent Torrent(
        InfoHash? hash = null,
        string name = "ubuntu.iso",
        bool started = true,
        TorrentState state = TorrentState.Active,
        bool finished = false)
    {
        var torrent = Substitute.For<ITorrent>();
        torrent.Hash.Returns(hash ?? Hash);
        torrent.Name.Returns(name);
        torrent.Started.Returns(started);
        torrent.State.Returns(state);
        torrent.Finished.Returns(finished);
        torrent.TotalSize.Returns(4096);
        torrent.DataLeft.Returns(2048);
        torrent.Progress.Returns(0.5f);
        torrent.FileCount.Returns(1);
        torrent.TimeAdded.Returns(DateTimeOffset.UnixEpoch);
        return torrent;
    }
}
