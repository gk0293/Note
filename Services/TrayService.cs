using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace ShiGuangNotes.Services;

public sealed class TrayService : IDisposable
{
    private readonly NotifyIcon _notifyIcon;
    private readonly ToolStripMenuItem _autoStartItem;
    private readonly Icon _icon;

    public TrayService()
    {
        _icon = LoadAppIcon();
        _notifyIcon = new NotifyIcon
        {
            Icon = _icon,
            Text = "拾光便签 — 把重要的事留在眼前",
            Visible = false,
        };

        var menu = new ContextMenuStrip
        {
            Font = new Font("Microsoft YaHei UI", 9F),
            ShowImageMargin = false,
            Padding = new Padding(4),
        };

        var newItem = new ToolStripMenuItem("新建便签\tCtrl+Alt+N");
        newItem.Click += (_, _) => App.Instance.CreateNewNote();

        var managerItem = new ToolStripMenuItem("便签中心\tCtrl+Alt+M");
        managerItem.Click += (_, _) => App.Instance.ShowManager();

        var showAllItem = new ToolStripMenuItem("显示全部便签");
        showAllItem.Click += (_, _) => App.Instance.ShowAllNotes();

        _autoStartItem = new ToolStripMenuItem("开机自启")
        {
            CheckOnClick = false,
        };
        _autoStartItem.Click += (_, _) => App.Instance.ToggleAutoStartFromTray();

        var exitItem = new ToolStripMenuItem("退出拾光便签");
        exitItem.Click += (_, _) => App.Instance.ExitApp();

        menu.Items.Add(newItem);
        menu.Items.Add(managerItem);
        menu.Items.Add(showAllItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(_autoStartItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(exitItem);
        _notifyIcon.ContextMenuStrip = menu;

        _notifyIcon.DoubleClick += (_, _) => App.Instance.ShowManager();
        _notifyIcon.BalloonTipClicked += (_, _) => App.Instance.OpenLastNotifiedNote();
    }

    public void Show(bool autoStartChecked)
    {
        UpdateAutoStartChecked(autoStartChecked);
        _notifyIcon.Visible = true;
    }

    public void UpdateAutoStartChecked(bool value)
    {
        _autoStartItem.Checked = value;
    }

    public void ShowBalloon(string title, string text, ToolTipIcon icon = ToolTipIcon.Info)
    {
        try
        {
            _notifyIcon.ShowBalloonTip(5000, title, text, icon);
        }
        catch
        {
            // 系统可能禁用气泡提示，不能因此影响主流程。
        }
    }

    public void Dispose()
    {
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _icon.Dispose();
    }

    private static Icon LoadAppIcon()
    {
        try
        {
            var path = Environment.ProcessPath;
            if (!string.IsNullOrWhiteSpace(path))
            {
                var extracted = Icon.ExtractAssociatedIcon(path);
                if (extracted != null) return extracted;
            }
        }
        catch
        {
            // 取不到时退回系统默认图标。
        }
        return (Icon)SystemIcons.Application.Clone();
    }
}