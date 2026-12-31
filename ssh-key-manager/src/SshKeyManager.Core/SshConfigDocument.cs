using System.Text;

namespace SshKeyManager.Core;

/// <summary>config の Host ブロック 1 つ。画面の「接続設定」1 件にあたる。</summary>
public sealed record ConnectionProfile
{
    /// <summary>Host に書く名前。git の URL の @ と : の間に使う。</summary>
    public required string Alias { get; init; }
    /// <summary>同じ設定で受ける別の名前（例: bitbucket.org）。</summary>
    public IReadOnlyList<string> ExtraNames { get; init; } = [];
    public string? HostName { get; init; }
    public int Port { get; init; } = 22;
    public string User { get; init; } = "git";
    /// <summary>config に書く形のパス（~/.ssh/名前 など）。</summary>
    public string? IdentityFile { get; init; }
    public bool AddKeysToAgent { get; init; }

    /// <summary>このツールが書いたブロックか。手書きのブロックは見せるだけで変えない。</summary>
    public bool IsManaged { get; init; }
    public int LineNumber { get; init; }

    public string EffectiveHostName => HostName ?? Alias;
    public HostingService? Service => HostingService.FromHostName(EffectiveHostName);
    public string RemoteUrl(string ownerAndRepository) => $"{User}@{Alias}:{ownerAndRepository}.git";
}

/// <summary>
/// ~/.ssh/config を、手書きの部分を 1 バイトも変えずに扱う。
/// 1 バイト = 1 文字（Latin-1）で持つので、Shift_JIS や壊れた文字のコメントもそのまま残る。
/// このツールが書くのは、目印のコメントで挟んだブロックだけ。
/// </summary>
public sealed class SshConfigDocument
{
    private const string BeginMark = "# >>> ssh-key-manager: ";
    private const string EndMark = "# <<< ssh-key-manager: ";

    private readonly string _text;
    private readonly string _newLine;
    private readonly List<string> _lines; // 改行込み

    private SshConfigDocument(string latin1Text)
    {
        _text = latin1Text;
        _lines = SplitLines(latin1Text);
        _newLine = latin1Text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n"
            : latin1Text.Contains('\n') ? "\n"
            : OperatingSystem.IsWindows() ? "\r\n" : "\n";
    }

    public static SshConfigDocument Parse(byte[] bytes) => new(Encoding.Latin1.GetString(bytes));
    public byte[] ToBytes() => Encoding.Latin1.GetBytes(_text);

    public IReadOnlyList<ConnectionProfile> Profiles => Blocks().Select(b => b.Profile).ToList();

    /// <summary>手書きの Host 行に、この名前がそのまま書かれている行番号（1 始まり）。なければ null。</summary>
    public int? FindHandwritten(string name) => Blocks()
        .FirstOrDefault(b => !b.Profile.IsManaged && b.Names.Contains(name, StringComparer.OrdinalIgnoreCase))?.Profile.LineNumber;

    /// <summary>ブロックを足す。<paramref name="replaceAlias"/> があれば、その場所で置き換える。</summary>
    public SshConfigDocument Save(ConnectionProfile profile, string? replaceAlias)
    {
        if (_text.StartsWith("\u00EF\u00BB\u00BF", StringComparison.Ordinal))
            throw new SshManagerException("config の先頭に BOM（見えない 3 バイト）があり、ssh が読めない形です。エディターで「BOM なしの UTF-8」にして保存し直してください。");
        var block = Render(profile);
        if (replaceAlias is not null)
        {
            var (begin, end) = ManagedRange(replaceAlias);
            return new SshConfigDocument(string.Concat(_lines.Take(begin)) + block + string.Concat(_lines.Skip(end + 1)));
        }

        // ssh は「最初に見つかった値」を使う。Host * などより先に効くよう、最初の Host / Match の前に入れる。
        // その行の前にある全体設定は、そのまま先頭に残る。
        var at = _lines.FindIndex(l => Tokenize(l) is [var k, ..] && (Is(k, "Host") || Is(k, "Match")));
        if (at < 0)
        {
            var separator = _text.Length == 0 ? "" : _text.EndsWith('\n') ? _newLine : _newLine + _newLine;
            return new SshConfigDocument(_text + separator + block);
        }
        while (at > 0 && _lines[at - 1].TrimStart().StartsWith('#') && !_lines[at - 1].StartsWith(EndMark, StringComparison.Ordinal)) at--;
        return new SshConfigDocument(string.Concat(_lines.Take(at)) + block + _newLine + string.Concat(_lines.Skip(at)));
    }

    public SshConfigDocument Remove(string alias)
    {
        var (begin, end) = ManagedRange(alias);
        // 足したときの空行も 1 行だけ片づける。
        if (end + 1 < _lines.Count && _lines[end + 1].Trim().Length == 0) end++;
        else if (end + 1 == _lines.Count && begin > 0 && _lines[begin - 1].Trim().Length == 0) begin--;
        return new SshConfigDocument(string.Concat(_lines.Take(begin)) + string.Concat(_lines.Skip(end + 1)));
    }

    private (int Begin, int End) ManagedRange(string alias)
    {
        var block = Blocks().FirstOrDefault(b => b.Profile.IsManaged && string.Equals(b.Profile.Alias, alias, StringComparison.OrdinalIgnoreCase))
            ?? throw new SshManagerException($"config の中に、このツールが作った {alias} の設定が見つかりません。手で書き換えられたようなので、エディターで直してください。");
        return (block.Begin, block.End);
    }

    private string Render(ConnectionProfile p)
    {
        var sb = new StringBuilder();
        void Line(string s) => sb.Append(s).Append(_newLine);
        Line(BeginMark + p.Alias);
        Line("Host " + string.Join(' ', [p.Alias, .. p.ExtraNames]));
        Line("    HostName " + p.EffectiveHostName);
        if (p.Port != 22) Line("    Port " + p.Port);
        Line("    User " + p.User);
        Line("    IdentityFile " + Quote(p.IdentityFile ?? throw new ArgumentException("IdentityFile")));
        Line("    IdentitiesOnly yes");
        if (p.AddKeysToAgent) Line("    AddKeysToAgent yes");
        Line(EndMark + p.Alias);
        return Encoding.Latin1.GetString(Encoding.UTF8.GetBytes(sb.ToString()));
    }

    private static string Quote(string path) => path.Any(char.IsWhiteSpace) || path.Contains('#') ? $"\"{path}\"" : path;

    private sealed record Block(ConnectionProfile Profile, IReadOnlyList<string> Names, int Begin, int End);

    private List<Block> Blocks()
    {
        var result = new List<Block>();
        var ends = new Dictionary<int, int>(); // 目印の開始行 → 終了行
        for (var i = 0; i < _lines.Count; i++)
        {
            if (!_lines[i].StartsWith(BeginMark, StringComparison.Ordinal)) continue;
            var name = _lines[i][BeginMark.Length..].Trim();
            var end = _lines.FindIndex(i, l => l.StartsWith(EndMark, StringComparison.Ordinal));
            var nested = _lines.FindIndex(i + 1, l => l.StartsWith(BeginMark, StringComparison.Ordinal));
            if (end > 0 && _lines[end][EndMark.Length..].Trim() == name && (nested < 0 || nested > end)) ends[i] = end;
        }

        for (var i = 0; i < _lines.Count; i++)
        {
            var tokens = Tokenize(_lines[i]);
            if (tokens.Count < 2 || !Is(tokens[0], "Host")) continue;
            var names = tokens.Skip(1).ToList();
            var bodyEnd = i + 1;
            string? hostName = null, user = null, identity = null;
            int? port = null;
            bool? addKeys = null;
            for (; bodyEnd < _lines.Count; bodyEnd++)
            {
                var t = Tokenize(_lines[bodyEnd]);
                if (t.Count > 0 && (Is(t[0], "Host") || Is(t[0], "Match"))) break;
                if (t.Count < 2) continue;
                // ssh と同じく、先に書かれた値を採る。
                if (Is(t[0], "HostName")) hostName ??= t[1];
                else if (Is(t[0], "User")) user ??= t[1];
                else if (Is(t[0], "Port") && int.TryParse(t[1], out var n)) port ??= n;
                else if (Is(t[0], "IdentityFile")) identity ??= t[1];
                else if (Is(t[0], "AddKeysToAgent")) addKeys ??= Is(t[1], "yes");
            }

            // 開始の目印の直後が Host 行で、目印の間に Host が 1 つだけのものが「自分のブロック」の候補。
            var managed = i > 0 && ends.TryGetValue(i - 1, out var last) && last < bodyEnd
                && _lines[i - 1][BeginMark.Length..].Trim() == names[0];
            var profile = new ConnectionProfile
            {
                Alias = Utf8(names[0]),
                ExtraNames = names.Skip(1).Select(Utf8).ToList(),
                HostName = hostName is null ? null : Utf8(hostName),
                Port = port ?? 22,
                User = user is null ? "git" : Utf8(user),
                IdentityFile = identity is null ? null : Utf8(identity),
                AddKeysToAgent = addKeys ?? false,
                LineNumber = i + 1,
            };
            // 目印の中に手で書き足された行があるときも、消してしまわないよう手書きとして扱う。
            managed = managed && identity is not null
                && string.Concat(_lines.Skip(i - 1).Take(ends[i - 1] - i + 2)).ReplaceLineEndings("\n") == Render(profile).ReplaceLineEndings("\n");
            result.Add(new Block(profile with { IsManaged = managed }, names, managed ? i - 1 : i, managed ? ends[i - 1] : bodyEnd - 1));
        }
        return result;
    }

    private static string Utf8(string latin1) => Encoding.UTF8.GetString(Encoding.Latin1.GetBytes(latin1));
    private static bool Is(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private static List<string> SplitLines(string text)
    {
        var lines = new List<string>();
        var start = 0;
        while (start < text.Length)
        {
            var nl = text.IndexOf('\n', start);
            var end = nl < 0 ? text.Length : nl + 1;
            lines.Add(text[start..end]);
            start = end;
        }
        return lines;
    }

    /// <summary>「キー 値…」「キー=値」「"空白入り"」を分ける。コメントと空行は空。</summary>
    internal static List<string> Tokenize(string line)
    {
        var tokens = new List<string>();
        var s = line.Trim();
        if (s.Length == 0 || s[0] == '#') return tokens;
        var i = 0;
        while (i < s.Length && !char.IsWhiteSpace(s[i]) && s[i] != '=') i++;
        tokens.Add(s[..i]);
        while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
        if (i < s.Length && s[i] == '=') i++;
        while (i < s.Length)
        {
            while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
            if (i >= s.Length || s[i] == '#') break;
            if (s[i] == '"')
            {
                var close = s.IndexOf('"', i + 1);
                if (close < 0) close = s.Length;
                tokens.Add(s[(i + 1)..close]);
                i = close + 1;
            }
            else
            {
                var begin = i;
                while (i < s.Length && !char.IsWhiteSpace(s[i])) i++;
                tokens.Add(s[begin..i]);
            }
        }
        return tokens;
    }
}
