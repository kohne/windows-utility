// テスト用: アプリ本体と同じ askpass の動きだけを持つ小さな実行ファイル。
return SshKeyManager.Core.AskpassClient.IsRequested ? SshKeyManager.Core.AskpassClient.Run(args) : 2;
