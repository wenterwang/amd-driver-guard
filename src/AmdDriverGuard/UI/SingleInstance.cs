using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace AmdDriverGuard.UI;

/// <summary>
/// 单实例保护：托盘模式只允许一个进程。重复启动时广播 WM_SHOW 消息，
/// 让已有实例把面板调到前台，而不是新开一个托盘图标。
/// </summary>
public static class SingleInstance
{
    private const string MutexName = @"Local\AMD-Driver-Guard-SingleInstance";
    private const string ShowMessageName = "AMDDriverGuard.ShowPanel";

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessage(string lpString);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint Msg,
        IntPtr wParam, IntPtr lParam, uint fuFlags, uint uTimeout, out IntPtr lpdwResult);

    private const uint SMTO_ABORTIFHUNG = 0x0002;
    private static readonly IntPtr HwndBroadcast = new(0xffff);

    /// <summary>尝试获取单实例锁。取得后必须保持 Mutex 存活至进程退出。</summary>
    public static Mutex? Acquire()
    {
        var mutex = new Mutex(true, MutexName, out var createdNew);
        return createdNew ? mutex : null;
    }

    /// <summary>实例已存在时调用：通知已有实例显示面板。</summary>
    public static void NotifyExisting()
    {
        try
        {
            var msg = RegisterWindowMessage(ShowMessageName);
            if (msg == 0) return;
            SendMessageTimeout(HwndBroadcast, msg, IntPtr.Zero, IntPtr.Zero,
                SMTO_ABORTIFHUNG, 1000, out _);
        }
        catch
        {
            // 通知失败不影响主流程：用户仍可双击托盘图标打开面板
        }
    }

    /// <summary>隐藏窗口，接收其他实例发来的"显示面板"广播消息。</summary>
    public sealed class ShowListener : NativeWindow, IDisposable
    {
        private readonly Action _onShow;
        private readonly uint _msg;

        public ShowListener(Action onShow)
        {
            _onShow = onShow;
            _msg = RegisterWindowMessage(ShowMessageName);
            // 隐藏的顶层窗口：HWND_BROADCAST 只发给顶层窗口，message-only 窗口收不到
            CreateParams cp = new()
            {
                Caption = "AMD-Driver-Guard-ShowListener",
                Style = 0,      // 无 WS_VISIBLE：窗口不可见
                Parent = IntPtr.Zero
            };
            // 创建隐藏窗口偶发 Win32Exception(1400)，不能让它杀掉托盘进程。
            // 失败时降级：重复启动仍可通知（SendMessageTimeout 走 HWND_BROADCAST），
            // 只是本实例收不到广播，用户仍可双击托盘图标打开面板。
            try { CreateHandle(cp); }
            catch (System.ComponentModel.Win32Exception) { /* 降级：不影响托盘主功能 */ }
        }

        protected override void WndProc(ref Message m)
        {
            if (_msg != 0 && m.Msg == (int)_msg)
            {
                _onShow();
                return;
            }
            base.WndProc(ref m);
        }

        public void Dispose()
        {
            // 句柄创建失败时 Handle 为 0，DestroyHandle 会抛异常
            if (Handle != IntPtr.Zero) DestroyHandle();
        }
    }
}
