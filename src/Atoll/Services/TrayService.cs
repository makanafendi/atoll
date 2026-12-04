using System.Windows.Forms;
using Atoll.Assets;

namespace Atoll.Services;

public sealed class TrayService : IDisposable
{
    private readonly NotifyIcon _notifyIcon;
    private readonly ToolStripMenuItem _toggleHideItem;

    public event EventHandler? OpenIslandRequested;
    public event EventHandler? ToggleHideRequested;
    public event EventHandler? ToggleShapeRequested;
    public event EventHandler? OpenSettingsRequested;
    public event EventHandler? SendTestNotificationRequested;
    public event EventHandler? QuitRequested;

    public TrayService()
    {
        var menu = new ContextMenuStrip();

        var openItem = new ToolStripMenuItem("Open Atoll");
        openItem.Click += (_, _) => OpenIslandRequested?.Invoke(this, EventArgs.Empty);

        _toggleHideItem = new ToolStripMenuItem("Hide for now");
        _toggleHideItem.Click += (_, _) => ToggleHideRequested?.Invoke(this, EventArgs.Empty);

        var shapeItem = new ToolStripMenuItem("Switch Notch or Floating");
        shapeItem.Click += (_, _) => ToggleShapeRequested?.Invoke(this, EventArgs.Empty);

        var testNotifyItem = new ToolStripMenuItem("Send test notification");
        testNotifyItem.Click += (_, _) => SendTestNotificationRequested?.Invoke(this, EventArgs.Empty);

        var settingsItem = new ToolStripMenuItem("Settings…");
        settingsItem.Click += (_, _) => OpenSettingsRequested?.Invoke(this, EventArgs.Empty);

        var quitItem = new ToolStripMenuItem("Quit Atoll");
        quitItem.Click += (_, _) => QuitRequested?.Invoke(this, EventArgs.Empty);

        menu.Items.Add(openItem);
        menu.Items.Add(_toggleHideItem);
        menu.Items.Add(shapeItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(testNotifyItem);
        menu.Items.Add(settingsItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(quitItem);

        _notifyIcon = new NotifyIcon
        {
            Icon = AtollIcon.CreateTrayIcon(),
            Text = "Atoll",
            ContextMenuStrip = menu,
            Visible = true
        };

        _notifyIcon.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left)
                OpenIslandRequested?.Invoke(this, EventArgs.Empty);
        };
    }

    public void UpdateHiddenState(bool isHidden)
    {
        _toggleHideItem.Text = isHidden ? "Show island" : "Hide for now";
    }

    public void Dispose()
    {
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
    }
}
