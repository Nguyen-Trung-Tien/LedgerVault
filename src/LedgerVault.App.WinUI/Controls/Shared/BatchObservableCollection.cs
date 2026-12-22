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
        Items.Clear();
        foreach (var item in items)
        {
            Items.Add(item);
        }

        OnPropertyChanged(new PropertyChangedEventArgs(nameof(Count)));
        OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
        OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
    }
}
