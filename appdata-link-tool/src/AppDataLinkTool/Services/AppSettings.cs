using System.IO;
using System.Text.Json;
using AppDataLinkTool.Core;

namespace AppDataLinkTool.Services;

/// <summary>画面の設定。%LOCALAPPDATA%\AppDataLinkTool\settings.json に保存する。</summary>
public sealed class AppSettings
{
    public string DestinationBase { get; set; } = "";
    public LinkType LinkType { get; set; } = LinkType.Junction;
    public bool VerifyWithHash { get; set; }
    public bool KeepTargetOnUnlink { get; set; }
    public AppDataCategory LastCategory { get; set; } = AppDataCategory.Local;
    /// <summary>基準フォルダを画面で自分で変えたか。変えていなければ既定値に合わせる。</summary>
    public bool DestinationBaseCustomized { get; set; }
    /// <summary>最後に選んだ任意のフォルダ。</summary>
    public string? LastCustomRoot { get; set; }
    /// <summary>最後に任意のフォルダを表示していたか。</summary>
    public bool LastRootIsCustom { get; set; }

    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public static AppSettings Load(string path)
    {
        try
        {
            if (File.Exists(path))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path), Options) ?? new AppSettings();
        }
        catch { }
        return new AppSettings();
    }

    public void Save(string path)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(this, Options));
        }
        catch { }
    }

    /// <summary>システムドライブ以外で最初の固定ドライブの「X:\Users\ユーザー名」。無ければ空。</summary>
    public static string SuggestDestinationBase()
    {
        var systemRoot = Path.GetPathRoot(Environment.GetFolderPath(Environment.SpecialFolder.Windows)) ?? "C:\\";
        foreach (var d in DriveInfo.GetDrives())
        {
            try
            {
                if (d.IsReady && d.DriveType == DriveType.Fixed &&
                    !string.Equals(d.RootDirectory.FullName, systemRoot, StringComparison.OrdinalIgnoreCase))
                    return DestinationMapper.DefaultBaseFor(d.RootDirectory.FullName, Environment.UserName);
            }
            catch { }
        }
        return "";
    }

    /// <summary>
    /// 保存された基準フォルダを読む。自分で変えた値はそのまま使い、
    /// 空か 1.0.0 の既定値（X:\AppDataLinks\ユーザー名）のままなら、新しい既定値にする。
    /// </summary>
    public string ResolveDestinationBase()
    {
        if (DestinationBaseCustomized && !string.IsNullOrWhiteSpace(DestinationBase)) return DestinationBase;
        if (string.IsNullOrWhiteSpace(DestinationBase) || DestinationMapper.IsLegacyDefault(DestinationBase, Environment.UserName))
            return SuggestDestinationBase();
        DestinationBaseCustomized = true; // 1.0.0 で自分で変えていた値
        return DestinationBase;
    }
}
