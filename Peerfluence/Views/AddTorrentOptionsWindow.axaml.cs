using Avalonia.Controls;
using System;
using Avalonia.Markup.Xaml;
using Peerfluence.ViewModels;

namespace Peerfluence.Views;

public partial class AddTorrentOptionsWindow : Window
{
    private AddTorrentOptionsViewModel? _currentViewModel;

    public AddTorrentOptionsWindow()
    {
        InitializeComponent();

        // The view model holds back naming the folder while someone is typing in it, and only the
        // view knows when that is.
        if (this.FindControl<TextBox>("DownloadPathTextBox") is { } path)
        {
            path.GotFocus += (_, _) => SetEditingDownloadPath(true);
            path.LostFocus += (_, _) => SetEditingDownloadPath(false);
        }
    }

    private void SetEditingDownloadPath(bool editing)
    {
        if (_currentViewModel is { } model)
        {
            model.IsEditingDownloadPath = editing;
        }
    }

    private void InitializeComponent()
    {
        AvaloniaXamlLoader.Load(this);
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        _currentViewModel?.OnRequestClose -= Close;

        _currentViewModel = DataContext as AddTorrentOptionsViewModel;
        _currentViewModel?.OnRequestClose += Close;
    }

    protected override void OnClosed(EventArgs e)
    {
        _currentViewModel?.OnRequestClose -= Close;
        _currentViewModel?.CancelCommand.Execute(null);
        base.OnClosed(e);
    }
}
