using System.Diagnostics;

namespace Rf4Hub;

public sealed partial class Vault
{
    private sealed record PlayerTarget(string World, string Server, string Key, string Game, bool Lan);
    private (string Token, PlayerTarget Target, DateTime Until)? pendingPlayer;
    private int restoreWarning;
    public bool TakeRestoreWarning() => Interlocked.Exchange(ref restoreWarning, 0) != 0;

    internal LiveState JoinGuest(string selected, string favoriteId, string invitation, Work work)
    {
        var saved = favoriteId == "" ? null : FavoriteVault.Read(FavoritePath).SingleOrDefault(x => x.Id == favoriteId && x.World == "")
            ?? throw new HubError("找不到这条收藏。");
        var start = saved == null ? UnifiedEntry.GuestCommand(invitation) : FavoriteCommand(saved);
        ApplyJoinLanguage(start);
        var parts = invitation.Trim().Split('|');
        var server = saved?.Server ?? parts[0];
        var key = saved?.Key ?? parts.ElementAtOrDefault(1) ?? "";
        Require(key != "", "请填写房主提供的房间公钥，或粘贴完整邀请。");
        var target = new PlayerTarget("", server, key, GameFolder(selected), true);
        return LaunchPlayer(start, target, saved?.Account ?? parts.ElementAtOrDefault(2) ?? "",
            saved?.Password ?? "", saved == null && parts.Length == 6 ? parts[3] : "", false, work);
    }

    internal LiveState SubmitPlayer(string token, string account, string password, bool remember, Work work)
    {
        var pending = pendingPlayer;
        pendingPlayer = null;
        Require(pending.HasValue && pending.Value.Token == token && pending.Value.Until > DateTime.UtcNow,
            "登录请求已失效，请重新启动游戏。");
        var target = pending.Value.Target;
        Require(!remember || !target.Lan, "单机账号只能用于原存档。");
        account = account.Trim();
        Require(account.Length is > 0 and <= 128 && password.Length is > 0 and <= 256 &&
            !account.Any(char.IsControl) && !password.Any(char.IsControl), "请检查账号或密码的长度和字符。");
        if (target.World != "")
        {
            var live = Runtime();
            Require(live.WorldId == target.World && live.Ready && live.Lan == target.Lan, "登录请求已失效，请重新启动游戏。");
            return Login(target.World, work, account:account, password:password, remember:remember);
        }
        var guest = UnifiedEntry.GuestCommand(target.Server + "|" + target.Key);
        ApplyJoinLanguage(guest);
        return LaunchPlayer(guest, target, account, password, "", false, work);
    }

    private LiveState LaunchPlayer(ProcessStartInfo start, PlayerTarget target, string account, string password,
        string ticket, bool remember, Work work)
    {
        pendingPlayer = null;
        string game = "";
        if (target.World == "")
        {
            Require(!Runtime().Busy, "请先关闭当前环境或游戏。");
            if (State.Preferences.LocalResourcesOnly) start.Environment["RF4_HUB_LOCAL_ONLY"] = "1";
            var scan = Scan(target.Game, false, null, work);
            Require(scan is { Verdict:"package", Reference:Standalone.Channel, Version:"4.0.25034" },
                "请选择与房间版本匹配的纯净独立版 Game 文件夹。");
            game = Combine(scan.Directory, "rf4_x64.exe");
        }
        var request = new { target.World, target.Server, target.Key, game, account, password, ticket };
        var result = RunPlayer(start, request, target.World, work);
        if (result != "started")
        {
            var token = NewId();
            pendingPlayer = (token, target, DateTime.UtcNow.AddMinutes(10));
            return Runtime() with { SignIn = new(token, target.Server, account, result, !target.Lan) };
        }
        var failed = false;
        if (remember && !target.Lan)
        {
            try { SaveFavorite(SoloLogin(target.World)?.Id ?? "", "", target.World, "", "", account, password, false); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or HubError or JsonException)
            { failed = true; }
        }
        if (target.World != "") Commit("启动游戏", State.World(target.World).Name, target.World);
        return Runtime() with { RememberFailed = failed };
    }

    internal void RestoreConnection(Work work)
    {
        Require(!Processes().Any(p => p.Name is "rf4_x64" or "join"), "请先退出游戏并等待连接关闭。");
        Require(RunPlayer(UnifiedEntry.GuestCommand(), new { restore = true }, "", work) == "restored",
            "连接还原未完成，请退出游戏后在设置中重试。");
    }

    private string RunPlayer(ProcessStartInfo start, object request, string world, Work work)
    {
        // Keep the verified worker locked through CreateProcess. A legacy binary
        // ignores unknown arguments and could otherwise open its old dialog.
        UnifiedEntry.CheckLogin();
        using var locked = File.OpenRead(UnifiedEntry.LoginPath);
        UnifiedEntry.CheckLogin(verifyBinary:true);
        return ExchangePlayer(start, request, world, work);
    }

    internal string ExchangePlayer(ProcessStartInfo start, object request, string world, Work work)
    {
        work.Token.ThrowIfCancellationRequested();
        start.ArgumentList.Insert(0, "--hub-session");
        start.CreateNoWindow = start.RedirectStandardInput = start.RedirectStandardOutput = true;
        start.StandardOutputEncoding = Encoding.UTF8;
        var process = Process.Start(start) ?? throw new HubError("无法启动游戏连接组件。");
        var observing = false;
        using var input = process.StandardInput.BaseStream;
        using var output = process.StandardOutput;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(work.Token);
        using var cancel = timeout.Token.Register(input.Dispose);
        string Next(int seconds)
        {
            timeout.CancelAfter(TimeSpan.FromSeconds(seconds));
            var line = output.ReadLineAsync().WaitAsync(timeout.Token).GetAwaiter().GetResult();
            Require(line != null && line.StartsWith("RF4HUB/1 ", StringComparison.Ordinal),
                "登录组件版本不匹配，请重新解压完整的 Hub 安装包。");
            return line[9..];
        }
        try
        {
            Require(Next(15) == "ready", "登录组件版本不匹配，请重新解压完整的 Hub 安装包。");
            if (world != "")
            {
                Disk.NoLinks(LoginRecord);
                Disk.Write(LoginRecord, new LocalLogin(world, process.Id, process.StartTime.ToUniversalTime().Ticks));
            }
            var data = JsonSerializer.SerializeToUtf8Bytes(request);
            try
            {
                Require(data.Length < 16384, "请求过大。");
                input.Write(data);
                input.WriteByte(10);
                input.Flush();
            }
            finally { CryptographicOperations.ZeroMemory(data); }
            while (true)
            {
                var status = Next(120);
                switch (status)
                {
                    case "identity": work.Report("正在核对服务器身份和证书"); continue;
                    case "auth": work.Report("正在验证玩家账号"); continue;
                    case "connection": work.Report("正在准备连接并启动游戏"); continue;
                    case "started":
                        observing = true;
                        _ = ObservePlayer(process);
                        return status;
                }
                Require(process.WaitForExit(5000), "正在处理上一次连接，请稍后重试。");
                return status switch
                {
                    "restored" or "credentials" or "denied" or "expired" => status,
                    "canceled" => throw new OperationCanceledException(),
                    "identityFailed" => throw new HubError("无法核对服务器身份，请确认服务已启动或向房主索取新邀请。"),
                    "busy" => throw new HubError("请先退出游戏并等待连接关闭。"),
                    "game" => throw new HubError("请选择与房间版本匹配的纯净独立版 Game 文件夹。"),
                    "invitation" => throw new HubError("邀请失效或连接失败，请向房主索取新邀请。"),
                    "disabled" => throw new HubError("玩家账号已停用，请联系房主。"),
                    "gateway" => throw new HubError("登录网关暂时无法验证账号，请检查服务状态后重试。"),
                    "restoreFailed" => throw new HubError("连接还原未完成，请退出游戏后在设置中重试。"),
                    "earlyExit" => throw new HubError("游戏启动后立即退出，请查看诊断。"),
                    "lowIntegrity" => throw new HubError("Windows 正以低完整性运行登录组件，无法写入证书或游戏登录文件。请将 Hub 重新解压到普通目录，并确保资料库也位于普通目录。"),
                    "configWriteFailed" => throw new HubError("无法保存登录配置，请检查环境目录的写入权限。"),
                    "certificateInvalid" => throw new HubError("房间证书不可用，请检查系统时间和服务状态。"),
                    "certificateFailed" => throw new HubError("Windows 未能安装或确认本次连接的证书，请核对房间证书和授权结果。"),
                    "hostsConflict" => throw new HubError("Hosts 中已有冲突的 RF4 地址。请先用原登录器还原连接设置，再重试。"),
                    "hostsFailed" => throw new HubError("无法更新或确认 Hosts 映射，请检查 Windows 授权和文件写入权限。"),
                    "dllFailed" => throw new HubError("GameAssembly.dll 检查失败，请在「版本与修复」中检查客户端。"),
                    "modsFailed" => throw new HubError("客户端模组部署失败，请检查模组文件和游戏目录的写入权限。"),
                    "proxyFailed" => throw new HubError("登录代理无法启动，请检查本机 443 端口是否被其他程序占用。"),
                    "sessionWriteFailed" => throw new HubError("无法写入游戏登录文件 Session.dat，请检查当前用户的 AppData 目录及文件权限。"),
                    "processFailed" => throw new HubError("Windows 无法启动 rf4_x64.exe，请检查游戏文件和运行权限。"),
                    "launchFailed" => throw new HubError("启动失败，请检查游戏文件、连接设置和 Windows 授权。"),
                    _ => throw new HubError("登录组件版本不匹配，请重新解压完整的 Hub 安装包。")
                };
            }
        }
        catch (Exception e) when (timeout.IsCancellationRequested && e is OperationCanceledException or IOException or ObjectDisposedException)
        {
            work.Token.ThrowIfCancellationRequested();
            throw new HubError("等待登录组件超时，请稍后重试。");
        }
        finally { if (!observing) process.Dispose(); }
    }

    private async Task ObservePlayer(Process process)
    {
        using (process)
        {
            await process.WaitForExitAsync().ConfigureAwait(false);
            if (process.ExitCode != 0) Interlocked.Exchange(ref restoreWarning, 1);
        }
    }
}
