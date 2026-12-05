using Peerfluence.Theme.Controls;
using System.Collections.ObjectModel;
using System.IO.Abstractions;
using System.Runtime.Serialization;
using System.Threading.Channels;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Peerfluence.Core.Services;
using Peerfluence.Services;
using Peerfluence.Core;
using Peerfluence.ViewModels;

namespace Peerfluence.HeadlessTests;

internal static class TestHelpers
{
    public static DownloadsViewModel CreateDownloadsViewModel(
        ITorrentService? torrentService = null,
        ITorrentSelectionService? selectionService = null,
        ILocalizationService? localizationService = null,
        ITopLevelService? topLevelService = null,
        IDialogService? dialogService = null,
        IAppSettingsService? settingsService = null,
        DetailsViewModel? detailsViewModel = null)
    {
        torrentService ??= Substitute.For<ITorrentService>();
        selectionService ??= new TorrentSelectionService(Substitute.For<IAppMessenger>());
        localizationService ??= new LocalizationService();
        topLevelService ??= Substitute.For<ITopLevelService>();
        dialogService ??= Substitute.For<IDialogService>();
        settingsService ??= new AppSettingsService(new AppPaths(), Substitute.For<IAppSettingsStore>(), new FileSystem());

        // Workaround: DownloadsViewModel constructor starts background tasks
#pragma warning disable SYSLIB0050
        var vm = (DownloadsViewModel)FormatterServices.GetUninitializedObject(typeof(DownloadsViewModel));
#pragma warning restore SYSLIB0050

        var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        var fields = typeof(DownloadsViewModel).GetFields(flags);

        fields.First(f => f.Name == "_torrentService").SetValue(vm, torrentService);
        fields.First(f => f.Name == "_selectionService").SetValue(vm, selectionService);
        fields.First(f => f.Name == "_localizationService").SetValue(vm, localizationService);
        fields.First(f => f.Name == "_topLevelService").SetValue(vm, topLevelService);
        fields.First(f => f.Name == "_dialogService").SetValue(vm, dialogService);
        fields.First(f => f.Name == "_settingsService").SetValue(vm, settingsService);

        // Always set, not only when the caller supplied one: the real constructor always assigns it,
        // and MainWindowViewModel reaches through it to hand the details pane the dialog manager.
        detailsViewModel ??= CreateDetailsViewModel();
        fields.First(f => f.Name == "<SelectedTorrentDetailViewModel>k__BackingField").SetValue(vm, detailsViewModel);

        fields.First(f => f.Name == "<Torrents>k__BackingField").SetValue(vm, new ObservableCollection<TorrentListItemViewModel>());

        // Field initializers do not run on an uninitialized object, so Dispose would fault on these.
        // A view model that cannot be disposed cannot be hosted by a window a test closes.
        fields.First(f => f.Name == "_loopCts").SetValue(vm, new CancellationTokenSource());
        fields.First(f => f.Name == "_alertChannel").SetValue(
            vm,
            Channel.CreateBounded<TorrentAlertEventArgs>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropOldest }));

        // Initialize commands
        fields.First(f => f.Name == "<AddTorrentCommand>k__BackingField").SetValue(vm, new AsyncRelayCommand(() => Task.CompletedTask));
        fields.First(f => f.Name == "<AddMagnetCommand>k__BackingField").SetValue(vm, new AsyncRelayCommand(() => Task.CompletedTask));
        fields.First(f => f.Name == "<ClearStatusCommand>k__BackingField").SetValue(vm, new RelayCommand(() => vm.StatusMessage = string.Empty));
        fields.First(f => f.Name == "<CreateTorrentCommand>k__BackingField").SetValue(vm, new AsyncRelayCommand(() => Task.CompletedTask));
        fields.First(f => f.Name == "<StartSelectedCommand>k__BackingField").SetValue(vm, new AsyncRelayCommand(() => Task.CompletedTask));
        fields.First(f => f.Name == "<StopSelectedCommand>k__BackingField").SetValue(vm, new AsyncRelayCommand(() => Task.CompletedTask));
        fields.First(f => f.Name == "<RemoveSelectedCommand>k__BackingField").SetValue(vm, new AsyncRelayCommand(() => Task.CompletedTask));
        fields.First(f => f.Name == "<OpenFolderCommand>k__BackingField").SetValue(vm, new RelayCommand(() => { }));
        fields.First(f => f.Name == "<CopyHashCommand>k__BackingField").SetValue(vm, new AsyncRelayCommand(() => Task.CompletedTask));
        fields.First(f => f.Name == "<CopyMagnetCommand>k__BackingField").SetValue(vm, new AsyncRelayCommand(() => Task.CompletedTask));
        fields.First(f => f.Name == "<ForceRecheckCommand>k__BackingField").SetValue(vm, new AsyncRelayCommand(() => Task.CompletedTask));
        fields.First(f => f.Name == "<ToggleTorrentCommand>k__BackingField").SetValue(vm, new AsyncRelayCommand<TorrentListItemViewModel?>(_ => Task.CompletedTask));
        fields.First(f => f.Name == "<OpenTorrentFolderCommand>k__BackingField").SetValue(vm, new RelayCommand<TorrentListItemViewModel?>(_ => { }));
        fields.First(f => f.Name == "<RemoveTorrentCommand>k__BackingField").SetValue(vm, new AsyncRelayCommand<TorrentListItemViewModel?>(_ => Task.CompletedTask));

        // Wired to the real method rather than stubbed: what the details toggle does to the settings
        // and to the pane is the point of the tests that use it.
        var toggleDetailsPane = typeof(DownloadsViewModel).GetMethod("ToggleDetailsPane", flags)!;
        fields.First(f => f.Name == "<ToggleDetailsPaneCommand>k__BackingField")
            .SetValue(vm, new RelayCommand(() => toggleDetailsPane.Invoke(vm, null)));
        fields.First(f => f.Name == "<IsDetailsPaneVisible>k__BackingField")
            .SetValue(vm, settingsService.Current.ShowDetailsPane);

        return vm;
    }

    public static DetailsViewModel CreateDetailsViewModel()
    {
        var selectionService = new TorrentSelectionService(Substitute.For<IAppMessenger>());
        var torrentService = Substitute.For<ITorrentService>();
        var localizationService = new LocalizationService();
        var notificationService = Substitute.For<INotificationService>();
        var topLevelService = Substitute.For<ITopLevelService>();
        var store = Substitute.For<IAppSettingsStore>();
        var settingsService = new AppSettingsService(new AppPaths(), store, new FileSystem());

        var vm = new DetailsViewModel(
            selectionService,
            torrentService,
            localizationService,
            notificationService,
            topLevelService,
            settingsService, Substitute.For<IDialogService>(), Substitute.For<IMediaStreamingService>());

        // Replace Dispatcher call with synchronous execution for tests
        vm.UIDispatcher = action => action();

        return vm;
    }

    public static SettingsViewModel CreateSettingsViewModel(
        IInterfaceModeService? interfaceModeService = null,
        IAppSettingsService? settingsService = null)
    {
        var store = Substitute.For<IAppSettingsStore>();
        settingsService ??= new AppSettingsService(new AppPaths(), store, new FileSystem());
        var themeService = Substitute.For<IThemeService>();
        var localizationService = new LocalizationService();
        var topLevelService = Substitute.For<ITopLevelService>();
        var engineService = Substitute.For<ITorrentEngineService>();
        var updateService = Substitute.For<IUpdateService>();
        var windowsAssociationService = Substitute.For<IWindowsAssociationService>();

        // Answers as the real service does. Pressing a preset now checks the endpoint, and a bare
        // substitute would hand that check a completed task with a null result.
        var searchService = Substitute.For<ITorrentSearchService>();
        searchService.TestAsync(Arg.Any<CancellationToken>()).Returns(TorrentSearchResponse.Succeeded([]));

        return new SettingsViewModel(
            settingsService,
            themeService,
            localizationService,
            topLevelService,
            engineService,
            updateService,
            windowsAssociationService,
            interfaceModeService ?? Substitute.For<IInterfaceModeService>(),
            searchService,
            Substitute.For<ITorrentCategoryService>(),
            new RemoteControlStatus());
    }

    public static CreateTorrentViewModel CreateCreateTorrentViewModel()
    {
        var topLevelService = Substitute.For<ITopLevelService>();
        var logger = Substitute.For<ILogger<CreateTorrentViewModel>>();
        return new CreateTorrentViewModel(topLevelService, logger);
    }

    public static MainWindowViewModel CreateMainWindowViewModel(
        DownloadsViewModel? downloadsVm = null,
        SettingsViewModel? settingsVm = null,
        AboutViewModel? aboutVm = null)
    {
        downloadsVm ??= CreateDownloadsViewModel();
        settingsVm ??= CreateSettingsViewModel();
        aboutVm ??= new AboutViewModel(Substitute.For<ILogger<AboutViewModel>>());
        var notificationService = Substitute.For<INotificationService>();
        var settingsService = new AppSettingsService(new AppPaths(), Substitute.For<IAppSettingsStore>(), new FileSystem());
        var updateService = Substitute.For<IUpdateService>();

        var features = new List<IFeatureViewModel>();
        if (downloadsVm is IFeatureViewModel df) features.Add(df);
        if (settingsVm is IFeatureViewModel sf) features.Add(sf);

        return new MainWindowViewModel(
            features,
            aboutVm,
            notificationService,
            settingsService,
            updateService,
            Substitute.For<IInterfaceModeService>(),
            Substitute.For<IDialogService>(),
            downloadsVm,
            settingsVm,
            new ToastManager(),
            new DialogManager());
    }
}
