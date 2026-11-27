using MinminCountdown.Core;

namespace MinminCountdown;

// #214：撤销槽与 10 秒计时在 DesktopWorkspace；这里保留既有窗口层调用 seam。
internal static class DeleteConfirmationCopy
{
    public const string UndoWindowNotice = "删除后 10 秒内可撤销";

    public static string For(string subject) => ConfirmationCopy.Delete(subject);
}
