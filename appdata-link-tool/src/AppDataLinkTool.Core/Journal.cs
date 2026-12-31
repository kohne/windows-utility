using System.Text.Json;
using System.Text.Json.Serialization;

namespace AppDataLinkTool.Core;

public enum JournalOperation { Link, Unlink }

/// <summary>処理の段階。途中で止まったときに、どこまで進んだかを判断するために使う。</summary>
public enum JournalStep
{
    // リンク作成
    RenamingSource,
    Copying,
    Verifying,
    CreatingLink,
    CheckingLink,
    DeletingBackup,
    // リンク解除
    CopyingBack,
    VerifyingBack,
    RemovingLink,
    RenamingRestored,
    DeletingTarget,
}

/// <summary>実行中の処理の記録。処理が終わると消す。</summary>
public sealed class JournalEntry
{
    public Guid Id { get; set; } = Guid.NewGuid();
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public JournalOperation Operation { get; set; }
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public JournalStep Step { get; set; }
    /// <summary>AppData 側の元のパス（リンクを置く場所）。</summary>
    public string OriginalPath { get; set; } = "";
    /// <summary>リンク作成時、元フォルダの退避先（同じ親フォルダ内）。</summary>
    public string? BackupPath { get; set; }
    /// <summary>リンク解除時、書き戻し中の一時フォルダ（同じ親フォルダ内）。</summary>
    public string? RestorePath { get; set; }
    /// <summary>移動先（リンク先）のパス。</summary>
    public string DestinationPath { get; set; } = "";
    /// <summary>移動先フォルダが処理の前から（空で）あったか。</summary>
    public bool DestinationPreExisted { get; set; }
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public LinkType LinkType { get; set; }
    public bool KeepTarget { get; set; }
    public bool VerifyWithHash { get; set; }
    public DateTime StartedUtc { get; set; } = DateTime.UtcNow;
}

/// <summary>記録ファイルの読み書き。書き込みは一時ファイル経由で置き換える。</summary>
public sealed class JournalStore
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public JournalStore(string filePath) => FilePath = filePath;

    public string FilePath { get; }

    public void Save(JournalEntry entry)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        var tmp = FilePath + ".tmp";
        using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            JsonSerializer.Serialize(fs, entry, Options);
            fs.Flush(flushToDisk: true);
        }
        File.Move(tmp, FilePath, overwrite: true);
    }

    public JournalEntry? Load()
    {
        if (!File.Exists(FilePath)) return null;
        try
        {
            return JsonSerializer.Deserialize<JournalEntry>(File.ReadAllText(FilePath), Options);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public void Clear()
    {
        if (File.Exists(FilePath)) File.Delete(FilePath);
    }
}
