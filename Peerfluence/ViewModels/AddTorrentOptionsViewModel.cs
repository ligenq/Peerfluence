using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Peerfluence.Core.Services;
using Peerfluence.Properties;
using PeerSharp.Config;
using PeerSharp.Exceptions;
using PeerSharp.Interfaces;

namespace Peerfluence.ViewModels;

[System.Diagnostics.CodeAnalysis.SuppressMessage(
    "Design",
    "CA1001:Types that own disposable fields should be disposable",
    Justification = "The active preview operation owns and disposes its CancellationTokenSource in FetchMetadataPreviewAsync's finally block.")]
public partial class AddTorrentOptionsViewModel : ViewModelBase
{
    private readonly ITorrentService _torrentService;
    private readonly ITopLevelService _topLevelService;
    private readonly IAppSettingsService _settingsService;
    private readonly string _source;
    private readonly bool _isMagnet;
    private CancellationTokenSource? _metadataPreviewCts;
    private TorrentFile? _previewTorrentFile;
    private ITorrent? _existingSslTorrent;

    [ObservableProperty]
    private bool _isSsl;

    [ObservableProperty]
    private string _sslCertificatePath = string.Empty;

    [ObservableProperty]
    private string _sslCertificatePassword = string.Empty;

    public bool IsNewTorrent => _existingSslTorrent == null;

    public string SubmitLabel => IsNewTorrent ? Resources.AddTorrent_Add : Resources.Downloads_Start;

    [RelayCommand]
    private async Task BrowseSslCertificateAsync()
    {
        var files = await _topLevelService.GetStorageProvider().OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = Resources.AddTorrent_SslCertificate,
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType("PKCS#12") { Patterns = ["*.pfx", "*.p12"] }]
        });
        if (files.Count > 0) SslCertificatePath = files[0].Path.LocalPath;
    }

    public static AddTorrentOptionsViewModel CreateForSslCertificate(ITorrent torrent,
        ITorrentService torrentService, ITopLevelService topLevelService, IAppSettingsService settingsService)
    {
        if (!torrent.IsSsl) throw new ArgumentException("This torrent does not require an SSL certificate.", nameof(torrent));
        var file = torrent.ExportTorrentFile();
        return new AddTorrentOptionsViewModel(torrentService, topLevelService, settingsService, string.Empty, false)
        {
            _existingSslTorrent = torrent,
            _previewTorrentFile = file,
            IsSsl = true,
            Name = torrent.Name,
            DownloadPath = torrent.Files.DownloadPath,
            FileCount = file.FileCount,
            TotalSizeBytes = file.TotalSize
        };
    }

    private AddTorrentOptionsViewModel(
        ITorrentService torrentService,
        ITopLevelService topLevelService,
        IAppSettingsService settingsService,
        string source,
        bool isMagnet)
    {
        _torrentService = torrentService;
        _topLevelService = topLevelService;
        _settingsService = settingsService;
        _source = source;
        _isMagnet = isMagnet;

        AddCommand = new AsyncRelayCommand(AddAsync, CanAdd);
        CancelCommand = new RelayCommand(RequestClose);
        Files.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(HasFiles));
            OnPropertyChanged(nameof(IsMetadataPending));
        };
    }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddCommand))]
    [NotifyPropertyChangedFor(nameof(GetsItsOwnFolderInside))]
    private string _downloadPath = string.Empty;

    /// <summary>
    /// A preview's own folder that is waiting for the reader to finish typing the folder it goes in.
    /// </summary>
    private bool _ownFolderPending;

    /// <summary>
    /// Whether the folder shown is the one the download goes in rather than the download's own
    /// folder: a magnet with no name yet, or a preview waiting to add its name. Said under the field,
    /// because otherwise <c>D:\Movies</c> is shown and <c>D:\Movies\Film</c> is what happens.
    /// </summary>
    public bool GetsItsOwnFolderInside =>
        !string.IsNullOrWhiteSpace(DownloadPath)
        && _existingSslTorrent is null
        && ((_isMagnet && _previewTorrentFile is null) || _ownFolderPending);

    /// <summary>
    /// Whether the reader is in the destination field. Set by the view, which is what knows.
    /// </summary>
    /// <remarks>
    /// A preview arriving gives the folder the download's name. Done while someone is typing, it
    /// appended the name to a half-typed path under their cursor, so it waits until they leave the
    /// field and is then applied to what they typed.
    /// </remarks>
    public bool IsEditingDownloadPath
    {
        get;
        set
        {
            if (field == value)
            {
                return;
            }

            field = value;
            if (!value)
            {
                ApplyPendingOwnFolder();
            }
        }
    }

    private void ApplyPendingOwnFolder()
    {
        if (!_ownFolderPending)
        {
            return;
        }

        _ownFolderPending = false;
        if (!string.IsNullOrWhiteSpace(DownloadPath))
        {
            DownloadPath = FolderFor(DownloadPath.Trim());
        }

        OnPropertyChanged(nameof(GetsItsOwnFolderInside));
    }

    [ObservableProperty]
    private bool _startImmediately = true;

    [ObservableProperty]
    private string _additionalTrackers = string.Empty;

    [ObservableProperty]
    private int _downloadLimitKiBPerSecond;

    [ObservableProperty]
    private int _uploadLimitKiBPerSecond;

    [ObservableProperty]
    private int _queuePriority;

    [ObservableProperty]
    private float _ratioLimit;

    [ObservableProperty]
    private int _seedTimeLimitMinutes;

    [ObservableProperty]
    private bool _skipThisStepNextTime;

    [ObservableProperty]
    private string _errorMessage = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddCommand))]
    private bool _isBusy;

    [ObservableProperty]
    private bool _isFetchingMetadata;

    [ObservableProperty]
    private string _metadataStatusText = string.Empty;

    [ObservableProperty]
    private string _name = string.Empty;

    [ObservableProperty]
    private string _sourceLabel = string.Empty;

    [ObservableProperty]
    private string _hash = string.Empty;

    [ObservableProperty]
    private string _versionLabel = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasExistingTrackers))]
    private string _existingTrackers = string.Empty;

    [ObservableProperty]
    private long _totalSizeBytes;

    [ObservableProperty]
    private int _fileCount;

    [ObservableProperty]
    private int _pieceCount;

    [ObservableProperty]
    private long _pieceSizeBytes;

    [ObservableProperty]
    private bool _isPrivate;

    public event Action? OnRequestClose;

    public IAsyncRelayCommand AddCommand { get; }

    public IRelayCommand CancelCommand { get; }

    public ObservableCollection<AddTorrentFileOptionViewModel> Files { get; } = new();

    public string Title => _isMagnet ? Resources.Downloads_AddMagnet : Resources.Downloads_AddTorrent;

    public bool HasFiles => Files.Count > 0;

    public bool IsMagnet => _isMagnet;

    public bool IsMetadataPending => IsMagnet && !HasFiles;

    /// <summary>How much of the magnet's metadata has arrived, from 0 to 1.</summary>
    public double MetadataProgress
    {
        get;
        private set => SetProperty(ref field, value);
    }

    /// <summary>
    /// Whether anything has arrived yet. Until it has there is nothing to show a proportion of, so
    /// the bar stays indeterminate rather than sitting at a confident zero.
    /// </summary>
    public bool HasMetadataProgress
    {
        get;
        private set => SetProperty(ref field, value);
    }

    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);

    public bool HasExistingTrackers => !string.IsNullOrWhiteSpace(ExistingTrackers);

    public bool WasAdded { get; private set; }

    /// <summary>The categories on offer, with an empty first entry for filing this under nothing.</summary>
    public ObservableCollection<string> Categories { get; } = new();

    /// <summary>
    /// The category this torrent is being filed under. Choosing one that has a save path of its own
    /// redirects the download there, which is the reason most people define categories at all.
    /// </summary>
    public string SelectedCategory
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                ApplyCategorySavePath();
            }
        }
    } = string.Empty;

    public bool HasCategories => Categories.Count > 1;

    private ITorrentCategoryService? _categoryService;

    private void LoadCategories(ITorrentCategoryService categoryService)
    {
        _categoryService = categoryService;

        // The empty entry is the "no category" choice, and has to be first so it is what a torrent
        // gets when nobody picks anything.
        Categories.Add(string.Empty);
        foreach (var category in categoryService.Categories)
        {
            Categories.Add(category.Name);
        }

        OnPropertyChanged(nameof(HasCategories));
    }

    /// <summary>
    /// Points the download at the category's folder, under a folder named for the torrent so that two
    /// downloads in one category do not unpack over each other.
    /// </summary>
    private void ApplyCategorySavePath()
    {
        if (_categoryService?.ResolveSavePath(SelectedCategory) is not { } savePath)
        {
            return;
        }

        // A magnet whose metadata has not arrived has no name to give a folder yet. It goes to the
        // category's folder itself, and the service moves it into its own folder there once the
        // metadata names it. Once the preview has the name, it is added as a torrent and gets its
        // folder here, as a torrent file does.
        // Named here already, so a name still waiting for the field to be left is not added twice.
        _ownFolderPending = false;
        DownloadPath = _isMagnet && _previewTorrentFile is null ? savePath : FolderFor(savePath);
        OnPropertyChanged(nameof(GetsItsOwnFolderInside));
    }

    /// <summary>
    /// Where the download goes when <paramref name="root"/> is the folder chosen for it: its own folder
    /// there for several files, the folder itself for one - the layout the service and Transmission
    /// clients use, so what is shown here is where it lands.
    /// </summary>
    private string FolderFor(string root) =>
        _previewTorrentFile is { } torrentFile ? TorrentFolder.For(root, torrentFile) : TorrentFolder.Within(root, Name);

    public static async Task<AddTorrentOptionsViewModel> CreateForTorrentFileAsync(
        string torrentPath,
        ITorrentService torrentService,
        ITopLevelService topLevelService,
        IAppSettingsService settingsService,
        ITorrentCategoryService categoryService)
    {
        var torrentFile = await TorrentFile.LoadAsync(torrentPath);
        return CreateForTorrentFile(torrentFile, torrentPath, torrentService, topLevelService, settingsService, categoryService);
    }

    public static AddTorrentOptionsViewModel CreateForTorrentFile(TorrentFile torrentFile, string torrentPath,
        ITorrentService torrentService, ITopLevelService topLevelService, IAppSettingsService settingsService,
        ITorrentCategoryService categoryService)
    {
        var model = new AddTorrentOptionsViewModel(torrentService, topLevelService, settingsService, torrentPath, isMagnet: false)
        {
            // Kept so the add reuses the file we already parsed rather than reading it a second time.
            _previewTorrentFile = torrentFile,
            Name = torrentFile.Name,
            SourceLabel = torrentPath,
            Hash = torrentFile.InfoHash.IsEmpty ? torrentFile.InfoHashV2.ToString() : torrentFile.InfoHash.ToString(),
            VersionLabel = GetVersionLabel(torrentFile.IsV1, torrentFile.IsV2, torrentFile.IsHybrid),
            TotalSizeBytes = torrentFile.TotalSize,
            FileCount = torrentFile.FileCount,
            PieceCount = torrentFile.PieceCount,
            PieceSizeBytes = torrentFile.PieceSize,
            IsPrivate = torrentFile.IsPrivate,
            IsSsl = torrentFile.IsSsl,
            ExistingTrackers = string.Join(Environment.NewLine, torrentFile.Trackers),
            DownloadPath = TorrentFolder.For(GetDefaultDownloadPath(settingsService), torrentFile)
        };

        foreach (var file in torrentFile.GetFiles())
        {
            model.Files.Add(new AddTorrentFileOptionViewModel(file.Index, file.Path, file.Size));
        }

        model.LoadCategories(categoryService);
        return model;
    }

    public static AddTorrentOptionsViewModel CreateForMagnet(
        string magnetUri,
        ITorrentService torrentService,
        ITopLevelService topLevelService,
        IAppSettingsService settingsService,
        ITorrentCategoryService categoryService)
    {
        var magnet = MagnetLink.Parse(magnetUri);
        var model = new AddTorrentOptionsViewModel(torrentService, topLevelService, settingsService, magnetUri, isMagnet: true)
        {
            Name = string.IsNullOrWhiteSpace(magnet.DisplayName) ? Resources.AddTorrent_MagnetFallbackName : magnet.DisplayName!,
            SourceLabel = magnetUri,
            Hash = magnet.InfoHash.IsEmpty ? magnet.InfoHashV2.ToString() : magnet.InfoHash.ToString(),
            VersionLabel = GetVersionLabel(magnet.IsV1, magnet.IsV2, magnet.IsHybrid),
            ExistingTrackers = string.Join(Environment.NewLine, magnet.Trackers),
            DownloadPath = GetDefaultDownloadPath(settingsService)
        };

        model.LoadCategories(categoryService);
        return model;
    }

    public void StartMetadataPreview(IMagnetMetadataPreviewService previewService, TimeSpan timeout)
    {
        if (!_isMagnet)
        {
            return;
        }

        _metadataPreviewCts?.Cancel();
        _metadataPreviewCts = new CancellationTokenSource();
        IsFetchingMetadata = true;
        MetadataStatusText = Resources.Status_FetchingMetadata;
        _ = FetchMetadataPreviewAsync(previewService, timeout, _metadataPreviewCts);
    }

    internal void ApplyMetadataPreview(MagnetMetadataPreview preview)
    {
        var firstTorrentFile = _previewTorrentFile is null && preview.TorrentFile is not null;
        _previewTorrentFile = preview.TorrentFile;
        IsSsl = preview.TorrentFile?.IsSsl == true;
        Name = preview.Name;
        Hash = preview.Hash;
        VersionLabel = preview.VersionLabel;
        TotalSizeBytes = preview.TotalSizeBytes;
        FileCount = preview.FileCount;
        PieceCount = preview.PieceCount;
        PieceSizeBytes = preview.PieceSizeBytes;
        IsPrivate = preview.IsPrivate;
        ExistingTrackers = string.Join(Environment.NewLine, preview.Trackers);

        // Until now the folder was one for a magnet, which has no name to give a folder of its own:
        // where it goes, whether the default, a category's or one picked by hand, and the service
        // gives it its own folder there once the metadata names it. Added with the preview, it is a
        // torrent file instead, which the service adds exactly where it is told, so it gets that
        // folder here. Otherwise a folder picked before the preview would hold the download loose
        // if Add waited for the preview, and in a folder of its own if it did not. A folder picked
        // after the preview is shown with the name already in it, so it is taken as it stands.
        //
        // Not when the preview has no torrent file: it is still added as a magnet then, and the
        // service would give it a folder inside this one.
        if (firstTorrentFile && !string.IsNullOrWhiteSpace(DownloadPath))
        {
            _ownFolderPending = true;
            if (!IsEditingDownloadPath)
            {
                ApplyPendingOwnFolder();
            }
        }

        OnPropertyChanged(nameof(GetsItsOwnFolderInside));

        Files.Clear();
        foreach (var file in preview.Files)
        {
            Files.Add(new AddTorrentFileOptionViewModel(file.Index, file.Path, file.SizeBytes));
        }

        OnPropertyChanged(nameof(IsMetadataPending));
    }

    partial void OnErrorMessageChanged(string value)
    {
        OnPropertyChanged(nameof(HasError));
    }

    private async Task BrowseDownloadPathAsync()
    {
        var folders = await _topLevelService.GetStorageProvider().OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = Resources.Settings_DownloadFolderPicker_Title,
            AllowMultiple = false
        });

        var folder = folders.Count > 0 ? folders[0] : null;
        if (folder != null)
        {
            DownloadPath = folder.Path.LocalPath;
        }
    }

    [RelayCommand]
    private Task BrowseDownloadPath()
    {
        return BrowseDownloadPathAsync();
    }

    private bool CanAdd()
    {
        return !IsBusy && !string.IsNullOrWhiteSpace(DownloadPath);
    }

    private async Task AddAsync()
    {
        ErrorMessage = string.Empty;

        // Checked before anything else happens, so a mistyped password leaves the metadata preview
        // running and the dialog exactly as it was.
        X509Certificate2? certificate = null;
        if (IsSsl && LoadSslCertificate(out certificate) is { } certificateProblem)
        {
            ErrorMessage = certificateProblem;
            return;
        }

        using var ownedCertificate = certificate;
        try
        {
            IsBusy = true;

            // Only cancelled, not awaited: a preview's torrent makes no claim on the info hash, so
            // the add no longer has to wait out an unwind that is already under way.
            CancelMetadataPreview();

            // Enter adds without leaving the field, so a folder still waiting for its name gets it now.
            ApplyPendingOwnFolder();
            var options = BuildOptions();
            options.SslCertificate = certificate;
            ITorrent added;
            if (_existingSslTorrent != null)
            {
                await _torrentService.SetSslCertificateAsync(_existingSslTorrent, certificate!);
                added = _existingSslTorrent;
                try { await _torrentService.StartAsync(added); }
                catch { added.QueueAutoStart = false; throw; }
            }
            else if (_previewTorrentFile != null)
            {
                // Both a .torrent file and a magnet whose preview resolved end up here; adding the
                // parsed file spares the magnet a second metadata download.
                added = await _torrentService.AddTorrentAsync(_previewTorrentFile, options);
            }
            else
            {
                added = await _torrentService.AddMagnetAsync(_source, options);
            }

            // Filed after the add, because the assignment is keyed by info hash and a magnet has no
            // usable one until the engine has taken it.
            if (SelectedCategory.Length > 0 && _categoryService != null)
            {
                await _categoryService.AssignAsync(added.PrimaryHash(), SelectedCategory);
            }

            if (SkipThisStepNextTime)
            {
                _settingsService.Current.ShowAddTorrentOptions = false;
                await _settingsService.SaveAsync(default);
            }

            WasAdded = true;
            RequestClose();
        }
        catch (ArgumentException) when (_existingSslTorrent != null)
        {
            // The engine's message names its parameter, and only this can be wrong with what was given.
            ErrorMessage = Resources.AddTorrent_SslCertificateRejected;
        }
        catch (Exception ex)
        {
            ErrorMessage = DescribeAddFailure(ex);
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>
    /// Says why an add failed in terms of what the user can change in this dialog, where there is
    /// such a thing.
    /// </summary>
    /// <remarks>
    /// Anything else keeps the engine's own words after a sentence of ours. They are often all
    /// there is to go on, and a bare "it failed" would leave nobody anything to try.
    /// </remarks>
    internal static string DescribeAddFailure(Exception failure)
    {
        return failure switch
        {
            TorrentAlreadyExistsException => Resources.AddTorrent_AlreadyAdded,
            UnauthorizedAccessException => Resources.AddTorrent_FolderNotWritable,
            _ => string.Format(Resources.AddTorrent_Failed, failure.Message)
        };
    }

    /// <summary>
    /// Opens the chosen certificate with the password given.
    /// </summary>
    /// <returns>What is wrong with the certificate, or <see langword="null"/> once it is loaded.</returns>
    private string? LoadSslCertificate(out X509Certificate2? certificate)
    {
        certificate = null;
        if (string.IsNullOrWhiteSpace(SslCertificatePath))
        {
            return Resources.AddTorrent_SslCertificateRequired;
        }

        X509Certificate2 loaded;
        try
        {
            loaded = X509CertificateLoader.LoadPkcs12FromFile(
                SslCertificatePath.Trim(), SslCertificatePassword, X509KeyStorageFlags.EphemeralKeySet | X509KeyStorageFlags.Exportable);
        }
        catch (Exception ex) when (ex is CryptographicException or IOException or UnauthorizedAccessException)
        {
            // A wrong password and a damaged file both arrive as CryptographicException, and the
            // loader does not say which; the message names both.
            return Resources.AddTorrent_SslCertificateUnreadable;
        }

        if (!loaded.HasPrivateKey)
        {
            loaded.Dispose();
            return Resources.AddTorrent_SslCertificateRequired;
        }

        certificate = loaded;
        return null;
    }

    internal AddTorrentOptions BuildOptions()
    {
        var options = new AddTorrentOptions
        {
            DownloadPath = DownloadPath.Trim(),
            StartImmediately = StartImmediately,
            QueuePriority = QueuePriority,
            DownloadLimitBytesPerSecond = ToBytesPerSecond(DownloadLimitKiBPerSecond),
            UploadLimitBytesPerSecond = ToBytesPerSecond(UploadLimitKiBPerSecond),
            RatioLimit = RatioLimit > 0 ? RatioLimit : null,
            SeedTimeLimit = SeedTimeLimitMinutes > 0 ? TimeSpan.FromMinutes(SeedTimeLimitMinutes) : null
        };

        var trackers = ParseTrackers(AdditionalTrackers);
        if (trackers.Count > 0)
        {
            options.AdditionalTrackers = trackers;
        }

        if (Files.Count > 0)
        {
            options.FileSelections = Files
                .OrderBy(file => file.Index)
                .Select(file => new FileSelection(file.IsSelected, file.IsSelected ? file.Priority : Priority.DoNotDownload))
                .ToList();
        }

        return options;
    }

    private void RequestClose()
    {
        CancelMetadataPreview();
        SslCertificatePassword = string.Empty;
        OnRequestClose?.Invoke();
    }

    private async Task FetchMetadataPreviewAsync(
        IMagnetMetadataPreviewService previewService,
        TimeSpan timeout,
        CancellationTokenSource cancellationTokenSource)
    {
        var cancellationToken = cancellationTokenSource.Token;

        try
        {
            // Reported straight onto the UI thread rather than through RunOnUiThreadAsync per
            // update: Progress<T> already captures the context it was created on, and the fetch
            // sends one of these per metadata piece.
            var progress = new Progress<double>(value =>
            {
                MetadataProgress = value;
                HasMetadataProgress = value > 0;
            });

            var preview = await previewService.FetchAsync(_source, timeout, progress, cancellationToken).ConfigureAwait(false);
            if (cancellationToken.IsCancellationRequested)
            {
                return;
            }

            await RunOnUiThreadAsync(() =>
            {
                if (preview == null)
                {
                    MetadataStatusText = Resources.AddTorrent_MetadataPreviewUnavailable;
                    return;
                }

                MetadataStatusText = string.Empty;
                ApplyMetadataPreview(preview);
            }).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
        catch
        {
            // Metadata preview is opportunistic; the user can still add the magnet. Say so rather
            // than leaving "fetching metadata" on screen for a fetch that has already given up.
            await RunOnUiThreadAsync(() =>
            {
                if (!cancellationToken.IsCancellationRequested)
                {
                    MetadataStatusText = Resources.AddTorrent_MetadataPreviewUnavailable;
                }
            }).ConfigureAwait(false);
        }
        finally
        {
            await RunOnUiThreadAsync(() =>
            {
                if (ReferenceEquals(_metadataPreviewCts, cancellationTokenSource))
                {
                    _metadataPreviewCts = null;
                    IsFetchingMetadata = false;
                }

                cancellationTokenSource.Dispose();
            }).ConfigureAwait(false);
        }
    }

    private void CancelMetadataPreview()
    {
        _metadataPreviewCts?.Cancel();
        _metadataPreviewCts = null;
        IsFetchingMetadata = false;
        MetadataStatusText = string.Empty;
    }

    private static Task RunOnUiThreadAsync(Action action)
    {
        if (Dispatcher.UIThread.CheckAccess())
        {
            action();
            return Task.CompletedTask;
        }

        return Dispatcher.UIThread.InvokeAsync(action).GetTask();
    }

    private static IReadOnlyList<string> ParseTrackers(string value)
    {
        return value
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// Turns the kibibytes-per-second the dialog shows into the bytes the engine takes. Null is
    /// "no per-torrent limit", which is what zero and below mean here.
    /// </summary>
    /// <remarks>
    /// Multiplied in <see langword="long"/> space. It used to be <c>checked</c> <see langword="int"/>
    /// arithmetic, which was right while the engine took an <c>int</c>: anything above about 2 GiB/s
    /// had nowhere to go, so throwing beat wrapping. PeerSharp 3.2 widened these to <c>long</c>, and
    /// an overflow at that point would now be this method inventing a ceiling the engine does not
    /// have - out of a number the user typed into a box.
    /// </remarks>
    private static long? ToBytesPerSecond(int kibPerSecond)
    {
        return kibPerSecond > 0 ? (long)kibPerSecond * 1024 : null;
    }

    private static string GetDefaultDownloadPath(IAppSettingsService settingsService)
    {
        return string.IsNullOrWhiteSpace(settingsService.Current.Storage.DownloadPath)
            ? settingsService.CreateDefaultSettings().Storage.DownloadPath
            : settingsService.Current.Storage.DownloadPath;
    }

    private static string GetVersionLabel(bool isV1, bool isV2, bool isHybrid)
    {
        if (isHybrid)
        {
            return "V1 + V2";
        }

        if (isV2)
        {
            return "V2";
        }

        return isV1 ? "V1" : Resources.Common_Unknown;
    }
}
