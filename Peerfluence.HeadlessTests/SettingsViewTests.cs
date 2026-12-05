using Peerfluence.Theme.Controls;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Messaging;
using Peerfluence.Core.Config;
using Peerfluence.Core.Messaging;
using Peerfluence.HeadlessTests.XUnit;
using Peerfluence.ViewModels;
using Peerfluence.Views;

namespace Peerfluence.HeadlessTests;

public class SettingsViewTests
{
    [AvaloniaFact]
    public async Task I2pControls_WriteEndpointAndExplicitMixedNetworkOptIn()
    {
        var settings = Substitute.For<Peerfluence.Core.Services.IAppSettingsService>();
        settings.Current.Returns(new AppSettings());
        var vm = TestHelpers.CreateSettingsViewModel(settingsService: settings);
        var view = new SettingsView { DataContext = vm };
        var window = new Window { Content = view, Width = 1200, Height = 800 };
        window.Show();
        try
        {
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            var controls = view.GetLogicalDescendants().ToArray();
            var enabled = controls.OfType<ToggleSwitch>().Single(c => AutomationProperties.GetAutomationId(c) == "EnableI2pSwitch");
            var mixed = controls.OfType<ToggleSwitch>().Single(c => AutomationProperties.GetAutomationId(c) == "I2pAllowMixedNetworksSwitch");
            var host = controls.OfType<TextBox>().Single(c => AutomationProperties.GetAutomationId(c) == "I2pSamHostTextBox");
            var port = controls.OfType<NumericUpDown>().Single(c => AutomationProperties.GetAutomationId(c) == "I2pSamPortNumericUpDown");
            Assert.False(enabled.IsChecked);
            Assert.False(mixed.IsChecked);
            Assert.Equal("127.0.0.1", host.Text);
            Assert.Equal(7656, port.Value);
            enabled.IsChecked = true;
            host.Text = "sam.local";
            port.Value = 7666;
            mixed.IsChecked = true;
            await vm.SaveCommand.ExecuteAsync(null);
            Assert.True(settings.Current.Network.EnableI2p);
            Assert.Equal("sam.local", settings.Current.Network.I2pSamHost);
            Assert.Equal(7666, settings.Current.Network.I2pSamPort);
            Assert.True(settings.Current.Network.I2pAllowMixedNetworks);
        }
        finally
        {
            window.Close();
            await vm.WaitForPendingSaveAsync();
        }
    }

    [AvaloniaFact]
    public async Task EncryptionControls_RetainStoredChoicesAndWriteUserChanges()
    {
        var settings = Substitute.For<Peerfluence.Core.Services.IAppSettingsService>();
        settings.Current.Returns(new AppSettings
        {
            Network = { IncomingEncryptionMode = "Allow", OutgoingEncryptionMode = "Refuse" }
        });
        var vm = TestHelpers.CreateSettingsViewModel(settingsService: settings);
        var view = new SettingsView { DataContext = vm };
        var window = new Window { Content = view, Width = 1200, Height = 800 };
        window.Show();
        try
        {
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            var controls = view.GetLogicalDescendants().ToArray();
            var incoming = controls.OfType<ComboBox>().Single(control => AutomationProperties.GetAutomationId(control) == "IncomingEncryptionComboBox");
            var outgoing = controls.OfType<ComboBox>().Single(control => AutomationProperties.GetAutomationId(control) == "OutgoingEncryptionComboBox");
            var rc4 = controls.OfType<ToggleSwitch>().Single(control => AutomationProperties.GetAutomationId(control) == "PreferRc4Switch");
            Assert.Equal("Allow", incoming.SelectedValue);
            Assert.Equal("Refuse", outgoing.SelectedValue);
            Assert.True(rc4.IsChecked);
            incoming.SelectedValue = "Require";
            outgoing.SelectedValue = "Inherit";
            rc4.IsChecked = false;
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            Assert.Equal("Require", settings.Current.Network.IncomingEncryptionMode);
            Assert.Equal("Inherit", settings.Current.Network.OutgoingEncryptionMode);
            Assert.False(settings.Current.Network.PreferRc4);
        }
        finally
        {
            window.Close();
            await vm.WaitForPendingSaveAsync();
        }
    }

    private static (SettingsView View, SettingsViewModel Vm) CreateView()
    {
        var vm = TestHelpers.CreateSettingsViewModel();
        var view = new SettingsView { DataContext = vm };

        var window = new Window { Content = view, Width = 1200, Height = 800 };
        window.ApplyTemplate();
        window.Presenter!.ApplyTemplate();

        return (view, vm);
    }

    /// <summary>
    /// Automatic search runs on the indexer, so the indexer comes first: following "Open search
    /// settings" used to land on the automation, with the connection it needs further down.
    /// </summary>
    [AvaloniaFact]
    public void TheSearchTab_PutsTheIndexerConnectionBeforeAutomaticSearch()
    {
        var (view, _) = CreateView();

        var ids = view.GetLogicalDescendants()
            .OfType<Control>()
            .Select(Avalonia.Automation.AutomationProperties.GetAutomationId)
            .ToList();

        Assert.True(ids.IndexOf("TorznabUrlTextBox") >= 0);
        Assert.True(ids.IndexOf("TestIndexerButton") < ids.IndexOf("EnableAutoSearchSwitch"));
        Assert.True(ids.IndexOf("TorznabUrlTextBox") < ids.IndexOf("EnableAutoSearchSwitch"));
    }

    [AvaloniaFact]
    public void View_CanBeCreated()
    {
        var (view, _) = CreateView();
        Assert.NotNull(view);
    }

    [AvaloniaFact]
    public void ToggleSwitches_ExistForFeatureFlags()
    {
        var (view, _) = CreateView();

        var toggles = view.GetLogicalDescendants().OfType<ToggleSwitch>().ToList();
        // EnableDht, EnableNatPmp, EnableUpnp, EnableSessionPersistence, EnableQueueManagement,
        // EnableBlocklist, EnableGeoIp, CheckForUpdatesOnStartup, ProxyPeers, ProxyTrackers
        Assert.True(toggles.Count >= 8, $"Expected at least 8 toggles, found {toggles.Count}");
    }

    [AvaloniaFact]
    public void ComboBoxes_ExistForSelections()
    {
        var (view, _) = CreateView();

        var combos = view.GetLogicalDescendants().OfType<ComboBox>().ToList();
        // ThemeVariant, ColorTheme, Language, EncryptionMode, ProxyType
        Assert.True(combos.Count >= 5, $"Expected at least 5 ComboBoxes, found {combos.Count}");
    }

    [AvaloniaTheory]
    [InlineData("Light", "MidnightLight")]
    [InlineData("Dark", "Midnight")]
    public void StoredThemePreferences_AreSelectedInTheAppearanceControls(string stored, string expected)
    {
        var settings = Substitute.For<Peerfluence.Core.Services.IAppSettingsService>();
        settings.Current.Returns(new AppSettings
        {
            Theme = new ThemeSettings { ThemeVariant = stored, ColorTheme = "Sky" }
        });
        var model = TestHelpers.CreateSettingsViewModel(settingsService: settings);
        var view = new SettingsView { DataContext = model };
        var window = new Window { Content = view, Width = 1200, Height = 800 };
        window.Show();
        try
        {
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            var combos = view.GetLogicalDescendants().OfType<ComboBox>().Distinct().ToArray();
            var variant = combos.Single(combo => AutomationProperties.GetAutomationId(combo) == "ThemeVariantComboBox");
            var accent = combos.Single(combo => AutomationProperties.GetAutomationId(combo) == "ColorThemeComboBox");
            Assert.Equal(expected, Assert.IsType<SettingsOption>(variant.SelectedItem).Value);
            Assert.Equal("Sky", Assert.IsType<SettingsOption>(accent.SelectedItem).Value);
        }
        finally
        {
            window.Close();
        }
    }

    /// <summary>
    /// The download folder is put into force the moment it changes: new torrents go there, and
    /// Transmission clients are told it. Committed on every keystroke, a pause while typing
    /// "D:\Media" sent whatever arrived then to "D:\Me".
    /// </summary>
    [AvaloniaFact]
    public async Task TheDownloadFolder_IsCommittedWhenTheFieldIsLeft_NotAsItIsTyped()
    {
        var settings = Substitute.For<Peerfluence.Core.Services.IAppSettingsService>();
        settings.Current.Returns(new AppSettings { Storage = { DownloadPath = @"D:\Downloads" } });
        var vm = TestHelpers.CreateSettingsViewModel(settingsService: settings);
        var view = new SettingsView { DataContext = vm };
        var window = new Window { Content = view, Width = 1200, Height = 800 };
        window.Show();
        try
        {
            vm.SelectedTabIndex = 1; // Storage and session
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            var controls = view.GetLogicalDescendants().Distinct().ToArray();
            var path = controls.OfType<TextBox>().Single(c => AutomationProperties.GetAutomationId(c) == "SettingsDownloadPathTextBox");
            var browse = controls.OfType<Button>().Single(c => AutomationProperties.GetAutomationId(c) == "SettingsBrowseDownloadPathButton");

            Assert.True(path.Focus());
            path.Text = @"D:\Me";
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            Assert.Equal(@"D:\Downloads", vm.DownloadPath);
            Assert.Equal(@"D:\Downloads", settings.Current.Storage.DownloadPath);

            path.Text = @"D:\Media";
            Assert.True(browse.Focus());
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            Assert.Equal(@"D:\Media", vm.DownloadPath);
            Assert.Equal(@"D:\Media", settings.Current.Storage.DownloadPath);
        }
        finally
        {
            window.Close();
            await vm.WaitForPendingSaveAsync();
        }
    }

    /// <summary>
    /// Closing straight after typing, with the field still focused, must not lose the edit.
    /// </summary>
    [AvaloniaFact]
    public async Task TheDownloadFolder_IsCommittedWhenTheWindowClosesWithTheFieldFocused()
    {
        var settings = Substitute.For<Peerfluence.Core.Services.IAppSettingsService>();
        settings.Current.Returns(new AppSettings { Storage = { DownloadPath = @"D:\Downloads" } });
        var vm = TestHelpers.CreateSettingsViewModel(settingsService: settings);
        var view = new SettingsView { DataContext = vm };
        var window = new Window { Content = view, Width = 1200, Height = 800 };
        window.Show();
        vm.SelectedTabIndex = 1; // Storage and session
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        var path = view.GetLogicalDescendants().Distinct().OfType<TextBox>()
            .Single(c => AutomationProperties.GetAutomationId(c) == "SettingsDownloadPathTextBox");

        Assert.True(path.Focus());
        path.Text = @"D:\Media";
        window.Close();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        await vm.WaitForPendingSaveAsync();

        Assert.Equal(@"D:\Media", settings.Current.Storage.DownloadPath);
    }

    /// <summary>
    /// Enter is how a path is usually finished, and it does not leave the field. Without this, a
    /// folder typed and entered stayed unsaved under a header saying changes are saved as you make
    /// them.
    /// </summary>
    [AvaloniaFact]
    public async Task TheDownloadFolder_IsCommittedByEnter()
    {
        var (window, view, vm, settings) = ShowStorageTab();
        try
        {
            var path = DownloadPathBox(view);
            Assert.True(path.Focus());
            path.Text = @"D:\Media";

            window.KeyPressQwerty(Avalonia.Input.PhysicalKey.Enter, Avalonia.Input.RawInputModifiers.None);
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();

            Assert.True(path.IsFocused);
            Assert.Equal(@"D:\Media", settings.Current.Storage.DownloadPath);
        }
        finally
        {
            window.Close();
            await vm.WaitForPendingSaveAsync();
        }
    }

    /// <summary>
    /// Switching to the browser leaves the field focused, but the edit is plainly done, and the
    /// next magnet from that browser should go to the folder just typed.
    /// </summary>
    /// <remarks>
    /// The operating system's deactivation is raised directly. Activating a second window of this
    /// application would move focus out of the field, which saves it anyway and proves nothing about
    /// switching to another program, where the field keeps its focus.
    /// </remarks>
    [AvaloniaFact]
    public async Task TheDownloadFolder_IsCommittedWhenTheWindowIsLeft()
    {
        var (window, view, vm, settings) = ShowStorageTab();
        try
        {
            var path = DownloadPathBox(view);
            window.Activate();
            Assert.True(path.Focus());
            path.Text = @"D:\Media";

            // What the platform calls when another program takes over. Private, so reached by name;
            // renamed in a later Avalonia, this fails here rather than passing without testing anything.
            var deactivate = typeof(WindowBase).GetMethod("HandleDeactivated", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                ?? throw new InvalidOperationException("WindowBase.HandleDeactivated is gone; find what the platform now calls on deactivation.");
            deactivate.Invoke(window, null);
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();

            Assert.True(path.IsFocused);
            Assert.Equal(@"D:\Media", settings.Current.Storage.DownloadPath);
        }
        finally
        {
            window.Close();
            await vm.WaitForPendingSaveAsync();
        }
    }

    private static (Window Window, SettingsView View, SettingsViewModel Vm, Peerfluence.Core.Services.IAppSettingsService Settings) ShowStorageTab()
    {
        var settings = Substitute.For<Peerfluence.Core.Services.IAppSettingsService>();
        settings.Current.Returns(new AppSettings { Storage = { DownloadPath = @"D:\Downloads" } });
        var vm = TestHelpers.CreateSettingsViewModel(settingsService: settings);
        var view = new SettingsView { DataContext = vm };
        var window = new Window { Content = view, Width = 1200, Height = 800 };
        window.Show();
        vm.SelectedTabIndex = 1; // Storage and session
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        return (window, view, vm, settings);
    }

    private static TextBox DownloadPathBox(SettingsView view) =>
        view.GetLogicalDescendants().Distinct().OfType<TextBox>()
            .Single(c => AutomationProperties.GetAutomationId(c) == "SettingsDownloadPathTextBox");

    /// <summary>
    /// The listener rebinds on every save, and the port used to be saved as it was typed: entering
    /// 9092 moved the listener to port 9, then 90, then 909. It is handed over when finished.
    /// </summary>
    [AvaloniaFact]
    public async Task ThePort_IsHandedOverWhenFinished_NotDigitByDigit()
    {
        var (window, view, vm, settings) = ShowRemoteTab();
        try
        {
            var port = view.GetLogicalDescendants().Distinct().OfType<NumericUpDown>()
                .Single(c => AutomationProperties.GetAutomationId(c) == "RemotePortInput");
            var text = port.GetVisualDescendants().OfType<TextBox>().First();
            Assert.True(text.Focus());

            foreach (var typed in new[] { "9", "90", "909", "9092" })
            {
                text.Text = typed;
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                Assert.Equal(9091, settings.Current.Remote.Port);
            }

            window.KeyPressQwerty(Avalonia.Input.PhysicalKey.Enter, Avalonia.Input.RawInputModifiers.None);
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();

            Assert.Equal(9092, settings.Current.Remote.Port);
        }
        finally
        {
            window.Close();
            await vm.WaitForPendingSaveAsync();
        }
    }

    /// <summary>
    /// The credentials are checked on every request, so a password saved as it was typed refused
    /// clients still using the old one mid-edit, and let in whoever sent the half-typed one.
    /// </summary>
    [AvaloniaFact]
    public async Task ThePassword_IsHandedOverWhenTheFieldIsLeft()
    {
        var (window, view, vm, settings) = ShowRemoteTab();
        try
        {
            var password = view.GetLogicalDescendants().Distinct().OfType<TextBox>()
                .Single(c => AutomationProperties.GetAutomationId(c) == "RemotePasswordTextBox");
            var username = view.GetLogicalDescendants().Distinct().OfType<TextBox>()
                .Single(c => AutomationProperties.GetAutomationId(c) == "RemoteUsernameTextBox");
            Assert.True(password.Focus());

            password.Text = "n";
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            Assert.Equal("old", settings.Current.Remote.Password);

            password.Text = "new-secret";
            Assert.True(username.Focus());
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();

            Assert.Equal("new-secret", settings.Current.Remote.Password);
        }
        finally
        {
            window.Close();
            await vm.WaitForPendingSaveAsync();
        }
    }

    private static (Window Window, SettingsView View, SettingsViewModel Vm, Peerfluence.Core.Services.IAppSettingsService Settings) ShowRemoteTab()
    {
        var settings = Substitute.For<Peerfluence.Core.Services.IAppSettingsService>();
        settings.Current.Returns(new AppSettings { Remote = { Enabled = true, Port = 9091, Username = "admin", Password = "old" } });
        var vm = TestHelpers.CreateSettingsViewModel(settingsService: settings);
        vm.SetInterfaceModeCommand.Execute(InterfaceMode.Advanced);
        var view = new SettingsView { DataContext = vm };
        var window = new Window { Content = view, Width = 1200, Height = 800 };
        window.Show();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        var tabs = view.FindControl<TabControl>("SettingsTabs")!;
        tabs.SelectedItem = tabs.Items.OfType<TabItem>().First(t => AutomationProperties.GetAutomationId(t) == "RemoteTab");
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        return (window, view, vm, settings);
    }

    [AvaloniaFact]
    public void TextBoxes_ExistForPaths()
    {
        var (view, _) = CreateView();

        var textBoxes = view.GetLogicalDescendants().OfType<TextBox>().ToList();
        // DownloadPath, SessionPath, BlocklistPath, GeoIpPath, MediaPlayerPath,
        // UpdateUrl, ProxyHost, ProxyPort, ProxyUsername, ProxyPassword
        Assert.True(textBoxes.Count >= 8, $"Expected at least 8 TextBoxes, found {textBoxes.Count}");
    }

    [AvaloniaFact]
    public void UpdateButton_NotVisibleByDefault()
    {
        var (_, vm) = CreateView();
        Assert.False(vm.IsUpdateAvailable);
    }

    [AvaloniaFact]
    public void SettingsTabs_AreUsedToGroupSections()
    {
        var (view, _) = CreateView();

        var tabs = view.FindControl<TabControl>("SettingsTabs");
        Assert.NotNull(tabs);
        Assert.True(tabs.Items.Cast<object>().Count() >= 5);
    }

    [AvaloniaFact]
    public void UpdateButton_VisibleWhenUpdateAvailable()
    {
        var (view, vm) = CreateView();
        vm.IsUpdateAvailable = true;
        var applyButton = view.GetLogicalDescendants()
            .OfType<Button>()
            .First(button => ReferenceEquals(button.Command, vm.ApplyUpdateAndRestartCommand));

        Assert.True(vm.IsUpdateAvailable);
        Assert.True(applyButton.IsVisible);
    }

    [AvaloniaFact]
    public void QueueManagement_CanBeToggled()
    {
        var (_, vm) = CreateView();

        vm.EnableQueueManagement = false;
        Assert.False(vm.EnableQueueManagement);

        vm.EnableQueueManagement = true;
        Assert.True(vm.EnableQueueManagement);
    }

    [AvaloniaFact]
    public void DownloadPath_CanBeSet()
    {
        var (_, vm) = CreateView();

        vm.DownloadPath = @"C:\test\downloads";
        Assert.Equal(@"C:\test\downloads", vm.DownloadPath);
    }

    [AvaloniaFact]
    public void ResetButton_CommandRestoresDefaultUpdateUrl()
    {
        var (view, vm) = CreateView();
        vm.UpdateUrl = "https://changed.example/feed";

        var resetButton = view.GetLogicalDescendants()
            .OfType<Button>()
            .First(button => ReferenceEquals(button.Command, vm.ResetDefaultsCommand));

        resetButton.Command!.Execute(null);

        Assert.Equal(UpdateSettings.DefaultUpdateUrl, vm.UpdateUrl);
    }

    [AvaloniaFact]
    public void ApplyUpdateButton_HiddenUntilUpdateAvailable()
    {
        var (view, vm) = CreateView();
        var applyButton = view.GetLogicalDescendants()
            .OfType<Button>()
            .First(button => ReferenceEquals(button.Command, vm.ApplyUpdateAndRestartCommand));

        Assert.False(vm.IsUpdateAvailable);
        Assert.False(applyButton.IsVisible);

        vm.IsUpdateAvailable = true;

        Assert.True(applyButton.IsVisible);
    }

    [AvaloniaFact]
    public void ThereIsNoSaveButton_BecauseChangesApplyThemselves()
    {
        var (view, vm) = CreateView();

        var buttons = view.GetLogicalDescendants().OfType<Button>().ToList();
        Assert.DoesNotContain(buttons, button => ReferenceEquals(button.Command, vm.SaveCommand));
        // Reset stays: undoing everything is still worth an explicit action.
        Assert.Contains(buttons, button => ReferenceEquals(button.Command, vm.ResetDefaultsCommand));
    }

    [AvaloniaFact]
    public void TheInterfaceModeIsOfferedHere_SoAdvancedModeHasAWayBack()
    {
        var (view, vm) = CreateView();

        var modeChoices = view.GetLogicalDescendants()
            .OfType<RadioButton>()
            .Where(radio => AutomationProperties.GetAutomationId(radio)?.StartsWith("InterfaceMode", StringComparison.Ordinal) == true)
            .ToList();

        Assert.Equal(2, modeChoices.Count);

        // Checked rather than clicked. The chips carry no command any more: they bind IsChecked both
        // ways, so that choosing one through the accessibility API - which fills the dot without
        // raising a click - switches the mode as surely as the mouse does.
        var simple = modeChoices.Single(radio =>
            AutomationProperties.GetAutomationId(radio) == "InterfaceModeSimpleRadioButton");
        simple.IsChecked = true;

        Assert.True(vm.IsSimpleMode);
    }

    [AvaloniaFact]
    public void SimpleMode_ShowsOnlyTheTabsItNeeds()
    {
        var interfaceModeService = Substitute.For<Peerfluence.Core.Services.IInterfaceModeService>();
        interfaceModeService.IsSimple.Returns(true);
        var vm = TestHelpers.CreateSettingsViewModel(interfaceModeService);
        var view = new SettingsView { DataContext = vm };
        var window = new Window { Content = view, Width = 1200, Height = 800 };
        window.ApplyTemplate();
        window.Presenter!.ApplyTemplate();

        var tabs = view.FindControl<TabControl>("SettingsTabs")!;
        var visible = tabs.Items.Cast<TabItem>().Where(tab => tab.IsVisible).ToList();

        // Appearance and Storage: where downloads go, and how the app looks.
        Assert.Equal(2, visible.Count);
    }

    /// <summary>
    /// The preset buttons carry the endpoint templates as literal parameters, so this is the only
    /// place that proves they are wired to something real rather than to an empty string.
    /// </summary>
    [AvaloniaFact]
    public void TheIndexerPresetButtons_FillInTheEndpointTheyName()
    {
        var (view, vm) = CreateView();

        var buttons = view.GetLogicalDescendants().OfType<Button>()
            .Where(button => button.Command == vm.UseIndexerPresetCommand)
            .ToList();

        Assert.Equal(2, buttons.Count);
        Assert.Contains(buttons, button => Equals(button.CommandParameter, SearchSettings.ProwlarrTemplate));
        Assert.Contains(buttons, button => Equals(button.CommandParameter, SearchSettings.JackettTemplate));

        var prowlarr = buttons.Single(button => Equals(button.CommandParameter, SearchSettings.ProwlarrTemplate));
        prowlarr.Command!.Execute(prowlarr.CommandParameter);

        Assert.Equal(SearchSettings.ProwlarrTemplate, vm.TorznabUrl);
    }

    /// <summary>
    /// Arriving from the Find torrents screen has to land on Search, not on whichever tab happened
    /// to be open. Bound to the tab rather than to an index, so this survives tabs being reordered
    /// or hidden by the current mode - which is exactly what an index would not.
    /// </summary>
    [AvaloniaFact]
    public void ArrivingFromTheSearchScreen_SelectsTheSearchTab()
    {
        var (view, _) = CreateView();
        var tabs = view.FindControl<TabControl>("SettingsTabs")!;
        Assert.NotEqual(Peerfluence.Properties.Resources.Settings_Search, (tabs.SelectedItem as TabItem)?.Header);

        WeakReferenceMessenger.Default.Send(new ShowSearchSettingsMessage());

        Assert.Equal(Peerfluence.Properties.Resources.Settings_Search, (tabs.SelectedItem as TabItem)?.Header);
    }

    [AvaloniaFact]
    public void TheSearchTab_IsThere_InAdvancedMode()
    {
        var (view, _) = CreateView();

        var tabs = view.FindControl<TabControl>("SettingsTabs")!;
        var headers = tabs.Items.Cast<TabItem>().Where(tab => tab.IsVisible).Select(tab => tab.Header).ToList();

        Assert.Contains(Peerfluence.Properties.Resources.Settings_Search, headers);
    }

    [AvaloniaFact]
    public void StatusInfoBar_ReflectsStatusMessage()
    {
        var (view, vm) = CreateView();
        var infoBar = view.FindControl<InfoBar>("SettingsStatusInfoBar");

        Assert.NotNull(infoBar);
        Assert.False(infoBar.IsVisible);

        vm.StatusMessage = "Saved";

        Assert.True(infoBar.IsVisible);
        Assert.Equal("Saved", infoBar.Message);
    }
}
