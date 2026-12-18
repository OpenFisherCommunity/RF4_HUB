using System.Diagnostics;
using System.Net.NetworkInformation;

namespace Rf4Hub;

internal sealed record Running(string Name, int Id, string? Path, DateTime? Started);
public sealed partial class Vault
{
    private static readonly int[] DefaultPorts = [443, 7515, 9341, 9401, 9500, 9501, 9502, 9503, 8080];
    private static IEnumerable<Running> Processes()
    {
        foreach (string name in new[] { "rf4_x64", "launcher", "join", "gameserver", "gateway", "admin", "seed" })
        {
            foreach (var p in Process.GetProcessesByName(name))
            {
                using (p)
                {
                    string? path;
                    DateTime? started = null;
                    try
                    {
                        path = p.MainModule?.FileName;
                        if (name is "rf4_x64" or "join")
                            started = p.StartTime.ToUniversalTime();
                    }
                    catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
                    {
                        path = null;
                    }
                    if (name is "launcher" or "join" && path != null && !CI.Equals(path, UnifiedEntry.LoginPath) &&
                        !(name == "launcher" && CI.Equals(GetFileName(GetDirectoryName(path)), "hub-runtime")) &&
                        !File.Exists(Combine(GetDirectoryName(path)!, "gateway.exe")))
                        continue;
                    yield return new(name, p.Id, path, started);
                }
            }
        }
    }
    internal static void EnsurePathIdle(string root)
    {
        foreach (var p in Processes())
            Require(p.Path != null && !CI.Equals(p.Path, UnifiedEntry.LoginPath) && !Disk.Inside(root, p.Path), "请在 RF4 Hub 关闭当前环境后重试。");
    }
    private void EnsureOffline(string id) => EnsurePathIdle(WorldPath(id));
    public LiveState Runtime()
    {
        var active = Processes().ToList();
        var listeners = IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners();
        var all = listeners.Select(x => x.Port).ToHashSet();
        var conflicts = DefaultPorts.Where(all.Contains).ToArray();
        var owned = active.Select(p => (Process: p, World: LoginOwner(p))).FirstOrDefault(x => x.World != null);
        var id = owned.World ?? State.Worlds.OrderByDescending(x => x.LastRun).FirstOrDefault(w =>
            active.Any(p => p.Path != null && Disk.Inside(WorldPath(w.Id), p.Path)))?.Id;
        var current = id == null ? [] : active.Where(p => p == owned.Process || p.Path != null && Disk.Inside(WorldPath(id), p.Path)).ToArray();
        bool launcher = current.Any(p => p.Name == "launcher");
        bool joining = current.Any(p => p.Name == "join");
        var since = current.FirstOrDefault(p => p.Name == "rf4_x64")?.Started;
        bool running = since.HasValue;
        bool external = active.Any(p => p.Name is "rf4_x64" or "join" or "launcher");
        string status = running ? "game" : joining ? "joining" : launcher ? "launcher" : id != null ? "service" : external || conflicts.Length != 0 ? "occupied" : "idle";
        return new(id, status, status != "idle", current.Select(x => x.Name).ToArray(), conflicts,
            launcher && all.Contains(9500) ? "http://127.0.0.1:9500/" : null,
            launcher && all.Contains(9500) && current.Any(x => x.Name == "admin") && current.Any(x => x.Name == "gateway") && current.Any(x => x.Name == "gameserver") && all.Contains(443) && all.Contains(9341),
            since, since.HasValue && DateTime.UtcNow - since.Value < TimeSpan.FromSeconds(12),
            active.Count(p => p.Name == "rf4_x64") == (running ? 1 : 0))
            { Lan = launcher && LanListening(listeners) };
    }
    private static bool LanListening(System.Net.IPEndPoint[] listeners) =>
        new[] {443, 9341}.All(port => listeners.Any(x => x.Port == port && (x.Address.Equals(System.Net.IPAddress.Any) || x.Address.Equals(System.Net.IPAddress.IPv6Any))));

    internal string[] LanInvitations(string id)
    {
        var live = Runtime();
        Require(live.WorldId == id && live.Ready, "请先开启局域网服务。");
        Require(live.Lan,
            "当前仅开启本机服务。请关闭环境后选择「作为房主」。");
        var package = State.Package(State.World(id).Setup.ServerId);
        var file = Combine(PackagePath(package.Id), "bin", "join.json");
        Disk.NoLinks(file);
        var key = Disk.Read<System.Text.Json.Nodes.JsonObject>(file, 131072)["config_key"]?.GetValue<string>() ?? "";
        Require(UnifiedEntry.PublicKey(key), "服务包缺少联机配置公钥。");
        return NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up)
            .SelectMany(n => n.GetIPProperties().UnicastAddresses).Select(a => a.Address)
            .Where(UnifiedEntry.LanAddress).Select(a => $"{a}:443|{key}").Distinct().ToArray();
    }

    public void JoinLan(string invitation)
    {
        var start = UnifiedEntry.GuestCommand(invitation);
        if (State.Preferences.LocalResourcesOnly) start.Environment["RF4_HUB_LOCAL_ONLY"] = "1";
        UnifiedEntry.CheckLogin();
        Require(!Runtime().Busy, "请先关闭当前环境、游戏或登录窗口，再加入朋友的游戏。");
        using var process = Process.Start(start) ?? throw new HubError("无法打开局域网登录窗口。");
    }

    public LiveState Start(string id, Work work) => StartEnvironment(id, work, true);
    internal LiveState StartEnvironment(string id, Work work, bool openLogin, bool hostLan = false)
    {
        var w = State.World(id);
        Require(!w.Archived, "请先取消归档。");
        Standalone.RequireLaunch(State.Base(w.Setup.BaseId), Combine(WorldPath(id), "client"));
        var current = Runtime();
        if (hostLan)
        {
            Require(!current.Busy, "请先关闭当前环境，再开启局域网联机。");
            Require(State.Package(w.Setup.ServerId).Kind == "server" && !w.Setup.HasClient &&
                !w.Setup.Mods.Any(m => m.Enabled) && !HasModDrift(w),
                "请使用纯净环境进行局域网联机，增强组件仅供本机使用。");
        }
        if (current.WorldId == id && current.Panel != null && !current.Ready)
            return AwaitServices(w, work, openLogin, null);
        Require(!current.Busy, current.WorldId == id ? "该环境已启动。" : "已有游戏或服务占用本机端口，请先在 RF4 Hub 停止当前环境再切换。");
        UnifiedEntry.CheckLogin();
        var bin = Combine(WorldPath(id), "server", "bin");
        foreach (var name in new[] { "launcher.exe", "gateway.exe", "gameserver.exe", "admin.exe", "seed.exe" })
            Require(File.Exists(Combine(bin, name)), $"当前环境缺少 {name}。请检查安全软件的隔离记录，并核对服务包完整性。");
        Configuration.Rebase(WorldPath(id), w.Setup, State.Package(w.Setup.ServerId).Kind == "enhanced", AllowedApis(w.Setup));
        CheckWorld(id, work, false);
        var root = WorldPath(id);
        string server = Combine(root, "server");
        var start = UnifiedEntry.Supervisor(root, UnifiedEntry.LauncherPath, work);
        ActivateAssets(w, work);
        start.ArgumentList.Add("-config");
        start.ArgumentList.Add("config.yaml");
        start.ArgumentList.Add("-panel-addr");
        start.ArgumentList.Add("127.0.0.1:9500");
        start.ArgumentList.Add("-no-browser");
        LocalEnvironment(start, w);
        UnifiedEntry.Apply(start, w, root);
        if (hostLan) UnifiedEntry.HostLan(start);
        BindLogin(w, server);
        work.Report("RF4 Hub 正在启动本地服务");
        var log = LauncherLog(w);
        var offset = File.Exists(log) ? new FileInfo(log).Length : 0;
        BeginDiagnostics(w);
        using var process = Process.Start(start) ?? throw new HubError("RF4 Hub 服务启动失败。");
        if (process.WaitForExit(550))
            throw new HubError("RF4 Hub 服务提前退出，请在诊断中检查配置和端口。");
        Commit("启动 RF4 Hub 服务", w.Name, id);
        return AwaitServices(w, work, openLogin, offset);
    }
    public void RememberGame(LiveState current)
    {
        if (current.Status != "game" || current.Launching || current.WorldId == null)
            return;
        var w = State.World(current.WorldId);
        State.Worlds[State.Worlds.IndexOf(w)] = w with
        {
            LastRun = current.GameSince?.ToString("O") ?? Now()
        };
        Commit("游戏进程持续运行", w.Name, w.Id);
    }
    public void Focus(string id)
    {
        var actual = Runtime();
        Require(actual.WorldId == id && actual.Panel != null, "RF4 Hub 服务暂未就绪。");
        Process.Start(new ProcessStartInfo("http://127.0.0.1:9500/") { UseShellExecute = true });
    }
}
