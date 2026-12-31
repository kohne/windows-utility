# マイ タスクマネージャー（WPF 試作）

管理者権限のない一般ユーザーのまま、**自分が起動したプロセスの一覧表示と終了**ができる Windows 用のタスクマネージャーです。
.NET 8 / WPF で作っています。

> **注意: Windows 実機ではまだ動かしていません。**
> Linux 上でビルド（Windows 向けの exe の生成まで）と、画面に依存しない部分の単体テストだけ確認済みです。
> 「未確認のこと」の節も見てください。

## できること

- 自分のプロセスの一覧（名前・PID・状態・CPU・メモリ・ワーキングセット・開始時刻・パス）
- 2 秒ごとの自動更新（1 秒 / 2 秒 / 5 秒 / 一時停止を切り替え、F5 で今すぐ更新）
- 列見出しクリックで並べ替え（CPU 順にしても更新で並びが崩れない）
- 名前・パス・PID で絞り込み（Ctrl+F）
- **強制終了**（確認つき、既定ボタンは「いいえ」、Delete キーでも可）
- **ウィンドウを閉じる**（アプリに「閉じる」を送る穏やかな終了。保存確認が出るのでこちらのほうが安全）
- 終了できないプロセスは灰色で表示し、「状態」列に理由を出す
  - 管理者として実行中 / 保護されたプロセス / 別のユーザー / このアプリ / 権限がありません
- 「すべてのユーザーを表示」で他ユーザー・システムのプロセスも見られる（終了はできない、ユーザー列が出る）
- 右クリックで「ファイルの場所を開く」「パスをコピー」、ダブルクリックで詳細
- 画面下に自分のプロセスの件数・CPU 合計・メモリ合計
- **CPU とメモリの簡易グラフ**（一覧の上）。直近 60 回の更新ぶん（2 秒間隔なら約 2 分）を表示し、右端が最新
  - 面（青・紫）= PC 全体の CPU 使用率・メモリ使用率
  - 線（琥珀色）= 一覧で選んでいるプロセスの CPU 使用率・プライベートメモリ（メモリの線は値に合わせた自動目盛り）
  - 「グラフを表示」のチェックで隠せる
- **最前面に表示**のチェックボックス。チェック中はほかのウィンドウより手前に表示し、外すと通常に戻る
- オリジナルのアプリアイコン（藍色の角丸に一覧の行と、「自分の」を表す琥珀色の人型バッジ）。exe・ウィンドウ左上・タスクバーに表示

## アイコン

`src/UserTaskManager/Assets/app.ico` に 16〜256 px の 10 サイズを入れています（256 は PNG、それ以外は BMP 形式）。
exe には `ApplicationIcon`、ウィンドウとタスクバーには `MainWindow.xaml` の `Icon` で付けています。
見本は `src/UserTaskManager/Assets/app-512.png`、作り直すときは `python3 tools/make_icon.py <出力フォルダ>`（Pillow が必要）。
既存の製品のロゴや Windows 標準のタスクマネージャーのアイコン（折れ線グラフ）には寄せていません。

## 画面の見本

`tools/make_screen_mock.py` で、グラフの描き方を Pillow で再現した**イメージ**を作れます（実際の画面のスクリーンショットではありません）。画像はこのリポジトリには入れていません。

## 配布物

ビルド済みの zip はこのリポジトリには入れていません。次の 2 種類の exe を「ビルド手順」のコマンドで作れます。

| 種類 | 中身 | 使う条件 |
|---|---|---|
| .NET 同梱版 | .NET を同梱した exe 1 本（約 70 MB） | **.NET のインストール不要。** 管理者権限がない PC ではこちら |
| ランタイム別途版 | exe 1 本（約 750 KB、アイコン込み） | 「.NET 8 デスクトップ ランタイム (x64)」が入っている PC 用 |

.NET ランタイムのインストールには通常管理者権限が要るので、一般ユーザーの PC には同梱版を勧めます。
どちらも署名していないので、zip にしてほかの PC でダウンロードした場合は、展開前に「プロパティ → 許可する」でブロックを外してください（SmartScreen の警告が出る場合があります）。

## ビルド手順

### Windows（Visual Studio 2022 17.8 以降）

`UserTaskManager.sln` を開いて、スタートアップ プロジェクトを `UserTaskManager` にして実行。

### Windows（コマンドライン、.NET 8 SDK）

```powershell
dotnet build -c Release
dotnet test  -c Release

# .NET 同梱の exe 1 本を作る
dotnet publish src/UserTaskManager -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
  -p:EnableCompressionInSingleFile=true -p:DebugType=none -o dist/publish

# ランタイム別途版の exe 1 本を作る
dotnet publish src/UserTaskManager -c Release -r win-x64 --self-contained false `
  -p:PublishSingleFile=true -p:DebugType=none -o dist/publish-needs-dotnet8
```

### Linux でビルドする場合

`UserTaskManager.csproj` に `EnableWindowsTargeting=true` を書いてあるので、Linux でも上と同じコマンドで Windows 用 exe が作れます。
ただし **Microsoft 公式の .NET SDK** が必要です。Ubuntu の公式リポジトリの `dotnet-sdk-8.0`（Canonical がソースからビルドしたもの）には WPF 用の SDK（Microsoft.NET.Sdk.WindowsDesktop）が入っていないため、
`The imported project ... Microsoft.NET.Sdk.WindowsDesktop.targets was not found` で止まります。
今回は packages.microsoft.com の .NET SDK 8.0.428 を使いました。単体テスト（`tests/`）はどちらの SDK でも動きます。

## 管理者権限が要らない理由

1. **マニフェストで昇格を求めない**: `app.manifest` に `requestedExecutionLevel level="asInvoker"` を書いています。
   標準のタスクマネージャー（taskmgr.exe）は `highestAvailable` なので、所属グループや会社のポリシーによって昇格や別ユーザーの資格情報を求められることがありますが、このアプリは起動した人の権限のまま動きます。
2. **特権を使わない**: SeDebugPrivilege などは使いません。情報の取得は、一般ユーザーでも開ける `PROCESS_QUERY_LIMITED_INFORMATION` で行います。
3. **PC 全体の数値も一般ユーザーで取れる API を使う**: グラフの PC 全体の CPU は `GetSystemTimes`、メモリは `GlobalMemoryStatusEx` で取ります。どちらも管理者権限は要りません。
4. **自分のプロセスは自分で終了できる**: Windows では、プロセスを起動したユーザーにそのプロセスの終了権限（`PROCESS_TERMINATE`）が与えられています。`TerminateProcess` で終了します。

### 自分のプロセスの見分け方

全プロセスを列挙し、各プロセスのトークンの持ち主（SID）を現在のユーザーの SID と比べます。
トークンが読めないプロセス（管理者として実行中のものなど）は、`WTSEnumerateProcesses` が返す所有者で補います。

### 終了できないもの

- **管理者として実行（UAC で昇格）したプロセス**: 自分のものでも、昇格していないアプリからは終了できません（Windows の整合性レベルの仕組み）。そのアプリ自身の画面から閉じてください。
- **保護されたプロセス**（ウイルス対策ソフトなど）
- **別のユーザーのプロセス**、サービス、システムのプロセス

これらは灰色で表示し、終了ボタンを押せないようにしています。
このアプリ自体を「管理者として実行」すると、昇格済みのプロセスも終了できるようになります（タイトルに「管理者として実行中」と出ます）。

## 設計の選択と代案

| 項目 | 選んだもの | 理由 | 代案 |
|---|---|---|---|
| フレームワーク | .NET 8 / WPF | 依頼どおり。長期サポート版 | .NET 9/10 に上げても変更はほぼ不要 |
| 構成 | 軽い MVVM（ViewModel 基底・RelayCommand を自前で数十行） | 外部パッケージなしで社内環境に持ち込みやすい | CommunityToolkit.Mvvm（ソース生成で記述が減る） |
| 情報の取得 | P/Invoke（OpenProcess, GetProcessTimes, K32GetProcessMemoryInfo, OpenProcessToken など） | `System.Diagnostics.Process` だけでは所有者・昇格・保護が分からず、他ユーザーのプロセスで例外が多い | WMI の `Win32_Process.GetOwner`（書くのは楽だが 1 回数百 ms〜秒単位で遅い） |
| 列挙 | `Process.GetProcesses()` | 名前・PID・セッションをハンドルを開かずに取れる | `CreateToolhelp32Snapshot` / `NtQuerySystemInformation` |
| 終了 | `TerminateProcess`。終了直前に開始時刻を照合 | PID の使い回しで別のプロセスを終了する事故を防ぐ | `Process.Kill(entireProcessTree: true)` でツリーごと終了 |
| 穏やかな終了 | 「ウィンドウを閉じる」（`CloseMainWindow` = WM_CLOSE） | 保存確認が出るので、まずこちらを勧めたい | なし（強制終了だけにする） |
| メモリ列 | プライベート（コミット）メモリ | 1 回の API で取れて軽い | 標準タスクマネージャーと同じ「プライベート ワーキングセット」（`QueryWorkingSetEx` で全ページを調べる必要があり重い） |
| CPU 列 | 前回との CPU 時間の差 ÷（経過時間 × コア数） | 標準タスクマネージャーと同じ考え方（全コアで 100%） | 1 コア = 100%（Linux の top 方式） |
| 更新間隔 | 2 秒（1/2/5 秒/一時停止） | 1 回の更新で全プロセスのハンドルを数回ずつ開くので、少し控えめに | 1 秒（標準タスクマネージャーの「標準」） |
| 全ユーザー表示 | 切り替えあり、既定はオフ | 目的は自分のプロセス。見るだけなら他も出せる | 切り替えなし（自分のものだけ） |
| 一覧の更新 | 行を作り直さず差分だけ反映（`ListMerger`） | 選択行・スクロール位置・並び順を保つため | 毎回作り直す（実装は簡単だが選択が外れる） |
| グラフの対象 | 面 = PC 全体、線 = 選んでいるプロセス（2 つを重ねる） | 全体の様子と、気になるプロセスの変化を同時に見られる。選ばなければ全体だけ | 一覧の行ごとに小さなグラフ（場所を取る）／ PC 全体だけ |
| グラフの描画 | 自作の軽いコントロール（`Controls/MiniChart.cs`、`OnRender` で直接描く） | 外部パッケージなし。点が 60 個程度なので十分軽い | LiveCharts2・ScottPlot.WPF（軸や拡大などが付くが依存が増える） |
| グラフの長さ | 直近 60 回の更新 | 2 秒間隔で約 2 分。更新間隔を変えると時間の幅も変わる | 時間で固定（例: 直近 60 秒） |
| メモリのグラフ | 全体は使用率（0〜100%）、選んだプロセスは自動目盛りの MB | 1 つのプロセスは全体に比べて小さく、同じ目盛りだと線が底に張り付くため | 全体も GB の実数で表示 |
| 最前面表示 | `Window.Topmost` をチェックボックスにバインド。起動時はオフ、設定は保存しない | 依頼どおり | 前回の状態を覚えておく |
| プロジェクト分け | Win32 呼び出しと計算を `UserTaskManager.Core`（net8.0）に分離 | CPU 計算と差分更新のテストを Windows 以外でも回せる | 1 プロジェクトにまとめる |

## 制限事項

- Windows 10 / 11（x64）を想定。保護プロセスの判定に Windows 8 以降の API（`GetProcessInformation`）を使っています。
- System Idle Process（PID 0）と System（PID 4）は表示しません。
- GPU・ディスク・ネットワーク使用量、「アプリ / バックグラウンド」の分類、親子のツリー表示、スタートアップ・サービスのタブはありません。
- 選択は 1 行だけです（複数まとめて終了はできません）。
- 会社の PC では、AppLocker / WDAC / ソフトウェア制限のポリシーで、許可されていない exe の実行そのものが止められることがあります。その場合は情報システム部門の許可が必要です。
- 一般ユーザーが `WTSEnumerateProcesses` で他ユーザーのプロセスの所有者まで取れるかは環境によります。取れない場合、「すべてのユーザーを表示」でユーザー列が「不明」になることがあります（終了の可否の判定には影響しません）。
- 「ウィンドウを閉じる」は、メインウィンドウを持つアプリにだけ効きます。

## 未確認のこと

- **Windows 実機での起動・表示・終了の動作。** この環境は Linux で、WPF アプリを実行できませんでした。
- 実際の Windows で、昇格済みプロセスのトークンが一般ユーザーから読めるかどうか（読めなくても WTS で所有者を補い、「管理者として実行中」と表示する作りにしています）。
- 高 DPI・複数モニターでの見た目、Windows 上でのアイコンの見え方。
- グラフの実際の見え方と、PC 全体の CPU 使用率が標準のタスクマネージャーと近い値になるか（計算方法は同じ考え方ですが、標準のほうは別の集計を使うため多少ずれることがあります）。
- 最前面表示の切り替え。

確かめたこと:

- Microsoft 公式 .NET SDK 8.0.428 で、警告を含めエラーなしでビルド（`-warnaserror`）。
- `dotnet publish` で Windows x64 用 exe（同梱版・ランタイム別途版）を生成し、exe に `asInvoker` のマニフェストが埋め込まれていることを確認。
- 単体テスト 11 件（CPU 使用率の計算、PID 使い回しの扱い、一覧の差分更新、グラフ用の履歴、PC 全体の CPU 使用率の計算）がすべて成功。

## ファイル構成

```
UserTaskManager.sln
src/
  UserTaskManager.Core/          画面に依存しない部分（net8.0）
    Native/NativeMethods.cs      Win32 API の宣言
    ProcessQuery.cs              一覧の取得・所有者/昇格/保護の判定・終了
    ProcessInfo.cs               取得結果の型、終了できるかの区分
    CpuUsageTracker.cs           CPU 使用率の計算
    SystemUsage.cs               PC 全体の CPU・メモリ
    SampleHistory.cs             グラフ用に直近の値を覚えておく入れ物
    ListMerger.cs                一覧の差分更新
    TerminateResult.cs           終了結果
  UserTaskManager/               WPF アプリ（net8.0-windows）
    app.manifest                 asInvoker・PerMonitorV2
    MainWindow.xaml(.cs)         画面
    ViewModels/                  MainViewModel・行の ViewModel・RelayCommand
    Services/                    確認ダイアログ
    Converters/                  MB 表示・列の表示切り替え用
    Controls/MiniChart.cs        簡易グラフ
    Assets/                      アプリのアイコン（app.ico・512px の PNG）
tests/
  UserTaskManager.Core.Tests/    xUnit（Linux でも実行可）
tools/make_icon.py               アイコンを作るスクリプト
tools/make_screen_mock.py        画面のイメージ画像を作るスクリプト
```
