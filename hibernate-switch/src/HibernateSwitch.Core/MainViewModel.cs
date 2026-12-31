using System.ComponentModel;

namespace HibernateSwitch.Core;

public enum MessageKind
{
    None,
    Info,
    Success,
    Error,
}

/// <summary>
/// 画面の状態と切り替えの流れ。スイッチの位置は必ず <see cref="Status"/>（読み取った設定）から決め、
/// 操作しただけでは動かさない。
/// </summary>
public sealed class MainViewModel : INotifyPropertyChanged
{
    private readonly IHibernateProbe _probe;
    private readonly IHibernateApplier _applier;
    private readonly IConfirmation _confirmation;
    private readonly Func<TimeSpan, Task> _delay;

    private HibernateStatus _status = new(HibernateState.Unknown);
    private HibernateFacts? _facts;
    private bool _isBusy;
    private bool _loaded;
    private string _busyText = "";
    private string? _reason;
    private string? _message;
    private MessageKind _messageKind;

    public MainViewModel(
        IHibernateProbe probe,
        IHibernateApplier applier,
        IConfirmation confirmation,
        Func<TimeSpan, Task>? delay = null)
    {
        _probe = probe;
        _applier = applier;
        _confirmation = confirmation;
        _delay = delay ?? Task.Delay;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public HibernateStatus Status => _status;
    public bool IsOn => _status.IsOn;
    public bool IsBusy => _isBusy;
    public string BusyText => _busyText;
    public bool CanToggle => _loaded && !_isBusy && _status.CanToggle;
    public bool CanRefresh => !_isBusy;

    public string StatusTitle => !_loaded ? "確認しています" : _status.State switch
    {
        HibernateState.On => "有効",
        HibernateState.OnFastStartupOnly => "有効（高速スタートアップ専用）",
        HibernateState.OnButUnavailable => "有効（今は使えません）",
        HibernateState.Off => "無効",
        HibernateState.Unsupported => "この PC では使えません",
        _ => "確認できません",
    };

    public string StatusDetail => !_loaded ? "" : _status.State switch
    {
        HibernateState.On => "休止状態を使えます。",
        HibernateState.OnFastStartupOnly => "ファイルが縮小版のため、使えるのは高速スタートアップだけです。",
        HibernateState.OnButUnavailable => "設定は有効ですが、今の構成では休止状態に入れません。",
        HibernateState.Off => "この PC は対応しています。スイッチで有効にできます。",
        HibernateState.Unsupported => "機種やファームウェア、仮想化機能などの構成が休止状態に対応していないため、切り替えられません。",
        _ => "Windows から電源の情報を読み取れませんでした。「再読み込み」を試してください。",
    };

    /// <summary>powercfg /a が示す理由。使えないときだけ出す。</summary>
    public string? Reason => _reason;
    public bool HasReason => !string.IsNullOrEmpty(_reason);

    public string HiberFileText => _facts?.HiberFileBytes switch
    {
        null => "",
        { Ok: false } => "確認できません",
        { Value: { } size } => ConcernEvaluator.FormatBytes(size),
        _ => "なし",
    };

    public string FreeSpaceText => _facts?.SystemDriveFreeBytes switch
    {
        null => "",
        { Ok: false } => "確認できません",
        { Value: var free } => ConcernEvaluator.FormatBytes(free),
    };

    public string FastStartupText => _facts?.FastStartupEnabled switch
    {
        null => "",
        { Ok: false } => "確認できません",
        { Value: false } => "オフ",
        _ => _status.IsOn ? "オン" : "オン（休止状態が無効なので働きません）",
    };

    public string? Message => _message;
    public MessageKind MessageKind => _messageKind;
    public bool HasMessage => !string.IsNullOrEmpty(_message);

    /// <summary>設定を読み直す。ウィンドウに戻ったときの自動の読み直しでは、直前の結果を消さない。</summary>
    public async Task RefreshAsync(bool automatic = false)
    {
        if (_isBusy)
        {
            return;
        }

        var before = _status;
        SetBusy(true, "設定を確認しています…");
        try
        {
            await ReadAsync();
            if (!automatic || _status != before)
            {
                SetMessage(MessageKind.None, null);
            }
        }
        finally
        {
            SetBusy(false);
        }
    }

    /// <summary>スイッチが操作されたとき。確認 → 変更 → 読み直しの順に進める。</summary>
    public async Task ToggleAsync()
    {
        if (!CanToggle)
        {
            return;
        }

        var shown = _status;
        var enable = !shown.IsOn;
        var name = enable ? "有効" : "無効";

        SetMessage(MessageKind.None, null);
        SetBusy(true, "切り替えの影響を調べています…");
        try
        {
            var facts = await ReadAsync();
            if (_status != shown)
            {
                SetMessage(MessageKind.Info, "設定がほかの操作で変わっていたため、表示を更新しました。切り替えるときは、もう一度操作してください。");
                return;
            }

            var report = ConcernEvaluator.Evaluate(facts, enable);
            if (report.NeedsConfirmation && !_confirmation.Confirm(report))
            {
                await ReadAsync();
                SetMessage(MessageKind.Info, "変更を取りやめました。設定は変わっていません。");
                return;
            }

            SetBusy(true, $"{name}にしています…");
            var result = await Task.Run(() => _applier.Apply(enable));

            await ReadAsync();
            // powercfg が終わってから反映されるまでの短い遅れを待つ。
            for (var i = 0; i < 10 && result.Outcome == ApplyOutcome.Completed && _status.IsOn != enable; i++)
            {
                await _delay(TimeSpan.FromMilliseconds(300));
                await ReadAsync();
            }

            await ReportResultAsync(result, enable, name);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            await ReadAsync();
            SetMessage(MessageKind.Error, $"処理の途中でエラーが起きました。現在の設定は「{StatusTitle}」です。{Environment.NewLine}{ex.Message}");
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async Task ReportResultAsync(ApplyResult result, bool enable, string name)
    {
        // 結果は戻り値ではなく、読み直した設定で決める。
        if (_status.State != HibernateState.Unknown && _status.IsOn == enable)
        {
            SetMessage(MessageKind.Success, _status.State switch
            {
                HibernateState.OnFastStartupOnly => "有効にしました。ただし、ファイルが縮小版のため、使えるのは高速スタートアップだけです。",
                HibernateState.OnButUnavailable => "有効にしましたが、今の構成では休止状態に入れません。",
                _ => $"{name}にしました。",
            });
            return;
        }

        if (result.Outcome == ApplyOutcome.ElevationDeclined)
        {
            SetMessage(MessageKind.Info, "管理者の許可が得られなかったため、変更していません。");
            return;
        }

        if (_status.State == HibernateState.Unknown)
        {
            SetMessage(MessageKind.Error, "変更後の設定を読み取れませんでした。「再読み込み」で確認してください。" + Suffix(result.Detail));
            return;
        }

        var text = result.Outcome == ApplyOutcome.Completed
            ? $"変更の操作は終わりましたが、設定が{name}に変わりませんでした。会社の設定などで戻された可能性があります。"
            : $"{name}にできませんでした。設定は変わっていません。" + Suffix(result.Detail);
        var reason = await Task.Run(() => PowercfgReport.FindReason(_probe.ReadPowercfgReport()));
        SetMessage(MessageKind.Error, text + (enable && reason is not null ? Suffix("Windows の説明：" + reason) : ""));
    }

    private static string Suffix(string? detail) =>
        string.IsNullOrWhiteSpace(detail) ? "" : Environment.NewLine + detail.Trim();

    private async Task<HibernateFacts> ReadAsync()
    {
        var (facts, reason) = await Task.Run(() =>
        {
            var f = _probe.Read();
            var state = HibernateStatus.From(f.Capabilities).State;
            var r = state is HibernateState.Unsupported or HibernateState.OnButUnavailable
                ? PowercfgReport.FindReason(_probe.ReadPowercfgReport())
                : null;
            return (f, r);
        });

        _facts = facts;
        _status = HibernateStatus.From(facts.Capabilities);
        _reason = reason;
        _loaded = true;
        RaiseAll();
        return facts;
    }

    private void SetBusy(bool busy, string text = "")
    {
        _isBusy = busy;
        _busyText = text;
        RaiseAll();
    }

    private void SetMessage(MessageKind kind, string? text)
    {
        _messageKind = kind;
        _message = text;
        RaiseAll();
    }

    private void RaiseAll() =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
}
