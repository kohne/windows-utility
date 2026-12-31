namespace HibernateSwitch.Core;

/// <summary>PC の状態を読む。管理者権限は使わない。</summary>
public interface IHibernateProbe
{
    HibernateFacts Read();

    /// <summary>powercfg /a の出力。取れなければ null。</summary>
    string? ReadPowercfgReport();
}

public enum ApplyOutcome
{
    /// <summary>powercfg が成功を返した。</summary>
    Completed,
    /// <summary>UAC の画面で断られた。</summary>
    ElevationDeclined,
    Failed,
}

public sealed record ApplyResult(ApplyOutcome Outcome, string? Detail = null);

/// <summary>設定を変える。ここだけ管理者権限を使う。</summary>
public interface IHibernateApplier
{
    ApplyResult Apply(bool enable);
}

public interface IConfirmation
{
    /// <summary>懸念を見せ、進めてよければ true。閉じただけなら false。</summary>
    bool Confirm(ConcernReport report);
}
