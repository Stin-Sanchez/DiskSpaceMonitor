using System.Drawing;
using System.Windows.Forms;

namespace DiskSpaceMonitor.Core;

/// <summary>
/// Administra el icono de bandeja del sistema (NotifyIcon) para mantener Disk Space Monitor
/// en segundo plano sin contaminar los proyectos WPF con usings de WinForms.
/// </summary>
public sealed class TrayIconHost : IDisposable
{
    private readonly NotifyIcon _notifyIcon;
    private readonly ToolStripMenuItem _shutdownWslItem;
    private bool _disposed;

    public TrayIconHost(Stream? iconStream = null, string initialTooltip = "Disk Space Monitor")
    {
        var menu = new ContextMenuStrip();

        var openItem = new ToolStripMenuItem("Abrir Disk Space Monitor")
        {
            Font = new Font(menu.Font, FontStyle.Bold),
        };
        openItem.Click += (_, _) => OpenRequested?.Invoke(this, EventArgs.Empty);

        var miniItem = new ToolStripMenuItem("Modo miniatura");
        miniItem.Click += (_, _) => MiniModeRequested?.Invoke(this, EventArgs.Empty);

        _shutdownWslItem = new ToolStripMenuItem("Apagar WSL (liberar RAM)");
        _shutdownWslItem.Click += (_, _) => ShutdownWslRequested?.Invoke(this, EventArgs.Empty);

        var exitItem = new ToolStripMenuItem("Salir definitivamente");
        exitItem.Click += (_, _) => ExitRequested?.Invoke(this, EventArgs.Empty);

        menu.Items.Add(openItem);
        menu.Items.Add(miniItem);
        menu.Items.Add(_shutdownWslItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(exitItem);

        _notifyIcon = new NotifyIcon
        {
            Icon = LoadIcon(iconStream),
            Text = TrimTooltip(initialTooltip),
            Visible = true,
            ContextMenuStrip = menu,
        };
        _notifyIcon.DoubleClick += (_, _) => OpenRequested?.Invoke(this, EventArgs.Empty);
    }

    public event EventHandler? OpenRequested;
    public event EventHandler? MiniModeRequested;
    public event EventHandler? ShutdownWslRequested;
    public event EventHandler? ExitRequested;

    public void UpdateTooltip(string text, bool wslActive)
    {
        if (_disposed)
            return;

        _notifyIcon.Text = TrimTooltip(text);
        _shutdownWslItem.Enabled = wslActive;
    }

    public void ShowBalloon(string title, string message, int timeoutMs = 3000)
    {
        if (_disposed)
            return;
        _notifyIcon.ShowBalloonTip(timeoutMs, title, message, ToolTipIcon.Info);
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _notifyIcon.Visible = false;
        _notifyIcon.ContextMenuStrip?.Dispose();
        _notifyIcon.Dispose();
    }

    private static Icon LoadIcon(Stream? stream)
    {
        if (stream is not null)
        {
            try { return new Icon(stream); }
            catch { }
        }

        try
        {
            var exe = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(exe) && File.Exists(exe))
            {
                var extracted = Icon.ExtractAssociatedIcon(exe);
                if (extracted is not null)
                    return extracted;
            }
        }
        catch
        {
        }

        return SystemIcons.Application;
    }

    private static string TrimTooltip(string text)
    {
        // NotifyIcon.Text admite hasta 127 caracteres en Windows modernos, 63 en versiones legacy.
        const int maxLen = 63;
        if (string.IsNullOrEmpty(text))
            return "Disk Space Monitor";
        return text.Length <= maxLen ? text : text[..(maxLen - 1)] + "…";
    }
}
