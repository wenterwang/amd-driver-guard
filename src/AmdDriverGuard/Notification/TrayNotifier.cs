using System.Windows.Forms;

namespace AmdDriverGuard.Notification;

/// <summary>
/// 系统托盘气泡通知（任务 4.3）。通过 NotifyIcon 显示，无需额外依赖。
/// </summary>
public sealed class TrayNotifier : INotifier, IDisposable
{
    private readonly NotifyIcon _icon;
    private readonly bool _enabled;

    public TrayNotifier(bool enabled)
    {
        _enabled = enabled;
        _icon = new NotifyIcon
        {
            Icon = SystemIcons.Information,
            Visible = false,
            Text = "AMD Driver Guard"
        };
    }

    public void Notify(string title, string message)
    {
        if (!_enabled) return;
        _icon.Visible = true;
        _icon.ShowBalloonTip(5000, title, message, ToolTipIcon.Warning);
    }

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
    }
}
