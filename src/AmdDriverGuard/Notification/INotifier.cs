namespace AmdDriverGuard.Notification;

/// <summary>通知抽象（任务 4.3）。</summary>
public interface INotifier
{
    void Notify(string title, string message);
}
