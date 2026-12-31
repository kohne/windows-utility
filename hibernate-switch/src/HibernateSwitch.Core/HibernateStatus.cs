namespace HibernateSwitch.Core;

public enum HibernateState
{
    /// <summary>有効。休止状態を使える。</summary>
    On,
    /// <summary>有効だが、ファイルが縮小版なので使えるのは高速スタートアップだけ。</summary>
    OnFastStartupOnly,
    /// <summary>設定は有効（ファイルがある）だが、今の構成では休止状態に入れない。</summary>
    OnButUnavailable,
    /// <summary>無効。この PC では有効にできる。</summary>
    Off,
    /// <summary>この PC の今の構成では使えない。</summary>
    Unsupported,
    /// <summary>読み取れなかった。</summary>
    Unknown,
}

public sealed record HibernateStatus(HibernateState State)
{
    /// <summary>設定が有効か（スイッチの位置）。</summary>
    public bool IsOn => State is HibernateState.On or HibernateState.OnFastStartupOnly or HibernateState.OnButUnavailable;

    /// <summary>有効なら常に無効へ戻せる。有効にできるのは、対応している PC だけ。</summary>
    public bool CanToggle => IsOn || State == HibernateState.Off;

    public static HibernateStatus From(Probe<PowerCapabilities> capabilities)
    {
        if (!capabilities.Ok)
        {
            return new(HibernateState.Unknown);
        }

        var c = capabilities.Value;
        if (c.HiberFilePresent)
        {
            // 縮小版のときは SystemS4 がどちらでも「高速スタートアップ専用」と表示する。
            if (c.HiberFileType == HiberFileType.Reduced)
            {
                return new(HibernateState.OnFastStartupOnly);
            }

            return new(c.SystemS4 ? HibernateState.On : HibernateState.OnButUnavailable);
        }

        return new(c.SystemS4 ? HibernateState.Off : HibernateState.Unsupported);
    }
}
