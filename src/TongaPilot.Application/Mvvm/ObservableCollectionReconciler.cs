using System.Collections.ObjectModel;

namespace TongaPilot.Application.Mvvm;

/// <summary>
/// Reconciles an observable collection to a target sequence using only
/// remove/insert/move operations, so bound item controls can retain existing
/// containers instead of rebuilding after a Reset notification.
/// </summary>
public static class ObservableCollectionReconciler
{
    public static void Reconcile<T>(
        ObservableCollection<T> target,
        IReadOnlyList<T> desired,
        IEqualityComparer<T>? comparer = null)
        where T : notnull
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(desired);
        comparer ??= EqualityComparer<T>.Default;

        var remaining = new Dictionary<T, int>(comparer);
        foreach (var item in desired)
        {
            remaining[item] = remaining.TryGetValue(item, out var count) ? count + 1 : 1;
        }

        for (var index = target.Count - 1; index >= 0; index--)
        {
            var item = target[index];
            if (remaining.TryGetValue(item, out var count) && count > 0)
            {
                remaining[item] = count - 1;
                continue;
            }
            target.RemoveAt(index);
        }

        for (var index = 0; index < desired.Count; index++)
        {
            var item = desired[index];
            var current = Find(target, item, index, comparer);
            if (current < 0)
                target.Insert(index, item);
            else if (current != index)
                target.Move(current, index);
        }
    }

    private static int Find<T>(
        ObservableCollection<T> target,
        T item,
        int start,
        IEqualityComparer<T> comparer)
        where T : notnull
    {
        for (var index = start; index < target.Count; index++)
        {
            if (comparer.Equals(target[index], item))
                return index;
        }
        return -1;
    }
}
