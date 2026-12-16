namespace MinminCountdown.Core;

// #368：确认文案由无窗 Core 统一生成，窗口层只负责展示；对象名称使用中文直角引号。
public static class ConfirmationCopy
{
    public const string UndoWindowNotice = "删除后 10 秒内可撤销";

    public static string Delete(string subject)
    {
        ArgumentNullException.ThrowIfNull(subject);
        return $"确定删除「{subject}」吗？{UndoWindowNotice}。";
    }

    public static string Complete(string subject)
    {
        ArgumentNullException.ThrowIfNull(subject);
        return $"确定完成「{subject}」吗？完成后将停止后续提醒，并清除该便签在提醒中心的全部条目。";
    }
}
