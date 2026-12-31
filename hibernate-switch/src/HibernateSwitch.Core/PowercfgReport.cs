namespace HibernateSwitch.Core;

/// <summary>powercfg /a の出力から、休止状態が使えない理由を抜き出す。</summary>
public static class PowercfgReport
{
    private static readonly string[] Headings = { "休止状態", "Hibernate" };

    /// <summary>
    /// 見出し「休止状態」より深く字下げされた行を返す。見つからなければ null。
    /// 表示言語によって見出しが違うので、状態の判定には使わない。
    /// </summary>
    public static string? FindReason(string? output)
    {
        if (string.IsNullOrWhiteSpace(output))
        {
            return null;
        }

        var lines = output.Replace("\r\n", "\n").Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            if (!Headings.Contains(lines[i].Trim(), StringComparer.OrdinalIgnoreCase))
            {
                continue;
            }

            var indent = Indent(lines[i]);
            var reasons = lines.Skip(i + 1)
                .TakeWhile(l => l.Trim().Length > 0 && Indent(l) > indent)
                .Select(l => l.Trim())
                .ToList();
            if (reasons.Count > 0)
            {
                return string.Join(Environment.NewLine, reasons);
            }
        }

        return null;
    }

    private static int Indent(string line) => line.TakeWhile(c => c is ' ' or '\t').Sum(c => c == '\t' ? 8 : 1);
}
