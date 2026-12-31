namespace HibernateSwitch.Core;

public enum Severity
{
    /// <summary>不便になる、動作が変わる。</summary>
    Caution,
    /// <summary>データを失う、変更が失敗する、会社の設定とぶつかる。</summary>
    Important,
}

public sealed record Concern(string Id, Severity Severity, string Title, string Detail, string? Advice = null);

/// <summary>調べられなかった項目。</summary>
public sealed record Unchecked(string Id, string Title, string WhyItMatters);

public sealed record ConcernReport(bool Enable, IReadOnlyList<Concern> Concerns, IReadOnlyList<Unchecked> NotChecked)
{
    /// <summary>当てはまる懸念も、調べ残しもなければ、確認なしで進める。</summary>
    public bool NeedsConfirmation => Concerns.Count > 0 || NotChecked.Count > 0;
}
