using Peerfluence.Core.Config;
using Peerfluence.Core.Services;
using Peerfluence.Services;
using Peerfluence.ViewModels;
using PeerSharp.Core;
using PeerSharp.Interfaces;
using PeerSharp.Config;

namespace Peerfluence.Tests.ViewModels;

public class AddTorrentOptionsViewModelTests
{
    [Fact]
    public async Task SslCertificate_IsRequiredAndWrongPasswordsStayInTheDialog()
    {
        using var data = new SslTorrentTestData();
        var path = Path.GetTempFileName();
        try
        {
            await File.WriteAllBytesAsync(path, data.Certificate.Export(System.Security.Cryptography.X509Certificates.X509ContentType.Pkcs12, "secret"), TestContext.Current.CancellationToken);
            var service = Substitute.For<ITorrentService>();
            var sut = AddTorrentOptionsViewModel.CreateForTorrentFile(data.Metadata, "test.torrent", service,
                Substitute.For<ITopLevelService>(), CreateSettingsService(Path.GetTempPath()), Substitute.For<ITorrentCategoryService>());
            Assert.True(sut.IsSsl);
            await sut.AddCommand.ExecuteAsync(null);
            Assert.True(sut.HasError);
            Assert.False(sut.WasAdded);
            Assert.Equal(Peerfluence.Properties.Resources.AddTorrent_SslCertificateRequired, sut.ErrorMessage);
            sut.SslCertificatePath = path;
            sut.SslCertificatePassword = "wrong";
            await sut.AddCommand.ExecuteAsync(null);
            Assert.True(sut.HasError);
            // Says what to check, rather than passing on the cryptography library's own words.
            Assert.Equal(Peerfluence.Properties.Resources.AddTorrent_SslCertificateUnreadable, sut.ErrorMessage);
            await service.DidNotReceive().AddTorrentAsync(Arg.Any<TorrentFile>(), Arg.Any<AddTorrentOptions>(), Arg.Any<CancellationToken>());

            byte[]? exported = null;
            service.AddTorrentAsync(data.Metadata, Arg.Any<AddTorrentOptions>(), Arg.Any<CancellationToken>()).Returns(call =>
            {
                var certificate = call.Arg<AddTorrentOptions>().SslCertificate!;
                Assert.True(certificate.HasPrivateKey);
                exported = certificate.Export(System.Security.Cryptography.X509Certificates.X509ContentType.Pkcs12);
                return Task.FromResult(Substitute.For<ITorrent>());
            });
            sut.SslCertificatePassword = "secret";
            await sut.AddCommand.ExecuteAsync(null);
            Assert.True(sut.WasAdded);
            Assert.False(sut.HasError);
            Assert.NotEmpty(exported!);
            Assert.Empty(sut.SslCertificatePassword);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task RestoredSslCertificate_CanBeRetriedAfterAuthorizationFailure()
    {
        using var data = new SslTorrentTestData();
        var path = Path.GetTempFileName();
        try
        {
            await File.WriteAllBytesAsync(path, data.Certificate.Export(System.Security.Cryptography.X509Certificates.X509ContentType.Pkcs12), TestContext.Current.CancellationToken);
            var original = Substitute.For<ITorrent>();
            original.IsSsl.Returns(true);
            original.ExportTorrentFile().Returns(data.Metadata);
            original.Files.DownloadPath.Returns(Path.GetTempPath());
            original.Name.Returns(data.Metadata.Name);
            var service = Substitute.For<ITorrentService>();
            service.StartAsync(original, Arg.Any<CancellationToken>()).Returns(
                Task.FromException(new System.Security.Authentication.AuthenticationException("Rejected")),
                Task.CompletedTask);
            var sut = AddTorrentOptionsViewModel.CreateForSslCertificate(original, service,
                Substitute.For<ITopLevelService>(), CreateSettingsService(Path.GetTempPath()));
            Assert.False(sut.IsNewTorrent);
            sut.SslCertificatePath = path;
            await sut.AddCommand.ExecuteAsync(null);
            Assert.True(sut.HasError);
            Assert.False(sut.WasAdded);
            Assert.False(original.QueueAutoStart);
            await sut.AddCommand.ExecuteAsync(null);
            Assert.True(sut.WasAdded);
            await service.Received(2).SetSslCertificateAsync(original, Arg.Any<System.Security.Cryptography.X509Certificates.X509Certificate2>(), Arg.Any<CancellationToken>());
            await service.Received(2).StartAsync(original, Arg.Any<CancellationToken>());
        }
        finally { File.Delete(path); }
    }

    /// <summary>
    /// The engine says why as an argument exception, whose message ends in the name of a parameter.
    /// </summary>
    [Fact]
    public async Task ACertificateTheEngineRefuses_IsReportedInTheDialog_AndNothingStarts()
    {
        using var data = new SslTorrentTestData();
        var path = Path.GetTempFileName();
        try
        {
            await File.WriteAllBytesAsync(path, data.Certificate.Export(System.Security.Cryptography.X509Certificates.X509ContentType.Pkcs12), TestContext.Current.CancellationToken);
            var torrent = Substitute.For<ITorrent>();
            torrent.IsSsl.Returns(true);
            torrent.ExportTorrentFile().Returns(data.Metadata);
            torrent.Files.DownloadPath.Returns(Path.GetTempPath());
            var service = Substitute.For<ITorrentService>();
            service.SetSslCertificateAsync(torrent, Arg.Any<System.Security.Cryptography.X509Certificates.X509Certificate2>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromException(new ArgumentException("Not issued for this torrent.", "certificate")));
            var sut = AddTorrentOptionsViewModel.CreateForSslCertificate(torrent, service,
                Substitute.For<ITopLevelService>(), CreateSettingsService(Path.GetTempPath()));
            sut.SslCertificatePath = path;

            await sut.AddCommand.ExecuteAsync(null);

            Assert.Equal(Peerfluence.Properties.Resources.AddTorrent_SslCertificateRejected, sut.ErrorMessage);
            Assert.False(sut.WasAdded);
            await service.DidNotReceive().StartAsync(torrent, Arg.Any<CancellationToken>());
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task AFailedAdd_SaysWhatToDoAboutIt_AndStaysOpen()
    {
        var service = Substitute.For<ITorrentService>();
        service.AddMagnetAsync(Arg.Any<string>(), Arg.Any<AddTorrentOptions>(), Arg.Any<CancellationToken>())
            .Returns<Task<ITorrent>>(_ => throw new PeerSharp.Exceptions.TorrentAlreadyExistsException(Substitute.For<ITorrent>()));
        var sut = AddTorrentOptionsViewModel.CreateForMagnet(
            "magnet:?xt=urn:btih:AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA&dn=Test",
            service,
            Substitute.For<ITopLevelService>(),
            CreateSettingsService(Path.GetTempPath()), Substitute.For<ITorrentCategoryService>());

        await sut.AddCommand.ExecuteAsync(null);

        Assert.Equal(Peerfluence.Properties.Resources.AddTorrent_AlreadyAdded, sut.ErrorMessage);
        Assert.False(sut.WasAdded);
    }

    [Fact]
    public void AddFailures_TheUserCanFix_AreSaidInTheirTerms()
    {
        Assert.Equal(
            Peerfluence.Properties.Resources.AddTorrent_AlreadyAdded,
            AddTorrentOptionsViewModel.DescribeAddFailure(new PeerSharp.Exceptions.TorrentAlreadyExistsException(Substitute.For<ITorrent>())));
        Assert.Equal(
            Peerfluence.Properties.Resources.AddTorrent_FolderNotWritable,
            AddTorrentOptionsViewModel.DescribeAddFailure(new UnauthorizedAccessException("Access to the path is denied.")));
    }

    /// <summary>
    /// Anything else keeps the engine's words, which may be all there is to go on, after a sentence
    /// saying what they are about.
    /// </summary>
    [Fact]
    public void AnUnforeseenAddFailure_IsIntroduced_RatherThanShownBare()
    {
        var described = AddTorrentOptionsViewModel.DescribeAddFailure(new InvalidOperationException("Engine is not running"));

        Assert.Equal(string.Format(Peerfluence.Properties.Resources.AddTorrent_Failed, "Engine is not running"), described);
    }

    [Fact]
    public void BuildOptions_MapsUserChoicesToAddTorrentOptions()
    {
        var sut = AddTorrentOptionsViewModel.CreateForMagnet(
            "magnet:?xt=urn:btih:AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA&dn=Test",
            Substitute.For<ITorrentService>(),
            Substitute.For<ITopLevelService>(),
            CreateSettingsService("C:\\Downloads"), Substitute.For<ITorrentCategoryService>());

        sut.DownloadPath = "C:\\Downloads\\Test";
        sut.StartImmediately = false;
        sut.DownloadLimitKiBPerSecond = 128;
        sut.UploadLimitKiBPerSecond = 64;
        sut.QueuePriority = 7;
        sut.RatioLimit = 1.5f;
        sut.SeedTimeLimitMinutes = 45;
        sut.AdditionalTrackers = "udp://tracker.example:80\r\nudp://tracker.example:80\nhttps://tracker.two/announce";
        sut.Files.Add(new AddTorrentFileOptionViewModel(1, "b.bin", 200) { IsSelected = false });
        sut.Files.Add(new AddTorrentFileOptionViewModel(0, "a.bin", 100) { Priority = Priority.High });

        var options = sut.BuildOptions();

        Assert.Equal("C:\\Downloads\\Test", options.DownloadPath);
        Assert.False(options.StartImmediately);
        Assert.Equal(128 * 1024, options.DownloadLimitBytesPerSecond);
        Assert.Equal(64 * 1024, options.UploadLimitBytesPerSecond);
        Assert.Equal(7, options.QueuePriority);
        Assert.Equal(1.5f, options.RatioLimit);
        Assert.Equal(TimeSpan.FromMinutes(45), options.SeedTimeLimit);
        Assert.Equal(["udp://tracker.example:80", "https://tracker.two/announce"], options.AdditionalTrackers);
        Assert.Collection(
            options.FileSelections!,
            file =>
            {
                Assert.True(file.Selected);
                Assert.Equal(Priority.High, file.Priority);
            },
            file =>
            {
                Assert.False(file.Selected);
                Assert.Equal(Priority.DoNotDownload, file.Priority);
            });
    }

    [Fact]
    public async Task AddCommand_WhenSkipIsChecked_DisablesFutureAddOptions()
    {
        var torrentService = Substitute.For<ITorrentService>();
        torrentService
            .AddMagnetAsync(Arg.Any<string>(), Arg.Any<PeerSharp.Config.AddTorrentOptions>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(Substitute.For<ITorrent>()));

        var settingsService = CreateSettingsService("C:\\Downloads");
        settingsService.SaveAsync(Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);

        var sut = AddTorrentOptionsViewModel.CreateForMagnet(
            "magnet:?xt=urn:btih:AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA&dn=Test",
            torrentService,
            Substitute.For<ITopLevelService>(),
            settingsService, Substitute.For<ITorrentCategoryService>());
        sut.SkipThisStepNextTime = true;

        await sut.AddCommand.ExecuteAsync(null);

        Assert.False(settingsService.Current.ShowAddTorrentOptions);
        await settingsService.Received(1).SaveAsync(Arg.Any<CancellationToken>());
        Assert.True(sut.WasAdded);
    }

    [Fact]
    public void ApplyMetadataPreview_UpdatesMagnetDetailsAndFileList()
    {
        var sut = AddTorrentOptionsViewModel.CreateForMagnet(
            "magnet:?xt=urn:btih:AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA&dn=Test",
            Substitute.For<ITorrentService>(),
            Substitute.For<ITopLevelService>(),
            CreateSettingsService("C:\\Downloads"), Substitute.For<ITorrentCategoryService>());
        var preview = new MagnetMetadataPreview(
            "Resolved torrent",
            "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb",
            "V1",
            300,
            2,
            12,
            16384,
            IsPrivate: false,
            [
                new MagnetMetadataPreviewFile(0, "a.bin", 100),
                new MagnetMetadataPreviewFile(1, "b.bin", 200)
            ],
            ["udp://tracker.example:80", "https://tracker.two/announce"]);

        Assert.True(sut.IsMetadataPending);

        sut.ApplyMetadataPreview(preview);

        Assert.Equal("Resolved torrent", sut.Name);
        Assert.Equal("bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb", sut.Hash);
        Assert.Equal("V1", sut.VersionLabel);
        Assert.Equal(300, sut.TotalSizeBytes);
        Assert.Equal(2, sut.FileCount);
        Assert.Equal(12, sut.PieceCount);
        Assert.Equal(16384, sut.PieceSizeBytes);
        // No torrent file in this preview, so it is still added as a magnet, and the service gives it
        // its own folder in this one once the engine has the metadata.
        Assert.Equal("C:\\Downloads", sut.DownloadPath);
        Assert.True(sut.HasFiles);
        Assert.False(sut.IsMetadataPending);
        Assert.Equal($"udp://tracker.example:80{Environment.NewLine}https://tracker.two/announce", sut.ExistingTrackers);
        Assert.Collection(
            sut.Files,
            file =>
            {
                Assert.Equal(0, file.Index);
                Assert.Equal("a.bin", file.Path);
                Assert.Equal(100, file.SizeBytes);
            },
            file =>
            {
                Assert.Equal(1, file.Index);
                Assert.Equal("b.bin", file.Path);
                Assert.Equal(200, file.SizeBytes);
            });
    }

    /// <summary>
    /// A category's folder is shared by every download filed under it. A magnet with its metadata is
    /// added as a torrent file, exactly where it is told, so it has to be given its own folder there
    /// or its files land loose among the others - whichever of the two arrives first.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AMagnetFiledUnderACategory_GetsItsOwnFolderThereOnceItsNameIsKnown(bool categoryFirst)
    {
        var categories = Substitute.For<ITorrentCategoryService>();
        categories.Categories.Returns([new TorrentCategory("Movies", "D:\\Movies")]);
        categories.ResolveSavePath("Movies").Returns("D:\\Movies");
        var sut = AddTorrentOptionsViewModel.CreateForMagnet(
            "magnet:?xt=urn:btih:AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA&dn=Test",
            Substitute.For<ITorrentService>(),
            Substitute.For<ITopLevelService>(),
            CreateSettingsService("C:\\Downloads"), categories);
        var torrentFile = new TorrentFileBuilder().WithName("Film").AddFile("film.mkv", new byte[10]).AddFile("film.nfo", new byte[10]).Build();
        var preview = new MagnetMetadataPreview(
            "Film", torrentFile.InfoHash.ToString(), "V1", 20, 2, 1, 16384, IsPrivate: false,
            [new MagnetMetadataPreviewFile(0, "film.mkv", 10), new MagnetMetadataPreviewFile(1, "film.nfo", 10)],
            [], torrentFile);

        if (categoryFirst)
        {
            sut.SelectedCategory = "Movies";
            // No name yet: the category's folder, and the service gives it its own once it has one.
            Assert.Equal("D:\\Movies", sut.DownloadPath);
            sut.ApplyMetadataPreview(preview);
        }
        else
        {
            sut.ApplyMetadataPreview(preview);
            sut.SelectedCategory = "Movies";
        }

        Assert.Equal(Path.Combine("D:\\Movies", "Film"), sut.DownloadPath);
    }

    /// <summary>
    /// Before the preview a magnet's folder is where it goes, and the service gives it a folder of its
    /// own there. Once the preview arrives it is added as a torrent file instead, exactly where it is
    /// told. A folder picked by hand used to be taken as the download's own folder from then on, so
    /// the same choice put the files loose or in a folder of their own depending on whether Add
    /// waited for the preview.
    /// </summary>
    [Fact]
    public void AFolderPickedBeforeThePreview_GetsTheDownloadsOwnFolderInsideIt()
    {
        var sut = AddTorrentOptionsViewModel.CreateForMagnet(
            "magnet:?xt=urn:btih:AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA&dn=Test",
            Substitute.For<ITorrentService>(),
            Substitute.For<ITopLevelService>(),
            CreateSettingsService("C:\\Downloads"), Substitute.For<ITorrentCategoryService>());

        sut.DownloadPath = "D:\\Shows";
        sut.ApplyMetadataPreview(FilmPreview());

        Assert.Equal(Path.Combine("D:\\Shows", "Film"), sut.DownloadPath);
    }

    /// <summary>
    /// Once the preview is in, the field shows the download's own folder, so a folder picked then is
    /// taken as it stands. A second preview must not nest it again.
    /// </summary>
    [Fact]
    public void AFolderPickedAfterThePreview_IsTakenAsItStands()
    {
        var sut = AddTorrentOptionsViewModel.CreateForMagnet(
            "magnet:?xt=urn:btih:AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA&dn=Test",
            Substitute.For<ITorrentService>(),
            Substitute.For<ITopLevelService>(),
            CreateSettingsService("C:\\Downloads"), Substitute.For<ITorrentCategoryService>());
        sut.ApplyMetadataPreview(FilmPreview());

        sut.DownloadPath = "D:\\Shows\\Exactly here";
        sut.ApplyMetadataPreview(FilmPreview());

        Assert.Equal("D:\\Shows\\Exactly here", sut.DownloadPath);
    }

    /// <summary>
    /// Until the name is known, the folder shown is where the download goes, not its own folder.
    /// Shown as just D:\Downloads, it read as the place the files would land.
    /// </summary>
    [Fact]
    public void AMagnetWithoutItsName_SaysItGetsAFolderOfItsOwnInside_UntilThePreviewNamesIt()
    {
        var sut = AddTorrentOptionsViewModel.CreateForMagnet(
            "magnet:?xt=urn:btih:AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA&dn=Test",
            Substitute.For<ITorrentService>(),
            Substitute.For<ITopLevelService>(),
            CreateSettingsService("C:\\Downloads"), Substitute.For<ITorrentCategoryService>());
        Assert.True(sut.GetsItsOwnFolderInside);

        sut.ApplyMetadataPreview(FilmPreview());

        Assert.False(sut.GetsItsOwnFolderInside);
    }

    /// <summary>
    /// The preview naming the folder used to append the name to whatever the field held at that
    /// moment, including a path still being typed. It waits until the field is left, and is then
    /// applied to what was typed.
    /// </summary>
    [Fact]
    public void APreviewArrivingWhileTheFolderIsTyped_WaitsUntilTheFieldIsLeft()
    {
        var sut = AddTorrentOptionsViewModel.CreateForMagnet(
            "magnet:?xt=urn:btih:AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA&dn=Test",
            Substitute.For<ITorrentService>(),
            Substitute.For<ITopLevelService>(),
            CreateSettingsService("C:\\Downloads"), Substitute.For<ITorrentCategoryService>());

        sut.IsEditingDownloadPath = true;
        sut.DownloadPath = "D:\\Sho";
        sut.ApplyMetadataPreview(FilmPreview());
        Assert.Equal("D:\\Sho", sut.DownloadPath);
        Assert.True(sut.GetsItsOwnFolderInside);

        sut.DownloadPath = "D:\\Shows";
        sut.IsEditingDownloadPath = false;

        Assert.Equal(Path.Combine("D:\\Shows", "Film"), sut.DownloadPath);
        Assert.False(sut.GetsItsOwnFolderInside);
    }

    /// <summary>
    /// Enter adds without leaving the field, so a name still waiting for it is given on the way out.
    /// </summary>
    [Fact]
    public async Task AddingWhileStillInTheField_StillGivesTheDownloadItsOwnFolder()
    {
        var preview = FilmPreview();
        var torrentService = Substitute.For<ITorrentService>();
        PeerSharp.Config.AddTorrentOptions? used = null;
        torrentService
            .AddTorrentAsync(preview.TorrentFile!, Arg.Do<PeerSharp.Config.AddTorrentOptions>(o => used = o), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(Substitute.For<ITorrent>()));
        var sut = AddTorrentOptionsViewModel.CreateForMagnet(
            "magnet:?xt=urn:btih:AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA&dn=Test",
            torrentService,
            Substitute.For<ITopLevelService>(),
            CreateSettingsService("C:\\Downloads"), Substitute.For<ITorrentCategoryService>());
        sut.IsEditingDownloadPath = true;
        sut.DownloadPath = "D:\\Shows";
        sut.ApplyMetadataPreview(preview);

        await sut.AddCommand.ExecuteAsync(null);

        Assert.Equal(Path.Combine("D:\\Shows", "Film"), used?.DownloadPath);
    }

    private static MagnetMetadataPreview FilmPreview()
    {
        var torrentFile = new TorrentFileBuilder().WithName("Film").AddFile("film.mkv", new byte[10]).AddFile("film.nfo", new byte[10]).Build();
        return new MagnetMetadataPreview(
            "Film", torrentFile.InfoHash.ToString(), "V1", 20, 2, 1, 16384, IsPrivate: false,
            [new MagnetMetadataPreviewFile(0, "film.mkv", 10), new MagnetMetadataPreviewFile(1, "film.nfo", 10)],
            [], torrentFile);
    }

    [Fact]
    public async Task AddCommand_AfterMetadataPreview_AddsFetchedTorrentFile()
    {
        var torrentFile = new TorrentFileBuilder()
            .WithName("Resolved torrent")
            .AddFile("file.bin", new byte[10])
            .Build();
        var torrentService = Substitute.For<ITorrentService>();
        torrentService
            .AddTorrentAsync(torrentFile, Arg.Any<PeerSharp.Config.AddTorrentOptions>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(Substitute.For<ITorrent>()));
        var sut = AddTorrentOptionsViewModel.CreateForMagnet(
            $"magnet:?xt=urn:btih:{torrentFile.InfoHash}",
            torrentService,
            Substitute.For<ITopLevelService>(),
            CreateSettingsService("C:\\Downloads"), Substitute.For<ITorrentCategoryService>());
        sut.ApplyMetadataPreview(new MagnetMetadataPreview(
            torrentFile.Name,
            torrentFile.InfoHash.ToString(),
            "V1",
            torrentFile.TotalSize,
            torrentFile.FileCount,
            torrentFile.PieceCount,
            torrentFile.PieceSize,
            torrentFile.IsPrivate,
            torrentFile.GetFiles().Select(file => new MagnetMetadataPreviewFile(file.Index, file.Path, file.Size)).ToList(),
            torrentFile.Trackers,
            torrentFile));

        await sut.AddCommand.ExecuteAsync(null);

        await torrentService.Received(1).AddTorrentAsync(
            torrentFile,
            Arg.Any<PeerSharp.Config.AddTorrentOptions>(),
            Arg.Any<CancellationToken>());
        await torrentService.DidNotReceive().AddMagnetAsync(
            Arg.Any<string>(),
            Arg.Any<PeerSharp.Config.AddTorrentOptions>(),
            Arg.Any<CancellationToken>());
        Assert.True(sut.WasAdded);
    }

    private static IAppSettingsService CreateSettingsService(string downloadPath)
    {
        var settingsService = Substitute.For<IAppSettingsService>();
        settingsService.Current.Returns(new AppSettings
        {
            Storage =
            {
                DownloadPath = downloadPath
            }
        });
        return settingsService;
    }

    [Fact]
    public async Task ADialogForATorrentFile_IsFilledInFromTheFileRatherThanLeftPending()
    {
        // The counterpart of CreateForMagnet: a torrent file already carries everything the dialog
        // shows, so nothing here waits on the network and the file list is populated up front.
        var path = Path.Combine(Path.GetTempPath(), $"peerfluence-add-options-{Guid.NewGuid():N}.torrent");
        await File.WriteAllBytesAsync(path, TorrentFileBytes(), TestContext.Current.CancellationToken);

        try
        {
            var sut = await AddTorrentOptionsViewModel.CreateForTorrentFileAsync(
                path,
                Substitute.For<ITorrentService>(),
                Substitute.For<ITopLevelService>(),
                CreateSettingsService(@"C:\Downloads"),
                Substitute.For<ITorrentCategoryService>());

            Assert.Equal("peerfluence-round-trip.bin", sut.Name);
            Assert.False(sut.IsMetadataPending);
            Assert.Equal(1024, sut.TotalSizeBytes);
            Assert.Equal(1, sut.FileCount);
            Assert.Single(sut.Files);

            // One file is its own name, so it goes in the download root itself - not in a folder named
            // after it, which put it at Downloads/name/name.
            Assert.Equal(@"C:\Downloads", sut.DownloadPath);
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>
    /// A minimal single-file v1 torrent, bencoded by hand so the test needs no fixture on disk.
    /// </summary>
    private static byte[] TorrentFileBytes()
    {
        const string name = "peerfluence-round-trip.bin";
        var pieces = new string(' ', 20);

        var bencoded =
            "d8:announce31:http://tracker.invalid/announce" +
            "4:infod6:lengthi1024e4:name" + name.Length + ":" + name +
            "12:piece lengthi16384e6:pieces20:" + pieces + "ee";

        return System.Text.Encoding.ASCII.GetBytes(bencoded);
    }

}
