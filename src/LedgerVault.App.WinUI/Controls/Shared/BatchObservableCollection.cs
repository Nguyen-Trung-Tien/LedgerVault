using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;

namespace LedgerVault.App.WinUI.Controls.Shared;

/// <summary>
/// ObservableCollection that supports atomic ReplaceAll to emit a single CollectionChanged(Reset)
/// instead of N separate Add layout passes, eliminating UI jitter/flicker on WinUI ListView/ItemsRepeater.
/// </summary>
public sealed class BatchObservableCollection<T> : ObservableCollection<T>
{
    public void ReplaceAll(IEnumerable<T> items)
    {
        CheckReentrancy();
        var next = items as IList<T> ?? items.ToList();
        var comparer = EqualityComparer<T>.Default;

        // If transitioning from empty or huge batch delta, use single Reset for speed.
        if (Items.Count == 0 || next.Count == 0 || Math.Abs(next.Count - Items.Count) > 25)
        {
            if (Items.Count == 0 && next.Count == 0)
            {
                return;
            }

            Items.Clear();
            foreach (var item in next)
            {
                Items.Add(item);
            }

            OnPropertyChanged(new PropertyChangedEventArgs(nameof(Count)));
            OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
            OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
            return;
        }

        // Fast exact-match check: emit zero events when nothing changed.
        if (Items.Count == next.Count)
        {
            var allEqual = true;
            for (var i = 0; i < Items.Count; i++)
            {
                if (!comparer.Equals(Items[i], next[i]))
                {
                    allEqual = false;
                    break;
                }
            }

            if (allEqual)
            {
                return;
            }
        }

        // Minimal in-place diff (Replace / Add / Remove) so WinUI 3 ListView/ItemsRepeater
        // NEVER destroys unaffected containers or jumps scroll position on edit/delete.
        var shared = Math.Min(Items.Count, next.Count);
        for (var i = 0; i < shared; i++)
        {
            if (!comparer.Equals(Items[i], next[i]))
            {
                var oldItem = Items[i];
                Items[i] = next[i];
                OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
                OnCollectionChanged(new NotifyCollectionChangedEventArgs(
                    NotifyCollectionChangedAction.Replace, next[i], oldItem, i));
            }
        }

        if (next.Count > shared)
        {
            for (var i = shared; i < next.Count; i++)
            {
                Items.Add(next[i]);
                OnPropertyChanged(new PropertyChangedEventArgs(nameof(Count)));
                OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
                OnCollectionChanged(new NotifyCollectionChangedEventArgs(
                    NotifyCollectionChangedAction.Add, next[i], i));
            }
        }
        else if (Items.Count > shared)
        {
            for (var i = Items.Count - 1; i >= shared; i--)
            {
                var removed = Items[i];
                Items.RemoveAt(i);
                OnPropertyChanged(new PropertyChangedEventArgs(nameof(Count)));
                OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
                OnCollectionChanged(new NotifyCollectionChangedEventArgs(
                    NotifyCollectionChangedAction.Remove, removed, i));
            }
        }
    }
}
