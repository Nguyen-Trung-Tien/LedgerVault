using Microsoft.UI.Dispatching;

namespace LedgerVault.App.WinUI.Services;

/// <summary>
/// Marshals ViewModel event-driven reloads (ActiveVaultChanged, LanguageChanged, MaskChanged)
/// back onto the WinUI 3 UI thread to prevent COMException (0x8001010E / RPC_E_WRONG_THREAD)
/// when events fire from background Task continuations using ConfigureAwait(false).
/// </summary>
public static class UiThread
{
    public static void Run(Action action)
    {
        var dq = MainWindow.CurrentInstance?.DispatcherQueue;
        if (dq is null || dq.HasThreadAccess)
        {
            action();
            return;
        }

        dq.TryEnqueue(() => action());
    }
}
