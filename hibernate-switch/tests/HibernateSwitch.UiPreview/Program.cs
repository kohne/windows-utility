using System.IO;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using HibernateSwitch;
using HibernateSwitch.Core;
using HibernateSwitch.Tests;

// 開発用。偽の PC で本物の画面を動かし、画像と確認結果を残す。実際の設定には触れない。
internal static class Program
{
    private static string _out = "";
    private static int _failures;

    [STAThread]
    private static int Main(string[] args)
    {
        _out = args.Length > 0 ? args[0] : "preview";
        Directory.CreateDirectory(_out);
        var app = new Application
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown,
            Resources = new ResourceDictionary { Source = new Uri("/HibernateSwitch;component/Theme.xaml", UriKind.Relative) },
        };
        app.Dispatcher.InvokeAsync(async () =>
        {
            try
            {
                await RunAsync();
            }
            catch (Exception ex)
            {
                Console.WriteLine("ERROR " + ex);
                _failures++;
            }

            app.Shutdown(_failures);
        });
        return app.Run();
    }

    private static async Task RunAsync()
    {
        var laptop = Sample.Facts(Sample.Laptop(true) with { FastSystemS4 = true }) with
        {
            CriticalBatteryAction = PlanValue.Of(2, 2),
            LidAction = PlanValue.Of(1, 2),
            HybridSleep = PlanValue.Of(1, 1),
            HibernateIdleSeconds = PlanValue.Of(0, 10800),
            FastStartupLocal = Probe.Of<int?>(1),
        };

        // 警告を出して取りやめる。スイッチの位置と実際の設定が変わらないこと。
        var pc = new FakePc(laptop);
        var window = Show(pc);
        await Settle();
        Save(window, "01_main_on");
        Check("起動時は有効", Switch(window).IsChecked == true && pc.On);
        var dialog = await ToggleAndFindDialog(window);
        Save(dialog, "02_warning_disable");
        Check("警告中もスイッチは有効のまま", Switch(window).IsChecked == true);
        Check("既定のボタンは変更しない", ((Button)dialog.FindName("Cancel")).IsDefault);
        Click((Button)dialog.FindName("Cancel"));
        await Settle();
        Save(window, "03_cancelled");
        Check("取りやめ後も有効のまま", Switch(window).IsChecked == true && pc.On && pc.Applied == 0);

        // UAC を断る。
        pc.Decline = true;
        dialog = await ToggleAndFindDialog(window);
        Click((Button)dialog.FindName("Proceed"));
        await Settle();
        Save(window, "04_uac_declined");
        Check("UAC を断っても有効のまま", Switch(window).IsChecked == true && pc.On && pc.Applied == 1);

        // 進める。
        pc.Decline = false;
        dialog = await ToggleAndFindDialog(window);
        Click((Button)dialog.FindName("Proceed"));
        await Settle();
        Save(window, "05_disabled");
        Check("進めると無効になる", Switch(window).IsChecked == false && !pc.On);
        window.Close();

        // 有効にする側の警告と、調べられなかった項目。
        pc = new FakePc(Sample.Facts(Sample.Desktop(false)) with
        {
            SystemDriveFreeBytes = Probe.Of(5 * Sample.GiB),
            OtherSystems = Probe.Of(new OtherSystems(true, [])),
            MdmAllowHibernate = Probe<int?>.Fail("x"),
        });
        window = Show(pc);
        await Settle();
        dialog = await ToggleAndFindDialog(window);
        Save(dialog, "06_warning_enable");
        dialog.Close();
        await Settle();
        Check("閉じるだけでも取りやめになる", Switch(window).IsChecked == false && pc.Applied == 0);
        window.Close();

        // 非対応。
        pc = new FakePc(Sample.Facts(Sample.Desktop(false) with { SystemS4 = false }))
        {
            Report = "    休止状態\n        システム ファームウェアは休止状態をサポートしていません。\n",
        };
        window = Show(pc);
        await Settle();
        Save(window, "07_unsupported");
        Check("非対応ではスイッチを押せない", !Switch(window).IsEnabled);
        window.Close();
    }

    private static MainWindow Show(FakePc pc)
    {
        var window = new MainWindow(pc, pc);
        window.Show();
        window.Activate();
        // 環境によって Activated が届かないことがあるため、読み込みを自分でも始める。
        _ = ((MainViewModel)window.DataContext).RefreshAsync(automatic: true);
        return window;
    }

    private static async Task<ConfirmWindow> ToggleAndFindDialog(MainWindow window)
    {
        // 読み上げソフトと同じ経路（UI オートメーション）で操作する。
        var peer = UIElementAutomationPeer.CreatePeerForElement(Switch(window));
        ((IToggleProvider)peer.GetPattern(PatternInterface.Toggle)).Toggle();
        for (var i = 0; i < 50; i++)
        {
            await Task.Delay(100);
            if (Application.Current.Windows.OfType<ConfirmWindow>().FirstOrDefault(w => w.IsLoaded) is { } dialog)
            {
                await Settle();
                return dialog;
            }
        }

        throw new TimeoutException("警告ダイアログが出ませんでした。");
    }

    private static StateSwitch Switch(MainWindow window) => (StateSwitch)window.FindName("Switch");

    private static void Click(Button button) =>
        ((IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)).Invoke();

    private static async Task Settle()
    {
        await Task.Delay(500);
        await Application.Current.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
    }

    private static void Check(string name, bool ok)
    {
        Console.WriteLine((ok ? "PASS " : "FAIL ") + name);
        _failures += ok ? 0 : 1;
    }

    private static void Save(Window window, string name)
    {
        var root = (FrameworkElement)window.Content;
        var size = new Size(root.ActualWidth + 40, root.ActualHeight + 40);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(window.Background, null, new Rect(size));
            dc.DrawRectangle(new VisualBrush(root) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top }, null,
                new Rect(20, 20, root.ActualWidth, root.ActualHeight));
        }

        var bitmap = new RenderTargetBitmap((int)(size.Width * 1.5), (int)(size.Height * 1.5), 144, 144, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder { Frames = { BitmapFrame.Create(bitmap) } };
        using var file = File.Create(Path.Combine(_out, name + ".png"));
        encoder.Save(file);
    }

    private sealed class FakePc(HibernateFacts facts) : IHibernateProbe, IHibernateApplier
    {
        private HibernateFacts _facts = facts;
        public bool On => _facts.Capabilities.Value.HiberFilePresent;
        public bool Decline { get; set; }
        public int Applied { get; private set; }
        public string? Report { get; init; }
        public HibernateFacts Read() => _facts;
        public string? ReadPowercfgReport() => Report;

        public ApplyResult Apply(bool enable)
        {
            Applied++;
            if (Decline)
            {
                return new(ApplyOutcome.ElevationDeclined);
            }

            _facts = _facts with
            {
                Capabilities = Probe.Of(_facts.Capabilities.Value with { HiberFilePresent = enable }),
                HiberFileBytes = Probe.Of<long?>(enable ? 6 * Sample.GiB : null),
            };
            return new(ApplyOutcome.Completed);
        }
    }
}
