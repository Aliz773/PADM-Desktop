using System.Drawing;
using System.Windows;
using System.Windows.Forms;
using Padm.App.Services;
using Application = System.Windows.Application;

namespace Padm.App.Services;

public sealed class TrayService : IDisposable
{
    private readonly NotifyIcon _icon;
    private readonly ContextMenuStrip _menu;
    private readonly ToolStripMenuItem _openItem;
    private readonly ToolStripMenuItem _pauseItem;
    private readonly ToolStripMenuItem _resumeItem;
    private readonly ToolStripMenuItem _exitItem;
    private bool _disposed;

    public TrayService()
    {
        _menu = new ContextMenuStrip
        {
            ShowImageMargin = false,
            Font = new Font("Segoe UI", 9f),
            Padding = new Padding(4)
        };

        _openItem = new ToolStripMenuItem
        {
            Font = new Font(new FontFamily("Segoe UI"), 9f, System.Drawing.FontStyle.Bold)
        };
        _openItem.Click += (_, _) => OpenRequested?.Invoke(this, EventArgs.Empty);

        _pauseItem = new ToolStripMenuItem();
        _pauseItem.Click += (_, _) => PauseAllRequested?.Invoke(this, EventArgs.Empty);

        _resumeItem = new ToolStripMenuItem();
        _resumeItem.Click += (_, _) => ResumeAllRequested?.Invoke(this, EventArgs.Empty);

        _exitItem = new ToolStripMenuItem();
        _exitItem.Click += (_, _) => ExitRequested?.Invoke(this, EventArgs.Empty);

        _menu.Items.Add(_openItem);
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add(_pauseItem);
        _menu.Items.Add(_resumeItem);
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add(_exitItem);

        _icon = new NotifyIcon
        {
            Text = "PADM",
            Visible = true,
            ContextMenuStrip = _menu,
            Icon = LoadIcon()
        };
        _icon.DoubleClick += (_, _) => OpenRequested?.Invoke(this, EventArgs.Empty);

        RefreshTexts();
    }

    public event EventHandler? OpenRequested;
    public event EventHandler? PauseAllRequested;
    public event EventHandler? ResumeAllRequested;
    public event EventHandler? ExitRequested;

    public void RefreshTexts()
    {
        _openItem.Text = LocalizationService.Get("TrayOpen", "Open PADM");
        _pauseItem.Text = LocalizationService.Get("TrayPauseAll", "Pause all");
        _resumeItem.Text = LocalizationService.Get("TrayResumeAll", "Resume all");
        _exitItem.Text = LocalizationService.Get("TrayExit", "Exit");
    }

    public void SetTooltip(string text)
    {
        if (_disposed)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(text))
        {
            text = "PADM";
        }

        _icon.Text = text.Length > 63 ? text[..60] + "…" : text;
    }

    public void ShowNotification(string title, string body, bool isError = false)
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            _icon.ShowBalloonTip(
                4500,
                title,
                body,
                isError ? ToolTipIcon.Error : ToolTipIcon.Info);
        }
        catch
        {
            // Notifications can fail when the shell is busy.
        }
    }

    private static Icon LoadIcon()
    {
        try
        {
            var resource = Application.GetResourceStream(new Uri("pack://application:,,,/Assets/padm.ico"));
            if (resource?.Stream is not null)
            {
                using var stream = resource.Stream;
                return new Icon(stream);
            }
        }
        catch
        {
            // Fall through to the system icon.
        }

        return (Icon)SystemIcons.Application.Clone();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _icon.Visible = false;
        _icon.Dispose();
        _menu.Dispose();
    }
}
