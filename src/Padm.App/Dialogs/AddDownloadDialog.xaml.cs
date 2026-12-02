using System.Windows;
using System.Windows.Input;
using Microsoft.Win32;
using Padm.App.Services;
using Padm.App.ViewModels;

namespace Padm.App.Dialogs;

public partial class AddDownloadDialog : Window
{
    private readonly AddDownloadViewModel _viewModel;

    public AddDownloadDialog(AddDownloadViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;

        if (Application.Current is App app)
        {
            app.Localization.ApplyFlow(this);
            ThemeMode = app.Theme.IsDark ? ThemeMode.Dark : ThemeMode.Light;
            app.Theme.AttachWindow(this);
        }

        Loaded += (_, _) =>
        {
            UrlBox.Focus();
            if (!string.IsNullOrWhiteSpace(UrlBox.Text))
            {
                UrlBox.SelectAll();
            }
        };

        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                DialogResult = false;
            }
        };
    }

    private void Paste_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (Clipboard.ContainsText())
            {
                _viewModel.Url = Clipboard.GetText().Trim();
            }
        }
        catch
        {
            // The clipboard may be locked by another process.
        }
    }

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog
        {
            Title = LocalizationService.Get("FolderDialogTitle", "Choose download folder"),
            InitialDirectory = _viewModel.Folder,
            Multiselect = false
        };

        if (dialog.ShowDialog(this) == true && !string.IsNullOrWhiteSpace(dialog.FolderName))
        {
            _viewModel.Folder = dialog.FolderName;
        }
    }

    private void Add_Click(object sender, RoutedEventArgs e)
    {
        if (!_viewModel.TryBuild(out _))
        {
            UrlBox.Focus();
            UrlBox.SelectAll();
            return;
        }

        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}
