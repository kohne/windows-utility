using System.IO.Pipes;
using System.Security.Cryptography;
using System.Text;

namespace SshKeyManager.Core;

/// <summary>
/// ssh-keygen / ssh-add / ssh の「入力してください」に答える側。
/// OpenSSH は SSH_ASKPASS のプログラム（このアプリ自身）を起動し、その標準出力を答えとして読む。
/// 起動されたプログラムは、同じユーザーだけがつなげる名前付きパイプでここに問い合わせる。
/// パスフレーズはコマンドライン引数・環境変数・ファイルのどこにも書かれない。
/// </summary>
public sealed class AskpassServer : IAsyncDisposable
{
    public const string PipeVariable = "SSHKM_ASKPASS_PIPE";
    public const string TokenVariable = "SSHKM_ASKPASS_TOKEN";

    private readonly Func<string, CancellationToken, Task<byte[]?>> _answer;
    private readonly string _pipeName = "sshkm-" + Guid.NewGuid().ToString("N");
    private readonly string _token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _loop;

    /// <param name="answer">質問文を受け取り、答え（UTF-8）を返す。null なら「答えない」。</param>
    public AskpassServer(Func<string, CancellationToken, Task<byte[]?>> answer)
    {
        _answer = answer;
        // 最初の待ち受けはここで作り、子プロセスより先に準備できているようにする。
        _loop = RunAsync(CreatePipe());
    }

    public IReadOnlyDictionary<string, string> BuildEnvironment(string askpassExecutable) => new Dictionary<string, string>
    {
        ["SSH_ASKPASS"] = askpassExecutable,
        ["SSH_ASKPASS_REQUIRE"] = "force", // OpenSSH 8.4 以降
        ["DISPLAY"] = Environment.GetEnvironmentVariable("DISPLAY") is { Length: > 0 } d ? d : "sshkm:0", // 8.4 より前はこれが無いと呼ばれない
        [PipeVariable] = _pipeName,
        [TokenVariable] = _token,
    };

    private NamedPipeServerStream CreatePipe() => new(
        _pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
        PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);

    private async Task RunAsync(NamedPipeServerStream pipe)
    {
        try
        {
            while (true)
            {
                await using (pipe)
                {
                    await pipe.WaitForConnectionAsync(_stop.Token).ConfigureAwait(false);
                    try
                    {
                        await ServeAsync(pipe).ConfigureAwait(false);
                    }
                    catch (Exception e) when (e is IOException or FormatException)
                    {
                        // 相手が途中で切った。次の質問を待つ。
                    }
                }
                pipe = CreatePipe();
            }
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            await pipe.DisposeAsync().ConfigureAwait(false);
        }
    }

    private async Task ServeAsync(NamedPipeServerStream pipe)
    {
        using var reader = new StreamReader(pipe, Encoding.ASCII, false, 1024, leaveOpen: true);
        var token = await reader.ReadLineAsync(_stop.Token).ConfigureAwait(false) ?? "";
        var prompt = Encoding.UTF8.GetString(Convert.FromBase64String(await reader.ReadLineAsync(_stop.Token).ConfigureAwait(false) ?? ""));
        var valid = CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(token), Encoding.ASCII.GetBytes(_token));
        var answer = valid ? await _answer(prompt, _stop.Token).ConfigureAwait(false) : null;

        // 1 バイト目: 1 = 答えあり / 0 = 答えない。続けて 4 バイトの長さと本体。
        var frame = new byte[answer is null ? 1 : 5 + answer.Length];
        if (answer is not null)
        {
            frame[0] = 1;
            BitConverter.TryWriteBytes(frame.AsSpan(1), answer.Length);
            answer.CopyTo(frame, 5);
            CryptographicOperations.ZeroMemory(answer);
        }
        try
        {
            await pipe.WriteAsync(frame, _stop.Token).ConfigureAwait(false);
            await pipe.FlushAsync(_stop.Token).ConfigureAwait(false);
            // 読み終わる前に閉じると答えが失われるため、相手が閉じるのを待つ。
            await pipe.ReadAsync(new byte[1], _stop.Token).ConfigureAwait(false);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(frame);
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync().ConfigureAwait(false);
        await _loop.ConfigureAwait(false);
        _stop.Dispose();
    }
}

/// <summary>SSH_ASKPASS として起動されたときの動き。</summary>
public static class AskpassClient
{
    /// <summary>SSH_ASKPASS として起動されたか。</summary>
    public static bool IsRequested => Environment.GetEnvironmentVariable(AskpassServer.PipeVariable) is { Length: > 0 };

    public static int Run(string[] args)
    {
        try
        {
            using var pipe = new NamedPipeClientStream(".", Environment.GetEnvironmentVariable(AskpassServer.PipeVariable)!,
                PipeDirection.InOut, PipeOptions.CurrentUserOnly);
            pipe.Connect(10_000);
            var prompt = Convert.ToBase64String(Encoding.UTF8.GetBytes(string.Join(' ', args)));
            pipe.Write(Encoding.ASCII.GetBytes($"{Environment.GetEnvironmentVariable(AskpassServer.TokenVariable)}\n{prompt}\n"));
            pipe.Flush();
            if (pipe.ReadByte() != 1) return 1;
            var lengthBytes = new byte[4];
            pipe.ReadExactly(lengthBytes);
            var answer = new byte[BitConverter.ToInt32(lengthBytes) + 1];
            pipe.ReadExactly(answer, 0, answer.Length - 1);
            answer[^1] = (byte)'\n';
            using var stdout = Console.OpenStandardOutput();
            stdout.Write(answer);
            stdout.Flush();
            CryptographicOperations.ZeroMemory(answer);
            return 0;
        }
        catch (Exception e) when (e is IOException or TimeoutException or UnauthorizedAccessException)
        {
            return 1;
        }
    }
}
