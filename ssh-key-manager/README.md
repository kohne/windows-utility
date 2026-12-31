# SSH鍵マネージャー

GitHub と Bitbucket で使う SSH 鍵を、コマンドを打たずに作り、管理する Windows 用のツールです。管理者権限なしで動きます。

## 使い始める

ビルド済みの exe と zip は、このリポジトリには入れていません。「[ソースからビルドする](#ソースからビルドする)」の手順で、次の 2 種類を作れます。機能は同じです。

| できる場所 | 向いている使い方 |
|---|---|
| `dist/full/` | .NET 入りなので、ほかの PC でもそのまま動く |
| `dist/small/` | 小さいが、.NET 10 デスクトップ ランタイム（x64）が要る |

どちらも、中の `SshKeyManager.exe` を起動します。

Windows の OpenSSH クライアント（Windows 10 / 11 では多くの場合、最初から入っています）か、Git for Windows が必要です。署名のない exe なので、初回に SmartScreen の警告が出ることがあります。

**本物の `.ssh` に触れずに試すとき**は、空のフォルダーを指定して起動します。

```
SshKeyManager.exe --ssh-dir C:\temp\ssh-test
```

このとき、鍵・config・known_hosts はそのフォルダーだけに作られます。ssh-agent への登録と git の設定変更だけは、本物に効きます。

## 使い方

### 1. 鍵を作る

1. 「新しい鍵を作る」を押し、GitHub か Bitbucket を選びます。
2. 1 つ目のアカウントなら「メイン」、仕事用と個人用を分けるなど 2 つ目以降なら「2 つ目以降」を選びます。
3. パスフレーズを 2 回入れて「鍵を作る」を押します。

鍵ができると、`~/.ssh/config` の設定と、サーバーの公式の鍵（`known_hosts`）も一緒に用意されます。

### 2. 登録する

「コピーして登録ページを開く」を押すと、公開鍵がクリップボードに入り、ブラウザーで登録ページが開きます。

**GitHub**（プロフィール画像 → Settings → SSH and GPG keys → New SSH key）

1. Title に「会社のノート PC」など、どの PC の鍵か分かる名前を入れます。
2. Key type は Authentication Key のままにします。コミットの署名にも使う場合は、同じ鍵を Signing Key としてもう一度登録します。
3. Key に貼り付けて Add SSH key を押します。

**Bitbucket**（右上の歯車 → Personal Bitbucket settings → SSH keys → Add key）

1. Label に、どの PC の鍵か分かる名前を入れます。
2. Key に貼り付けます。
3. Expiry（有効期限）を決めます。初期値は 365 日後で、過ぎるとつながらなくなります。
4. Add key を押します。

### 3. 確かめる

「GitHub につないで試す」か「Bitbucket につないで試す」を押します。GitHub では、どのアカウントとして認識されたかも出ます。

### アカウントを使い分ける

「2 つ目以降」で作ると、`github.com-work` のような接続名ができます。clone するときの URL で、ホスト名をこの名前に変えます。

```
git clone git@github.com-work:OWNER/REPO.git
```

既にあるリポジトリは、「接続設定」の画面にあるコマンドで向き先を変えられます。

### そのほかにできること

- 鍵の一覧（種類、指紋、パスフレーズの有無、どの接続で使っているか）
- パスフレーズの変更・設定・解除
- ssh-agent への登録と解除、ssh-agent の有効化（ここだけ管理者の許可が要ります）
- なくなった公開鍵ファイル（.pub）の作り直し、秘密鍵のアクセス権の修正
- 接続設定の追加・編集・削除。22 番ポートが止められている場所向けに、443 番ポートも選べます
- 社内の GitHub Enterprise など、ほかの接続先の設定
- 鍵の削除（ごみ箱へ移します）
- 環境チェック（OpenSSH の版、git が使う ssh、古い Bitbucket の設定など）

## 知っておいてほしいこと

### Bitbucket の接続先が変わりました

Atlassian は、SSH の接続先を `bitbucket.org` から `ssh.bitbucket.org` に移し、`bitbucket.org` への SSH は 2026 年 12 月 10 日に終了すると案内しています。このツールは新しい接続先を使います。「メイン」で作った設定では、古い `git@bitbucket.org:…` の URL も新しい接続先へ向けます（Atlassian の公式手順は、リポジトリの URL を書き換える方法です）。

### git が ssh-agent を使えないことがあります

Git for Windows は、初期設定では付属の ssh を使います。鍵と config は同じものを読みますが、Windows の ssh-agent は使えないため、パスフレーズを毎回聞かれます。「環境チェック」から、git が Windows の OpenSSH を使うように変えられます。元に戻すコマンドは `git config --global --unset core.sshCommand` です。

### Windows の ssh-agent は再起動しても覚えています

登録した鍵は、Windows にサインインしている間、パスフレーズなしで使えます。気になる場合は、接続設定の「一度使ったら ssh-agent に覚えさせる」を外してください。

### 削除した秘密鍵はごみ箱に残ります

完全に消すには、ごみ箱を空にしてください。GitHub や Bitbucket に登録した公開鍵は、それぞれの画面で消します。

## 設計で選んだこと

| 項目 | 選んだ形 | 理由 |
|---|---|---|
| 鍵の種類の既定 | ECDSA P-384 | GitHub の今の手順書（`ssh-keygen -t ecdsa -b 384`）と同じ。Bitbucket も 256 ビット以上の ECDSA を受け付ける。2026 年 12 月 1 日に米国の NSA が、P-384・P-521 以外の楕円曲線（Ed25519 を含む）からの移行を呼びかけたことも考えた |
| 選べる種類 | ECDSA P-384、Ed25519、RSA 4096 | Ed25519 も両方で使え、破られたという発表はない。GitHub の 2026 年 9 月の告知は Ed25519 を勧めている。RSA は GitHub の下限（2026 年 10 月から新規登録は 3072 ビット以上）を満たす 4096 だけにした |
| 鍵の作成 | Windows の `ssh-keygen` を呼ぶ | 暗号の処理を自作しない。鍵の形式も ssh と必ず合う |
| 動作環境 | .NET 10、WPF、x64 | .NET 8 は 2026 年 11 月 10 日にサポートが終わったため。.NET 10 は 2028 年 11 月まで |
| 外部ライブラリ | なし | 秘密鍵を扱うので、信用しなければならないものを増やさない |

### 秘密鍵とパスフレーズの扱い

- パスフレーズは、コマンドライン引数・環境変数・ファイル・ログのどれにも書きません。`ssh-keygen` から `SSH_ASKPASS` としてこのアプリ自身を呼び出させ、同じユーザーだけがつなげる名前付きパイプで渡します。
- `ssh-keygen` は、パスフレーズを受け取れないと「なし」で鍵を作ることがあります。作ったあとに暗号化されているかを確かめ、違えば捨てて知らせます。
- 秘密鍵の中身は画面に出さず、このアプリは先頭の数十文字（種類と暗号化の有無）しか解釈しません。
- 作った秘密鍵は、自分・SYSTEM・Administrators だけが読めるアクセス権にします。
- 使い終わったパスフレーズはメモリから消しますが、入力欄が作る文字列は .NET の都合ですぐには消せません。

### 今あるファイルを壊さないために

- 同じ名前の鍵や `.pub` があれば作りません。上書きの機能はありません。
- パスフレーズの変更は写しで行い、新しいパスフレーズで開けることと、公開鍵が同じことを確かめてから入れ替えます。
- `config` で書き換えるのは、目印のコメントで挟んだ自分のブロックだけです。手書きの行は 1 バイトも変えません。目印の中を手で直した場合は、それ以降は手書きとして扱い、触りません。
- 保存の前に、本物の `ssh -G` に読ませて狙いどおり効くかを確かめ、だめなら保存しません。
- 置き換える前の `config` は `.ssh\ssh-key-manager-backup\` に 20 個まで残します。
- `known_hosts` は末尾に足すだけです。公式と違う鍵が既にあれば、触らずに知らせます。

## 確かめたこと、確かめていないこと

開発は Linux の環境で行いました。

**確かめたこと**

- 自動テスト 72 件。本物の OpenSSH（9.6）で、試験用の鍵の作成からパスフレーズの変更、ssh-agent、手元に立てた試験用サーバーへの接続まで通しています。
- `ssh-keygen` と、そこから呼ばれる入力係のプロセスの引数と環境変数に、パスフレーズが出ないこと（Linux で確認）。
- full 版の exe が Windows 互換環境（Wine）で起動し、鍵の作成ができること。同じコードの確認用ビルドで、接続設定の保存、接続テスト、パスフレーズの変更、ごみ箱への削除ができること。OpenSSH の部分は、Linux 版への中継で代用しました。
- 内蔵したサーバーの鍵が、GitHub と Bitbucket が公開している指紋と一致すること。

**確かめていないこと**

- Windows 実機での動作と見た目。small 版は起動も確かめていません。
- Windows 版の OpenSSH や Git for Windows 付属の ssh との組み合わせ。
- 秘密鍵のアクセス権の設定が、Windows 上で狙いどおり効くこと。
- 本物の GitHub と Bitbucket への接続。
- ssh-agent の有効化と、git の設定変更のボタン。

## ソースからビルドする

.NET 10 SDK を入れて、このフォルダー（`ssh-key-manager/`）で実行します。

配布用の exe を `dist/` に作る:

```
powershell -ExecutionPolicy Bypass -File publish.ps1
```

テストを実行する:

```
dotnet test tests/SshKeyManager.Tests
```

テストには OpenSSH が必要です。一部（ssh-agent、試験用サーバー、プロセスの監視）は Linux でだけ動きます。

- `src/SshKeyManager.Core`: 鍵・config・known_hosts・接続テストの処理。画面には依存しません
- `src/SshKeyManager.App`: WPF の画面
- `tests/`: 自動テストと、テスト用の小さな入力係

## 参考にした資料（2026 年 12 月 21 日に確認）

- [GitHub Docs: Generating a new SSH key](https://docs.github.com/en/enterprise-cloud@latest/authentication/connecting-to-github-with-ssh/generating-a-new-ssh-key-and-adding-it-to-the-ssh-agent?platform=windows)、[Adding a new SSH key](https://docs.github.com/en/authentication/connecting-to-github-with-ssh/adding-a-new-ssh-key-to-your-github-account?platform=windows)、[Testing your SSH connection](https://docs.github.com/en/authentication/connecting-to-github-with-ssh/testing-your-ssh-connection)、[SSH key fingerprints](https://docs.github.com/en/authentication/keeping-your-account-and-data-secure/githubs-ssh-key-fingerprints)、[SSH over the HTTPS port](https://docs.github.com/en/authentication/troubleshooting-ssh/using-ssh-over-the-https-port)
- [GitHub Changelog: Security improvements for SSH（2026 年 9 月 22 日）](https://github.blog/changelog/2026-09-22-security-improvements-for-ssh/)
- [Atlassian: bitbucket.org から ssh.bitbucket.org への移行](https://community.atlassian.com/forums/Bitbucket-articles/Upcoming-change-to-Bitbucket-Cloud-SSH-access-move-from/ba-p/3234032)、[Set up personal SSH keys on Windows](https://support.atlassian.com/bitbucket-cloud/docs/set-up-personal-ssh-keys-on-windows/)、[Supported SSH key formats](https://support.atlassian.com/bitbucket-cloud/docs/supported-ssh-key-formats/)、[Managing multiple SSH keys](https://support.atlassian.com/bitbucket-cloud/docs/managing-multiple-bitbucket-user-ssh-keys-on-one-device/)、[Port 22 is blocked](https://support.atlassian.com/bitbucket-cloud/kb/port-22-is-blocked-on-local-network/)
- [Microsoft Learn: OpenSSH for Windows の鍵の管理](https://learn.microsoft.com/en-us/windows-server/administration/openssh/openssh_keymanagement)、[Win32-OpenSSH: ファイルのアクセス権](https://github.com/PowerShell/Win32-OpenSSH/wiki/Security-protection-of-various-files-in-win32-openssh)
- NSA の呼びかけは、原文を開けなかったため、[Filippo Valsorda の解説](https://words.filippo.io/nsa-advisory/)と [DEV Community の記事](https://dev.to/alanwest/is-ed25519-or-p-256-broken-how-to-upgrade-your-github-ssh-key-nsa-advisory-4m7g)で確認しました
