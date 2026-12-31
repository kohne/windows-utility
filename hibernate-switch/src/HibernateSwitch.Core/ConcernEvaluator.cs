namespace HibernateSwitch.Core;

/// <summary>読み取った事実から、この PC に当てはまる懸念だけを選ぶ。</summary>
public static class ConcernEvaluator
{
    private const uint ActionHibernate = 2;
    private const long GiB = 1L << 30;

    /// <summary>作成後にこれだけ残らなければ「空きが少なくなる」と知らせる（このツールの既定値）。</summary>
    public const long ComfortableFreeBytes = 10 * GiB;

    /// <summary>Microsoft が完全版ファイルを勧めていない、ディスク容量の境目。</summary>
    public const long SmallDriveBytes = 32 * GiB;

    public static ConcernReport Evaluate(HibernateFacts facts, bool enable)
    {
        var list = new Collector();
        if (enable)
        {
            ForEnable(facts, list);
        }
        else
        {
            ForDisable(facts, list);
        }

        return new ConcernReport(
            enable,
            list.Concerns.OrderByDescending(c => c.Severity).ToList(),
            list.NotChecked);
    }

    /// <summary>有効にしたときのファイルの大きさの見積もり。メモリ量を読めなければ null。</summary>
    public static long? EstimateHiberFileBytes(HibernateFacts facts)
    {
        if (!facts.PhysicalMemoryBytes.Ok)
        {
            return null;
        }

        var percent = facts.HiberFileSizePercent.ValueOr(null) is { } p and > 0 and <= 100
            ? p
            : facts.ReducedTypeConfigured ? 20 : 40;
        return (long)(facts.PhysicalMemoryBytes.Value / 100.0 * percent);
    }

    private static void ForDisable(HibernateFacts facts, Collector list)
    {
        var caps = facts.Capabilities.Value;

        // すでに休止状態に入れない構成なら、休止状態そのものを失う懸念は当てはまらない。
        if (HibernateStatus.From(facts.Capabilities).State == HibernateState.On)
        {
            CheckBatteryActions(facts, caps, list);
            CheckHybridSleep(facts, caps, list);
            CheckButtons(facts, caps, list);
            CheckIdleTimeout(facts, caps, list);

            if (caps is { ModernStandby: true, BatteriesPresent: true })
            {
                list.Add(new("modern-standby", Severity.Caution,
                    "スリープ中の電池切れを防ぐ仕組みが働かなくなります",
                    "この PC はモダン スタンバイ対応で、スリープ中に電池を使いすぎると自動で休止状態に切り替わります。無効にすると切り替わらず、スリープのまま電池を使い切ることがあります。",
                    "持ち歩くときや長く使わないときは、シャットダウンしてください。"));
            }
        }

        if (!facts.FastStartupPolicy.Ok)
        {
            list.AddUnchecked("policy-fast-startup", "高速スタートアップを必須にするポリシーの有無",
                "会社の設定で必須になっている場合、無効にすると設定とぶつかります。");
        }
        else if (facts.FastStartupPolicy.Value == 1)
        {
            list.Add(new("policy-fast-startup", Severity.Important,
                "ポリシーで高速スタートアップが必須になっています",
                "高速スタートアップを必ず使わせるグループ ポリシー（HiberbootEnabled）が有効で、これには休止状態が有効であることが必要です。無効にすると、管理者の決めた設定に反します。",
                "会社や学校の PC なら、先に管理者へ確認してください。"));
        }

        var fast = facts.FastStartupEnabled;
        if (!fast.Ok)
        {
            list.AddUnchecked("fast-startup", "高速スタートアップの設定",
                "使っている場合、無効にするとシャットダウン後の起動が遅くなることがあります。");
        }
        else if (fast.Value)
        {
            list.Add(new("fast-startup", Severity.Caution,
                "高速スタートアップが使えなくなります",
                "高速スタートアップは休止状態のファイルを使うため、一緒に止まります。シャットダウン後の起動が今より遅くなることがあります。"));
        }
    }

    private static void CheckBatteryActions(HibernateFacts facts, PowerCapabilities caps, Collector list)
    {
        if (!caps.BatteriesPresent)
        {
            return;
        }

        var critical = facts.CriticalBatteryAction.Dc;
        var low = facts.LowBatteryAction.Dc;
        if (!critical.Ok || !low.Ok)
        {
            list.AddUnchecked("battery-action", "バッテリー残量が少なくなったときの動作",
                "休止状態になっている場合、無効にすると保存していない作業を失うおそれがあります。");
        }

        var hits = new List<string>();
        if (critical is { Ok: true, Value: ActionHibernate })
        {
            hits.Add("残量がほとんどなくなったとき");
        }

        if (low is { Ok: true, Value: ActionHibernate })
        {
            hits.Add("残量が少なくなったとき");
        }

        if (hits.Count > 0)
        {
            list.Add(new("battery-action", Severity.Important,
                "電池切れの前に作業を自動で保存できなくなります",
                $"バッテリーの{string.Join("と、", hits)}の動作が「休止状態」になっています。無効にすると休止状態に入れず、保存していない作業を失うおそれがあります。",
                "先に電源プランの詳細設定で、この動作を「シャットダウン」などに変えておくと安心です。"));
        }
    }

    private static void CheckHybridSleep(HibernateFacts facts, PowerCapabilities caps, Collector list)
    {
        if (!caps.FastSystemS4)
        {
            return;
        }

        var (hit, unknown) = Match(facts.HybridSleep, caps, v => v != 0);
        if (hit.Count > 0)
        {
            list.Add(new("hybrid-sleep", Severity.Important,
                "スリープ中の停電で作業を失うおそれがあります",
                $"ハイブリッド スリープが有効です（{string.Join("・", hit)}）。無効にするとこれも使えなくなり、スリープ中に電源が切れると、保存していない作業は戻りません。",
                "スリープの前に作業を保存してください。"));
        }
        else if (unknown)
        {
            list.AddUnchecked("hybrid-sleep", "ハイブリッド スリープの設定",
                "使っている場合、無効にするとスリープ中の停電で作業を失うおそれがあります。");
        }
    }

    private static void CheckButtons(HibernateFacts facts, PowerCapabilities caps, Collector list)
    {
        var hits = new List<string>();
        var unknown = new List<string>();

        void Check(bool present, string name, PlanValue value)
        {
            if (!present)
            {
                return;
            }

            var (hit, failed) = Match(value, caps, v => v == ActionHibernate);
            if (hit.Count > 0)
            {
                hits.Add($"{name}（{string.Join("・", hit)}）");
            }

            if (failed)
            {
                unknown.Add(name);
            }
        }

        Check(caps.LidPresent, "カバーを閉じたとき", facts.LidAction);
        Check(caps.PowerButtonPresent, "電源ボタンを押したとき", facts.PowerButtonAction);
        Check(caps.SleepButtonPresent, "スリープ ボタンを押したとき", facts.SleepButtonAction);

        if (hits.Count > 0)
        {
            list.Add(new("button-action", Severity.Caution,
                "休止状態に割り当てた操作が効かなくなります",
                $"次の動作が「休止状態」になっています：{string.Join("、", hits)}。無効にすると、この操作で休止状態に入れません。",
                "コントロール パネルの「電源オプション」で、別の動作を選び直してください。"));
        }

        if (unknown.Count > 0)
        {
            list.AddUnchecked("button-action", $"{string.Join("、", unknown)}の動作",
                "休止状態に割り当てている場合、無効にするとその操作が効かなくなります。");
        }
    }

    private static void CheckIdleTimeout(HibernateFacts facts, PowerCapabilities caps, Collector list)
    {
        // 0 は「なし」。モダン スタンバイ機では別の仕組みに任せる意味で、そちらは別の項目で知らせる。
        var parts = new List<string>();
        var unknown = false;
        foreach (var (name, probe) in Sources(facts.HibernateIdleSeconds, caps))
        {
            if (!probe.Ok)
            {
                unknown = true;
            }
            else if (probe.Value is not (0 or uint.MaxValue))
            {
                parts.Add($"{name}：{FormatDuration(probe.Value)}");
            }
        }

        if (parts.Count > 0)
        {
            var battery = caps.BatteriesPresent ? "スリープのままになり、電池が減り続けることがあります。" : "スリープのままになります。";
            list.Add(new("idle-timeout", Severity.Caution,
                "一定時間後に休止状態へ入る設定が働かなくなります",
                $"使わない時間が続くと休止状態に入る設定があります（{string.Join("、", parts)}）。無効にすると、{battery}"));
        }

        if (unknown)
        {
            list.AddUnchecked("idle-timeout", "一定時間後に休止状態へ入る設定",
                "設定している場合、無効にすると働かなくなります。");
        }
    }

    private static void ForEnable(HibernateFacts facts, Collector list)
    {
        if (!facts.MdmAllowHibernate.Ok)
        {
            list.AddUnchecked("policy-hibernate", "休止状態を禁止する管理設定の有無",
                "会社の設定で禁止されている場合、有効にしても使えません。");
        }
        else if (facts.MdmAllowHibernate.Value == 0)
        {
            list.Add(new("policy-hibernate", Severity.Important,
                "会社や学校の管理設定で休止状態が禁止されています",
                "管理設定（AllowHibernate）が「使わせない」になっています。有効にしても使えないか、管理者の決めた設定に反します。",
                "先に管理者へ確認してください。"));
        }

        CheckDiskSpace(facts, list);
        CheckOtherSystems(facts, list);

        if (facts.ReducedTypeConfigured)
        {
            list.Add(new("reduced-type", Severity.Caution,
                "有効にしても、使えるのは高速スタートアップだけの見込みです",
                "ファイルの種類が「縮小版」に設定されています。縮小版では休止状態そのものは使えません。",
                "休止状態を使うには、有効にしたあと、管理者のコマンド プロンプトで powercfg /h /type full を実行してください。"));
        }
    }

    private static void CheckDiskSpace(HibernateFacts facts, Collector list)
    {
        var need = EstimateHiberFileBytes(facts);
        if (need is null || !facts.SystemDriveFreeBytes.Ok)
        {
            list.AddUnchecked("disk-space", "システム ドライブの空き容量",
                "休止状態のファイル（標準でメモリの約 40%）を作るため、空きが足りないと失敗します。");
            return;
        }

        var free = facts.SystemDriveFreeBytes.Value;
        var numbers = $"休止状態のファイルに約 {FormatBytes(need.Value)} 必要な見込みで、システム ドライブの空きは {FormatBytes(free)} です。";
        if (free < need)
        {
            list.Add(new("disk-space", Severity.Important,
                "システム ドライブの空き容量が足りない見込みです",
                numbers + "このままでは有効にできないか、空きがなくなって Windows の動作に影響します。",
                "先に空き容量を増やしてください。"));
        }
        else if (free - need < ComfortableFreeBytes)
        {
            list.Add(new("disk-space", Severity.Caution,
                "システム ドライブの空き容量が少なくなります",
                numbers + $"有効にすると、残りは約 {FormatBytes(free - need.Value)} になります。"));
        }
        else if (!facts.ReducedTypeConfigured
                 && facts.SystemDriveTotalBytes is { Ok: true } total && total.Value < SmallDriveBytes)
        {
            list.Add(new("disk-space", Severity.Caution,
                "容量の小さいシステム ドライブです",
                $"システム ドライブの容量は {FormatBytes(total.Value)} です。Microsoft は、32 GB 未満のディスクで標準（完全版）のファイルを使うことを勧めていません。"));
        }
    }

    private static void CheckOtherSystems(HibernateFacts facts, Collector list)
    {
        if (!facts.OtherSystems.Ok)
        {
            list.AddUnchecked("dual-boot", "別の OS が入っているか",
                "Linux などと切り替えて使っている場合、休止中に別の OS から同じドライブへ書き込むと、データが壊れるおそれがあります。");
            return;
        }

        var others = facts.OtherSystems.Value;
        if (!others.Any)
        {
            return;
        }

        var names = new List<string>();
        if (others.Linux)
        {
            names.Add("Linux のパーティション");
        }

        if (others.WindowsDrives.Count > 0)
        {
            names.Add($"別の Windows（{string.Join("、", others.WindowsDrives)}）");
        }

        var fast = facts.FastStartupEnabled is { Ok: true, Value: true }
            ? "高速スタートアップの設定も有効なので、ふつうにシャットダウンしたあとも同じ注意が要ります。"
            : "";
        list.Add(new("dual-boot", Severity.Important,
            "別の OS と切り替えて使うと、データが壊れるおそれがあります",
            $"この PC で {string.Join("と、", names)}が見つかりました。Windows の休止中に別の OS から Windows のドライブへ書き込むと、ファイルが壊れるおそれがあります。{fast}",
            "別の OS を起動する前は、休止状態ではなく「再起動」を使ってください。"));
    }

    /// <summary>バッテリーのない PC では、バッテリー使用時の値を見ない。</summary>
    private static IEnumerable<(string Name, Probe<uint> Value)> Sources(PlanValue value, PowerCapabilities caps)
    {
        if (!caps.BatteriesPresent)
        {
            yield return ("電源接続時", value.Ac);
            yield break;
        }

        yield return ("バッテリー使用時", value.Dc);
        yield return ("電源接続時", value.Ac);
    }

    private static (List<string> Hit, bool Unknown) Match(PlanValue value, PowerCapabilities caps, Func<uint, bool> predicate)
    {
        var hit = new List<string>();
        var unknown = false;
        foreach (var (name, probe) in Sources(value, caps))
        {
            if (!probe.Ok)
            {
                unknown = true;
            }
            else if (predicate(probe.Value))
            {
                hit.Add(name);
            }
        }

        return (hit, unknown);
    }

    public static string FormatBytes(long bytes)
    {
        var gb = bytes / (double)GiB;
        return gb >= 1 ? $"{gb:0.0} GB" : $"{bytes / (double)(1 << 20):0} MB";
    }

    public static string FormatDuration(uint seconds)
    {
        var minutes = (seconds + 59) / 60;
        var (h, m) = (minutes / 60, minutes % 60);
        return h == 0 ? $"{m} 分後" : m == 0 ? $"{h} 時間後" : $"{h} 時間 {m} 分後";
    }

    private sealed class Collector
    {
        public List<Concern> Concerns { get; } = new();
        public List<Unchecked> NotChecked { get; } = new();
        public void Add(Concern concern) => Concerns.Add(concern);
        public void AddUnchecked(string id, string title, string why) => NotChecked.Add(new(id, title, why));
    }
}
