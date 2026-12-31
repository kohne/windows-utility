using System.Text.RegularExpressions;

namespace SshKeyManager.Core;

public enum KeyAlgorithm { EcdsaP384, Ed25519, Rsa4096 }

public sealed record NewKeyRequest(string Name, KeyAlgorithm Algorithm, string Comment);

public sealed partial class KeyService(SshPaths paths, SshTools tools, string askpassExecutable)
{
    /// <summary>総当たりを遅くする回数（ssh-keygen -a）。OpenSSH の既定より多め。</summary>
    private const string KdfRounds = "64";
    public const int MinimumPassphraseLength = 8;

    /// <summary>使えない名前なら理由を返す。使えるなら null。</summary>
    public string? ValidateNewName(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "ファイル名を入れてください。";
        if (!NamePattern().IsMatch(name)) return "ファイル名は半角の英数字と . _ - だけで、英数字から始めてください（64 文字まで）。";
        if (name.EndsWith('.') || name.EndsWith(".pub", StringComparison.OrdinalIgnoreCase)) return "ファイル名の末尾に . と .pub は使えません。";
        if (ReservedPattern().IsMatch(name)) return "この名前は ssh や Windows が別の用途で使うため、鍵には使えません。";
        var path = Path.Combine(paths.SshDirectory, name);
        if (Path.Exists(path)) return $"{name} は既にあります。上書きはしないので、別の名前にしてください。";
        if (Path.Exists(path + ".pub")) return $"{name}.pub が既にあります。上書きはしないので、別の名前にしてください。";
        return null;
    }

    public static string? ValidateNewPassphrase(string passphrase)
    {
        if (passphrase.Length < MinimumPassphraseLength) return $"パスフレーズは {MinimumPassphraseLength} 文字以上にしてください。";
        if (passphrase.Length > 500) return "パスフレーズは 500 文字までにしてください。";
        // 端末やアプリごとに文字コードが違うと、後で開けなくなる。
        if (passphrase.Any(c => c is < ' ' or > '~')) return "パスフレーズは半角の英数字・記号・空白だけにしてください。";
        return null;
    }

    public static string? ValidateComment(string comment) =>
        comment.Any(char.IsControl) ? "コメントに改行などは使えません。" :
        comment.Length > 200 ? "コメントは 200 文字までにしてください。" : null;

    public async Task<KeyEntry> CreateAsync(NewKeyRequest request, Secret? passphrase, CancellationToken cancel = default)
    {
        Reject(ValidateNewName(request.Name));
        Reject(ValidateComment(request.Comment));
        paths.EnsureDirectory();

        using var work = new WorkDirectory(paths.SshDirectory);
        var temp = work.File("key");
        string[] type = request.Algorithm switch
        {
            KeyAlgorithm.EcdsaP384 => ["-t", "ecdsa", "-b", "384"],
            KeyAlgorithm.Ed25519 => ["-t", "ed25519"],
            KeyAlgorithm.Rsa4096 => ["-t", "rsa", "-b", "4096"],
            _ => throw new ArgumentOutOfRangeException(nameof(request)),
        };
        var encrypted = passphrase is { IsEmpty: false };
        List<string> args = ["-q", .. type, "-a", KdfRounds, "-C", request.Comment, "-f", temp];
        ProcessResult result;
        if (encrypted)
        {
            result = await RunWithAnswersAsync(tools.Keygen, args, _ => passphrase, 2, cancel).ConfigureAwait(false);
        }
        else
        {
            args.AddRange(["-N", ""]); // 空であることだけが引数に出る
            result = await ProcessRunner.RunAsync(tools.Keygen, args, timeout: TimeSpan.FromMinutes(2), cancel: cancel).ConfigureAwait(false);
        }

        var made = File.Exists(temp) ? KeyStore.TryRead(temp) : null;
        if (result.ExitCode != 0 || made?.Public is null)
            throw new SshManagerException("鍵を作成できませんでした。", result.AllOutput);
        // ssh-keygen は、答えを受け取れないと「パスフレーズなし」で作ってしまうことがある。必ず確かめる。
        EnsureProtection(made, encrypted);

        FilePermissions.Restrict(temp);
        var target = Path.Combine(paths.SshDirectory, request.Name);
        try
        {
            File.Move(temp, target, overwrite: false);
            try
            {
                File.Move(temp + ".pub", target + ".pub", overwrite: false);
            }
            catch
            {
                File.Delete(target); // 今この処理で置いた鍵だけを戻す
                throw;
            }
        }
        catch (IOException e)
        {
            throw new SshManagerException("鍵を .ssh フォルダーに置けませんでした。既にあるファイルは変えていません。", e.Message, e);
        }
        return KeyStore.TryRead(target) ?? throw new SshManagerException("作成した鍵を読み直せませんでした。");
    }

    /// <summary>パスフレーズを変更・設定・解除する。写しで済ませ、確かめてから元と入れ替える。</summary>
    public async Task ChangePassphraseAsync(KeyEntry key, Secret? oldPassphrase, Secret? newPassphrase, CancellationToken cancel = default)
    {
        var encrypted = newPassphrase is { IsEmpty: false };
        using var empty = Secret.From("");
        using var work = new WorkDirectory(paths.SshDirectory);
        var temp = work.File("key");
        File.Copy(key.PrivatePath, temp);
        FilePermissions.Restrict(temp);

        var before = key.Public ?? await ReadPublicAsync(temp, oldPassphrase, cancel).ConfigureAwait(false);
        var result = await RunWithAnswersAsync(tools.Keygen, ["-q", "-p", "-a", KdfRounds, "-f", temp],
            prompt => prompt.Contains("old", StringComparison.OrdinalIgnoreCase) ? oldPassphrase : newPassphrase ?? empty,
            3, cancel).ConfigureAwait(false);
        if (result.ExitCode != 0)
            throw IsWrongPassphrase(result)
                ? new SshManagerException("今のパスフレーズが違います。鍵は変えていません。", result.AllOutput)
                : new SshManagerException("パスフレーズを変更できませんでした。鍵は変えていません。", result.AllOutput);

        var changed = KeyStore.TryRead(temp) ?? throw new SshManagerException("変更後の鍵を読めませんでした。元の鍵は変えていません。");
        EnsureProtection(changed, encrypted);
        var after = await ReadPublicAsync(temp, newPassphrase, cancel).ConfigureAwait(false);
        if (after.Base64 != before.Base64)
            throw new SshManagerException("秘密鍵と公開鍵の組が合わないため、中止しました。元の鍵は変えていません。");

        File.Replace(temp, key.PrivatePath, null);
        FilePermissions.Restrict(key.PrivatePath);
    }

    /// <summary>なくなった .pub を秘密鍵から作り直す。既にあるファイルは上書きしない。</summary>
    public async Task<PublicKey> RestorePublicFileAsync(KeyEntry key, Secret? passphrase, CancellationToken cancel = default)
    {
        if (Path.Exists(key.PublicPath)) throw new SshManagerException($"{key.Name}.pub は既にあります。");
        var pub = await ReadPublicAsync(key.PrivatePath, passphrase, cancel).ConfigureAwait(false);
        await using var stream = new FileStream(key.PublicPath, FileMode.CreateNew, FileAccess.Write);
        await using var writer = new StreamWriter(stream);
        await writer.WriteAsync(pub.Line + "\n").ConfigureAwait(false);
        return pub;
    }

    /// <summary>秘密鍵と公開鍵を、渡された方法（アプリではごみ箱）で片づける。</summary>
    public static void Delete(KeyEntry key, Action<string> moveToTrash)
    {
        if (File.Exists(key.PrivatePath)) moveToTrash(key.PrivatePath);
        if (File.Exists(key.PublicPath)) moveToTrash(key.PublicPath);
    }

    private async Task<PublicKey> ReadPublicAsync(string privatePath, Secret? passphrase, CancellationToken cancel)
    {
        var result = await RunWithAnswersAsync(tools.Keygen, ["-y", "-f", privatePath], _ => passphrase, 1, cancel).ConfigureAwait(false);
        if (result.ExitCode != 0)
            throw IsWrongPassphrase(result)
                ? new SshManagerException("パスフレーズが違います。", result.AllOutput)
                : new SshManagerException("秘密鍵を読めませんでした。", result.AllOutput);
        return PublicKey.TryParse(result.StandardOutput) ?? throw new SshManagerException("公開鍵を取り出せませんでした。", result.StandardError);
    }

    internal static bool IsWrongPassphrase(ProcessResult result) =>
        result.AllOutput.Contains("incorrect passphrase", StringComparison.OrdinalIgnoreCase);

    private static void EnsureProtection(KeyEntry key, bool encrypted)
    {
        var expected = encrypted ? PrivateKeyProtection.Encrypted : PrivateKeyProtection.None;
        if (key.Protection != expected)
            throw new SshManagerException(encrypted
                ? "パスフレーズが鍵に設定されなかったため、中止しました。鍵は残していません。OpenSSH を新しい版にしてから、もう一度試してください。"
                : "鍵の状態を確認できなかったため、中止しました。");
    }

    private Task<ProcessResult> RunWithAnswersAsync(string executable, IEnumerable<string> args,
        Func<string, Secret?> choose, int maxAnswers, CancellationToken cancel) =>
        RunWithAnswersAsync(executable, args, askpassExecutable, choose, maxAnswers, cancel);

    /// <summary>決まった回数だけ質問に答えながら実行する。回数を超えた質問には答えない。</summary>
    internal static async Task<ProcessResult> RunWithAnswersAsync(string executable, IEnumerable<string> args, string askpassExecutable,
        Func<string, Secret?> choose, int maxAnswers, CancellationToken cancel)
    {
        var remaining = maxAnswers;
        await using var server = new AskpassServer((prompt, _) =>
            Task.FromResult(Interlocked.Decrement(ref remaining) < 0 ? null : choose(prompt)?.CopyBytes()));
        return await ProcessRunner.RunAsync(executable, args, server.BuildEnvironment(askpassExecutable), TimeSpan.FromMinutes(2), cancel).ConfigureAwait(false);
    }

    private static void Reject(string? problem)
    {
        if (problem is not null) throw new SshManagerException(problem);
    }

    [GeneratedRegex(@"\A[A-Za-z0-9][A-Za-z0-9._-]{0,63}\z")]
    private static partial Regex NamePattern();

    [GeneratedRegex(@"\A(config|known_hosts2?|authorized_keys2?|environment|rc|ssh-key-manager.*|config\..*|known_hosts\..*|(con|prn|aux|nul|com\d|lpt\d)(\..*)?)\z", RegexOptions.IgnoreCase)]
    private static partial Regex ReservedPattern();

    /// <summary>.ssh の中に作る一時フォルダー。同じドライブなので、入れ替えは名前の付け替えだけで済む。</summary>
    private sealed class WorkDirectory : IDisposable
    {
        private readonly string _path;

        public WorkDirectory(string parent)
        {
            _path = Path.Combine(parent, ".sshkm-" + Guid.NewGuid().ToString("N"));
            if (OperatingSystem.IsWindows()) Directory.CreateDirectory(_path);
            else Directory.CreateDirectory(_path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        public string File(string name) => Path.Combine(_path, name);

        public void Dispose()
        {
            try { Directory.Delete(_path, recursive: true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }
}
