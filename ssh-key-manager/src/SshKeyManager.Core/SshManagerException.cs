namespace SshKeyManager.Core;

/// <summary>画面にそのまま出せる日本語の説明を持つ例外。秘密の値は決して入れない。</summary>
public sealed class SshManagerException(string message, string? detail = null, Exception? inner = null)
    : Exception(message, inner)
{
    /// <summary>ssh-keygen などの生の出力（折りたたんで見せる用）。</summary>
    public string? Detail { get; } = string.IsNullOrWhiteSpace(detail) ? null : detail.Trim();
}
