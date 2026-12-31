using System.Windows;
using SshKeyManager.App.Views;
using SshKeyManager.Core;

namespace SshKeyManager.App;

/// <summary>画面を出す役。MainViewModel は窓を直接知らない。</summary>
public sealed class Dialogs(Window owner)
{
    public void Show(string title, string message, string? detail = null) => MessageWindow.Show(owner, title, message, detail);

    public bool Confirm(string title, string message, string ok, bool danger = false, string? detail = null, string cancel = "やめる") =>
        MessageWindow.Confirm(owner, title, message, ok, danger, detail, cancel);

    public (bool Ok, bool Option) ConfirmWithOption(string title, string message, string ok, string option, bool danger) =>
        MessageWindow.Confirm(owner, title, message, ok, option, danger);

    public Secret? AskPassphrase(string keyName, string purpose, string ok) => PassphraseWindow.Ask(owner, keyName, purpose, ok);

    public (Secret? Current, Secret? New)? AskPassphraseChange(string keyName, bool encrypted) => PassphraseWindow.AskChange(owner, keyName, encrypted);

    public NewKeyInput? NewKey(KeyService keys, ConnectionService connections, SshPaths paths)
    {
        var w = new NewKeyWindow(owner, keys, connections, paths);
        return w.ShowDialog() == true ? w.Result : null;
    }

    public ConnectionProfile? EditConnection(ConnectionService connections, SshPaths paths, IReadOnlyList<KeyEntry> keys,
        ConnectionProfile? edit, KeyEntry? key = null, HostingService? service = null)
    {
        var w = new ConnectionWindow(owner, connections, paths, keys, edit, key, service);
        return w.ShowDialog() == true ? w.Result : null;
    }
}
