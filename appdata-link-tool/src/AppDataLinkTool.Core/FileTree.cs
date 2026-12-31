using System.Security.Cryptography;

namespace AppDataLinkTool.Core;

/// <summary>フォルダの走査・コピー・照合・削除。どれもリンク（再解析ポイント）の先はたどらない。</summary>
public static class FileTree
{
    private static readonly EnumerationOptions Flat = new()
    {
        RecurseSubdirectories = false,
        AttributesToSkip = 0,
        IgnoreInaccessible = false,
        ReturnSpecialDirectories = false,
    };

    /// <summary>サイズ・件数を数え、中のリンクと読めないフォルダを集める。</summary>
    public static FolderStats Measure(string root, CancellationToken ct = default)
    {
        var stats = new FolderStats();
        var stack = new Stack<DirectoryInfo>();
        stack.Push(new DirectoryInfo(root));
        while (stack.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var dir = stack.Pop();
            IEnumerable<FileSystemInfo> entries;
            try
            {
                entries = dir.EnumerateFileSystemInfos("*", Flat).ToList();
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
            {
                stats.Inaccessible.Add(dir.FullName);
                continue;
            }
            foreach (var e in entries)
            {
                if ((e.Attributes & FileAttributes.ReparsePoint) != 0)
                {
                    stats.ReparsePoints.Add(e.FullName);
                    continue;
                }
                if (e is DirectoryInfo d)
                {
                    stats.DirectoryCount++;
                    stack.Push(d);
                }
                else if (e is FileInfo f)
                {
                    stats.FileCount++;
                    try { stats.Bytes += f.Length; } catch (IOException) { }
                }
            }
        }
        return stats;
    }

    /// <summary>
    /// source の中身を destination へコピーする。destination は存在しないか空であること。
    /// 中にリンクがあれば例外（事前チェックで弾く想定）。
    /// </summary>
    public static void Copy(string source, string destination, long totalBytes,
        Action<long, long, string>? onProgress, CancellationToken ct,
        Action<string>? beforeFile = null)
    {
        long copied = 0;
        Directory.CreateDirectory(destination);
        var dirs = new List<(DirectoryInfo src, string dst)>();
        var stack = new Stack<(DirectoryInfo src, string dst)>();
        stack.Push((new DirectoryInfo(source), destination));
        while (stack.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var (src, dst) = stack.Pop();
            dirs.Add((src, dst));
            foreach (var e in src.EnumerateFileSystemInfos("*", Flat))
            {
                ct.ThrowIfCancellationRequested();
                if ((e.Attributes & FileAttributes.ReparsePoint) != 0)
                    throw new IOException($"フォルダ内にリンクがあるためコピーできません: {e.FullName}");
                var target = Path.Combine(dst, e.Name);
                if (e is DirectoryInfo d)
                {
                    Directory.CreateDirectory(target);
                    stack.Push((d, target));
                }
                else if (e is FileInfo f)
                {
                    beforeFile?.Invoke(f.FullName);
                    onProgress?.Invoke(copied, totalBytes, f.FullName);
                    // File.Copy は Windows では CopyFile を使い、属性・更新日時・代替データストリームも写す
                    f.CopyTo(target, overwrite: false);
                    var t = new FileInfo(target);
                    try
                    {
                        t.CreationTimeUtc = f.CreationTimeUtc;
                        t.LastWriteTimeUtc = f.LastWriteTimeUtc;
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                    copied += f.Length;
                    onProgress?.Invoke(copied, totalBytes, f.FullName);
                }
            }
        }
        // フォルダの属性と日時は中身を書き終えてから戻す（深い順）
        for (int i = dirs.Count - 1; i >= 0; i--)
        {
            var (src, dst) = dirs[i];
            try
            {
                var di = new DirectoryInfo(dst);
                di.CreationTimeUtc = src.CreationTimeUtc;
                di.LastWriteTimeUtc = src.LastWriteTimeUtc;
                if (OperatingSystem.IsWindows())
                    di.Attributes = src.Attributes & ~FileAttributes.ReparsePoint;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>2つのフォルダの中身が一致するか照合する。不一致の説明を返す（一致なら null）。</summary>
    public static string? Compare(string a, string b, bool useHash,
        Action<long, long>? onProgress, CancellationToken ct)
    {
        var la = List(a, ct);
        var lb = List(b, ct);
        var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var mapB = lb.ToDictionary(x => x.Rel, comparer);
        if (la.Count != lb.Count)
        {
            var missing = la.FirstOrDefault(x => !mapB.ContainsKey(x.Rel));
            return missing is null
                ? $"項目数が違います（{la.Count} 件と {lb.Count} 件）"
                : $"コピー先にありません: {missing.Rel}";
        }
        long total = la.Where(x => !x.IsDir).Sum(x => x.Length);
        long done = 0;
        foreach (var x in la)
        {
            ct.ThrowIfCancellationRequested();
            if (!mapB.TryGetValue(x.Rel, out var y)) return $"コピー先にありません: {x.Rel}";
            if (x.IsDir != y.IsDir) return $"種類が違います: {x.Rel}";
            if (x.IsDir) continue;
            if (x.Length != y.Length) return $"サイズが違います: {x.Rel}（{x.Length} と {y.Length}）";
            if (useHash && !SameHash(Path.Combine(a, x.Rel), Path.Combine(b, y.Rel), ct))
                return $"内容が違います: {x.Rel}";
            done += x.Length;
            onProgress?.Invoke(done, total);
        }
        return null;
    }

    private sealed record Item(string Rel, bool IsDir, long Length);

    private static List<Item> List(string root, CancellationToken ct)
    {
        var result = new List<Item>();
        var rootFull = Path.GetFullPath(root);
        var stack = new Stack<DirectoryInfo>();
        stack.Push(new DirectoryInfo(rootFull));
        while (stack.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var dir = stack.Pop();
            foreach (var e in dir.EnumerateFileSystemInfos("*", Flat))
            {
                var rel = Path.GetRelativePath(rootFull, e.FullName);
                if ((e.Attributes & FileAttributes.ReparsePoint) != 0)
                {
                    result.Add(new Item(rel, false, -1));
                    continue;
                }
                if (e is DirectoryInfo d) { result.Add(new Item(rel, true, 0)); stack.Push(d); }
                else if (e is FileInfo f) result.Add(new Item(rel, false, f.Length));
            }
        }
        return result;
    }

    private static bool SameHash(string p1, string p2, CancellationToken ct)
    {
        using var s1 = new FileStream(p1, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 20);
        using var s2 = new FileStream(p2, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 20);
        var h1 = SHA256.HashData(s1);
        ct.ThrowIfCancellationRequested();
        var h2 = SHA256.HashData(s2);
        return h1.AsSpan().SequenceEqual(h2);
    }

    /// <summary>
    /// フォルダを丸ごと削除する。読み取り専用属性は外してから消す。
    /// 中にリンクがあっても、リンク先はたどらずリンクそのものだけを消す。
    /// </summary>
    public static void ForceDelete(string path, ILinkService links)
    {
        var kind = links.GetLinkKind(path);
        if (kind == LinkKind.Missing) return;
        if (kind is LinkKind.Junction or LinkKind.SymbolicLink)
            throw new IOException($"リンクを丸ごと削除しようとしたため止めました: {path}");

        var stack = new Stack<DirectoryInfo>();
        var all = new List<DirectoryInfo>();
        stack.Push(new DirectoryInfo(path));
        while (stack.Count > 0)
        {
            var dir = stack.Pop();
            all.Add(dir);
            foreach (var e in dir.EnumerateFileSystemInfos("*", Flat))
            {
                if ((e.Attributes & FileAttributes.ReparsePoint) != 0)
                {
                    var k = links.GetLinkKind(e.FullName);
                    if (k is LinkKind.Junction or LinkKind.SymbolicLink) links.RemoveLink(e.FullName);
                    else throw new IOException($"削除できない種類の項目があります: {e.FullName}");
                    continue;
                }
                if ((e.Attributes & FileAttributes.ReadOnly) != 0)
                    e.Attributes &= ~FileAttributes.ReadOnly;
                if (e is DirectoryInfo d) stack.Push(d);
                else e.Delete();
            }
        }
        for (int i = all.Count - 1; i >= 0; i--)
        {
            if ((all[i].Attributes & FileAttributes.ReadOnly) != 0)
                all[i].Attributes &= ~FileAttributes.ReadOnly;
            all[i].Delete();
        }
    }
}
