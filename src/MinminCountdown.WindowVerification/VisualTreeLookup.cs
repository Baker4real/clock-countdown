using System.Windows;
using System.Windows.Automation;
using System.Windows.Media;

namespace MinminCountdown.WindowVerification;

/// <summary>
/// Single canonical visual/logical tree lookup module shared across WindowVerification.
/// Eliminates duplicated Required/FindByAutomationId/VisualDescendants helpers across
/// scenarios, exercises, and reports.
/// </summary>
internal static class VisualTreeLookup
{
    internal static T Required<T>(FrameworkElement root, string name) where T : class =>
        root.FindName(name) as T
        ?? throw new InvalidOperationException($"验证控件缺失：{name}（{typeof(T).Name}）。");

    internal static IEnumerable<T> VisualDescendants<T>(DependencyObject root)
        where T : DependencyObject =>
        VisualDescendantsCore<T>(root, includeSelf: false);

    internal static IEnumerable<T> VisualSelfAndDescendants<T>(DependencyObject root)
        where T : DependencyObject =>
        VisualDescendantsCore<T>(root, includeSelf: true);

    private static IEnumerable<T> VisualDescendantsCore<T>(DependencyObject root, bool includeSelf)
        where T : DependencyObject
    {
        if (includeSelf && root is T self)
        {
            yield return self;
        }

        if (root is not Visual)
        {
            yield break;
        }

        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var index = 0; index < count; index++)
        {
            var child = VisualTreeHelper.GetChild(root, index);
            if (child is T match)
            {
                yield return match;
            }

            foreach (var descendant in VisualDescendantsCore<T>(child, includeSelf: false))
            {
                yield return descendant;
            }
        }
    }

    internal static IEnumerable<T> LogicalDescendants<T>(DependencyObject? root)
        where T : DependencyObject
    {
        if (root is null)
        {
            yield break;
        }

        foreach (var child in LogicalTreeHelper.GetChildren(root))
        {
            if (child is T match)
            {
                yield return match;
            }

            if (child is DependencyObject dependencyChild)
            {
                foreach (var descendant in LogicalDescendants<T>(dependencyChild))
                {
                    yield return descendant;
                }
            }
        }
    }

    internal static IEnumerable<T> VisualAndLogicalDescendants<T>(DependencyObject root, bool includeSelf = true)
        where T : DependencyObject
    {
        var visited = new HashSet<DependencyObject>();
        var queue = new Queue<DependencyObject>();
        queue.Enqueue(root);
        visited.Add(root);
        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            if ((includeSelf || !ReferenceEquals(current, root)) && current is T match)
            {
                yield return match;
            }

            if (current is Visual)
            {
                var count = VisualTreeHelper.GetChildrenCount(current);
                for (var index = 0; index < count; index++)
                {
                    var child = VisualTreeHelper.GetChild(current, index);
                    if (visited.Add(child))
                    {
                        queue.Enqueue(child);
                    }
                }
            }

            foreach (var logical in LogicalTreeHelper.GetChildren(current).OfType<DependencyObject>())
            {
                if (visited.Add(logical))
                {
                    queue.Enqueue(logical);
                }
            }
        }
    }

    internal static T[] FindAllByAutomationId<T>(
        DependencyObject root,
        string automationId,
        bool includeLogical = false,
        bool matchElementName = false,
        bool includeSelf = false)
        where T : DependencyObject
    {
        var candidates = includeLogical
            ? VisualAndLogicalDescendants<T>(root, includeSelf: true)
            : includeSelf
                ? VisualSelfAndDescendants<T>(root)
                : VisualDescendants<T>(root);
        return candidates
            .Where(element => MatchesAutomationId(element, automationId, matchElementName))
            .ToArray();
    }

    internal static T? TryFindByAutomationId<T>(
        DependencyObject root,
        string automationId,
        bool includeLogical = false,
        bool matchElementName = false,
        bool includeSelf = false)
        where T : DependencyObject
    {
        var candidates = includeLogical
            ? VisualAndLogicalDescendants<T>(root, includeSelf: true)
            : includeSelf
                ? VisualSelfAndDescendants<T>(root)
                : VisualDescendants<T>(root);
        return candidates.FirstOrDefault(element => MatchesAutomationId(element, automationId, matchElementName));
    }

    internal static T FindByAutomationId<T>(
        DependencyObject root,
        string automationId,
        bool includeLogical = false,
        bool matchElementName = false,
        bool allowMultipleTakeFirst = false,
        bool includeSelf = false)
        where T : DependencyObject
    {
        var matches = FindAllByAutomationId<T>(root, automationId, includeLogical, matchElementName, includeSelf);
        if (matches.Length == 0)
        {
            throw new InvalidOperationException($"窗口缺少 AutomationId={automationId} 的 {typeof(T).Name}。");
        }

        if (matches.Length > 1 && !allowMultipleTakeFirst)
        {
            throw new InvalidOperationException(
                $"期望找到 1 个 {typeof(T).Name}({automationId})，实际找到 {matches.Length} 个。");
        }

        return matches[0];
    }

    internal static bool IsVisualDescendantOf(DependencyObject control, DependencyObject ancestor)
    {
        for (DependencyObject? current = control; current is not null; current = VisualTreeHelper.GetParent(current))
        {
            if (ReferenceEquals(current, ancestor))
            {
                return true;
            }
        }

        return false;
    }

    private static bool MatchesAutomationId(
        DependencyObject element,
        string automationId,
        bool matchElementName)
    {
        if (string.Equals(AutomationProperties.GetAutomationId(element), automationId, StringComparison.Ordinal))
        {
            return true;
        }

        return matchElementName &&
               element is FrameworkElement fe &&
               string.Equals(fe.Name, automationId, StringComparison.Ordinal);
    }
}
