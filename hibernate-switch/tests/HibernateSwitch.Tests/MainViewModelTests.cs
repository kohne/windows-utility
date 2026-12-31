using HibernateSwitch.Core;
using static HibernateSwitch.Tests.Sample;

namespace HibernateSwitch.Tests;

public class MainViewModelTests
{
    /// <summary>設定を 1 つだけ持つ偽の PC。</summary>
    private sealed class FakePc : IHibernateProbe, IHibernateApplier, IConfirmation
    {
        public HibernateFacts Facts { get; set; } = Sample.Facts(Laptop(true));
        public Func<bool, ApplyResult>? OnApply { get; set; }
        public bool Answer { get; set; } = true;
        public Action? OnConfirm { get; set; }
        public string? Report { get; set; }
        public int Applied { get; private set; }
        public List<ConcernReport> Asked { get; } = new();

        public HibernateFacts Read() => Facts;
        public string? ReadPowercfgReport() => Report;

        public ApplyResult Apply(bool enable)
        {
            Applied++;
            if (OnApply is not null)
            {
                return OnApply(enable);
            }

            Set(enable);
            return new(ApplyOutcome.Completed);
        }

        public bool Confirm(ConcernReport report)
        {
            Asked.Add(report);
            OnConfirm?.Invoke();
            return Answer;
        }

        public void Set(bool on, bool s4 = true) => Facts = Facts with
        {
            Capabilities = Probe.Of(Facts.Capabilities.ValueOr(Laptop(on)) with { HiberFilePresent = on, SystemS4 = s4 }),
        };
    }

    private static async Task<(MainViewModel Vm, FakePc Pc)> Start(Action<FakePc>? setup = null)
    {
        var pc = new FakePc();
        setup?.Invoke(pc);
        var vm = new MainViewModel(pc, pc, pc, _ => Task.CompletedTask);
        await vm.RefreshAsync();
        return (vm, pc);
    }

    private static void WithConcern(FakePc pc) => pc.Facts = pc.Facts with { CriticalBatteryAction = PlanValue.Of(2, 2) };

    [Fact]
    public async Task 読み込む前は操作できない()
    {
        var pc = new FakePc();
        var vm = new MainViewModel(pc, pc, pc);
        Assert.False(vm.CanToggle);
        await vm.ToggleAsync();
        Assert.Equal(0, pc.Applied);
    }

    [Fact]
    public async Task 懸念がなければ確認なしで切り替える()
    {
        var (vm, pc) = await Start();
        await vm.ToggleAsync();
        Assert.Empty(pc.Asked);
        Assert.False(vm.IsOn);
        Assert.Equal((MessageKind.Success, "無効にしました。"), (vm.MessageKind, vm.Message));
        await vm.ToggleAsync();
        Assert.True(vm.IsOn);
        Assert.Equal("有効にしました。", vm.Message);
    }

    [Fact]
    public async Task 警告で取りやめたら何も変えない()
    {
        var (vm, pc) = await Start(p => { WithConcern(p); p.Answer = false; });
        await vm.ToggleAsync();
        Assert.Single(pc.Asked);
        Assert.Equal(0, pc.Applied);
        Assert.True(vm.IsOn);
        Assert.False(vm.IsBusy);
        Assert.True(vm.CanToggle);
        Assert.Contains("取りやめました", vm.Message);
    }

    [Fact]
    public async Task 警告で進めたら変える()
    {
        var (vm, pc) = await Start(WithConcern);
        await vm.ToggleAsync();
        Assert.False(Assert.Single(pc.Asked).Enable);
        Assert.Equal(1, pc.Applied);
        Assert.False(vm.IsOn);
    }

    [Fact]
    public async Task 調べ残しだけでも確認する()
    {
        var (vm, pc) = await Start(p => p.Facts = p.Facts with { FastStartupLocal = Probe<int?>.Fail("x") });
        await vm.ToggleAsync();
        Assert.Empty(Assert.Single(pc.Asked).Concerns);
    }

    [Fact]
    public async Task Uac_を断ったら表示は元のまま()
    {
        var (vm, _) = await Start(p => p.OnApply = _ => new(ApplyOutcome.ElevationDeclined));
        await vm.ToggleAsync();
        Assert.True(vm.IsOn);
        Assert.Equal(MessageKind.Info, vm.MessageKind);
        Assert.Contains("許可が得られなかった", vm.Message);
    }

    [Fact]
    public async Task 有効にできなければ理由つきで失敗を示し表示は無効のまま()
    {
        var (vm, _) = await Start(p =>
        {
            p.Set(false);
            p.Report = "    休止状態\n        休止状態は有効になっていません。\n";
            p.OnApply = _ => new(ApplyOutcome.Failed, "powercfg の終了コード：1");
        });
        await vm.ToggleAsync();
        Assert.False(vm.IsOn);
        Assert.Equal(MessageKind.Error, vm.MessageKind);
        Assert.Contains("終了コード：1", vm.Message);
        Assert.Contains("休止状態は有効になっていません。", vm.Message);
    }

    [Fact]
    public async Task 成功と返っても設定が変わっていなければ成功にしない()
    {
        var (vm, _) = await Start(p => p.OnApply = _ => new(ApplyOutcome.Completed));
        await vm.ToggleAsync();
        Assert.True(vm.IsOn);
        Assert.Equal(MessageKind.Error, vm.MessageKind);
    }

    [Fact]
    public async Task 反映が少し遅れても待って読み直す()
    {
        var pc = new FakePc { OnApply = _ => new(ApplyOutcome.Completed) };
        var waits = 0;
        var vm = new MainViewModel(pc, pc, pc, _ =>
        {
            if (++waits == 3)
            {
                pc.Set(false);
            }

            return Task.CompletedTask;
        });
        await vm.RefreshAsync();
        await vm.ToggleAsync();
        Assert.Equal(3, waits);
        Assert.Equal(MessageKind.Success, vm.MessageKind);
    }

    [Fact]
    public async Task 失敗と返っても実際に変わっていれば実際の設定に合わせる()
    {
        var (vm, _) = await Start(p => p.OnApply = e => { p.Set(e); return new(ApplyOutcome.Failed, "x"); });
        await vm.ToggleAsync();
        Assert.False(vm.IsOn);
        Assert.Equal(MessageKind.Success, vm.MessageKind);
    }

    [Fact]
    public async Task 変更中に例外が出ても操作できる状態に戻る()
    {
        var (vm, _) = await Start(p => p.OnApply = _ => throw new IOException("壊れた"));
        await vm.ToggleAsync();
        Assert.True(vm.IsOn);
        Assert.True(vm.CanToggle);
        Assert.Contains("壊れた", vm.Message);
    }

    [Fact]
    public async Task ほかで変わっていたら変更せず表示だけ直す()
    {
        var (vm, pc) = await Start();
        pc.Set(false);
        await vm.ToggleAsync();
        Assert.Equal(0, pc.Applied);
        Assert.False(vm.IsOn);
        Assert.Contains("もう一度", vm.Message);
    }

    [Fact]
    public async Task 作業中の二重の操作は受け付けない()
    {
        var (vm, pc) = await Start(WithConcern);
        pc.OnConfirm = () =>
        {
            Assert.False(vm.CanToggle);
            vm.ToggleAsync().GetAwaiter().GetResult();
            vm.RefreshAsync(automatic: true).GetAwaiter().GetResult();
        };
        await vm.ToggleAsync();
        Assert.Single(pc.Asked);
        Assert.Equal(1, pc.Applied);
    }

    [Fact]
    public async Task 非対応の_PC_では理由を出して操作させない()
    {
        var (vm, pc) = await Start(p => { p.Set(false, s4: false); p.Report = "    Hibernate\n        Firmware.\n"; });
        Assert.Equal("この PC では使えません", vm.StatusTitle);
        Assert.Equal("Firmware.", vm.Reason);
        await vm.ToggleAsync();
        Assert.Equal(0, pc.Applied);
    }

    [Fact]
    public async Task 自動の読み直しは結果の表示を消さず_設定が変われば消す()
    {
        var (vm, pc) = await Start();
        await vm.ToggleAsync();
        await vm.RefreshAsync(automatic: true);
        Assert.True(vm.HasMessage);
        pc.Set(true);
        await vm.RefreshAsync(automatic: true);
        Assert.True(vm.IsOn);
        Assert.False(vm.HasMessage);
    }
}
