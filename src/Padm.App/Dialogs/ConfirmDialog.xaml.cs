using System.Windows;
using System.Windows.Input;
using Padm.App.Services;

namespace Padm.App.Dialogs;

public partial class ConfirmDialog : Window
{
    public ConfirmDialog()
    {
        InitializeComponent();
    }

    public static bool Show(
        Window? owner,
        string title,
        string message,
        string primaryText,
        string? cancelText,
        bool destructive)
    {
        var dialog = new ConfirmDialog
        {
            Owner = owner,
            WindowStartupLocation = owner is null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner
        };

        if (Application.Current is App app)
        {
            app.Localization.ApplyFlow(dialog);
            dialog.ThemeMode = app.Theme.IsDark ? ThemeMode.Dark : ThemeMode.Light;
            app.Theme.AttachWindow(dialog);
        }

        dialog.Title = title;
        dialog.TitleText.Text = title;
        dialog.MessageText.Text = message;
        dialog.PrimaryButton.Content = primaryText;
        dialog.PrimaryButton.Style = (Style)dialog.FindResource(
            destructive ? "DangerButtonStyle" : "PrimaryButtonStyle");

        if (string.IsNullOrWhiteSpace(cancelText))
        {
            dialog.CancelButton.Visibility = Visibility.Collapsed;
        }
        else
        {
            dialog.CancelButton.Content = cancelText;
        }

        dialog.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && dialog.CancelButton.Visibility == Visibility.Visible)
            {
                dialog.DialogResult = false;
            }
        };

        return dialog.ShowDialog() == true;
    }

    private void Primary_Click(object sender, RoutedEventArgs e) => DialogResult = true;

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}
