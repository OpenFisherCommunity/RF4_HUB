using System.Diagnostics;
using System.Text.Json.Nodes;
namespace Rf4Hub;

public sealed partial class Vault
{
    private const string JoinAddress = "127.0.0.1:443";
    private const string JoinEndpoint = "https://" + JoinAddress + "/.well-known/rf4-join.json";

    // Only the desktop login program runs. Each world supplies its own
    // configuration, never an executable from an older server archive.
    internal void BindLogin(World w, string server)
    {
        var package = State.Package(w.Setup.ServerId);
        var index = Index("packages", package.Id);
        var join = index.Where(f => f.Path == "bin/join.json").ToList();
        Require(join.Count == 1 && Disk.Digest(index) == package.Digest, "服务包缺少登录配置或版本信息。");
        VerifyFiles(PackagePath(package.Id), join, new(), "核对登录配置");
        var path = Combine(server, "bin", "join.json");
        Disk.NoLinks(path);
        var node = Disk.Read<JsonObject>(Combine(PackagePath(package.Id), "bin", "join.json"), 131072);
        if (File.Exists(path))
        {
            var preferences = Disk.Read<JsonObject>(path, 131072);
            // Preserve login-window preferences while Hub owns environment
            // preferences; never read or supply a password for the user.
            foreach (string field in new[] { "language", "system_language", "theme", "accent_color", "account" })
                if (preferences[field] is JsonValue value && value.TryGetValue<string>(out var text) && text.Length <= 256)
                    node[field] = text;
        }
        node["game_path"] = Configuration.GameExe(WorldPath(w.Id));
        node["region"] = w.Setup.Region;
        node["server"] = JoinAddress;
        node["config_url"] = JoinEndpoint;
        node["cert"] = Combine(WorldPath(w.Id), "server", "certs", "server.crt");
        Disk.Write(path, node);
    }

    internal ProcessStartInfo LoginCommand(World w)
    {
        var root = WorldPath(w.Id);
        var server = Combine(root, "server");
        var bin = Combine(server, "bin");
        BindLogin(w, server);
        var start = new ProcessStartInfo(UnifiedEntry.LoginPath) { WorkingDirectory = bin, UseShellExecute = false };
        start.ArgumentList.Add("--server");
        start.ArgumentList.Add(JoinAddress);
        start.ArgumentList.Add("--region");
        start.ArgumentList.Add(w.Setup.Region);
        LocalEnvironment(start, w);
        UnifiedEntry.Apply(start, w, root);
        if (State.Preferences.LocalResourcesOnly) start.Environment["RF4_HUB_LOCAL_ONLY"] = "1";
        return start;
    }
    private static void LocalEnvironment(ProcessStartInfo start, World w)
    {
        foreach (var key in start.Environment.Keys.Where(k => k.StartsWith("RF4_", StringComparison.OrdinalIgnoreCase)).ToArray())
            start.Environment.Remove(key);
        if (w.Setup.HasClient)
            start.Environment["RF4_OFCM_PRIVATE_SERVER_ONLY"] = "1";
    }

    public LiveState Login(string id, Work work, bool alreadyChecked = false)
    {
        var w = State.World(id);
        Standalone.RequireLaunch(State.Base(w.Setup.BaseId), Combine(WorldPath(id), "client"));
        if (!alreadyChecked)
            CheckWorld(id, work, false);
        var live = Runtime();
        Require(live.WorldId == id && live.Ready && live.Status != "game", "请等待本环境的服务就绪，再启动游戏。");
        if (live.Status == "joining")
        {
            FocusLogin(id);
            return live;
        }
        if (!alreadyChecked)
            ActivateAssets(w, work);
        UnifiedEntry.CheckLogin();
        var start = LoginCommand(w);
        work.Report("RF4 Hub 正在打开登录窗口");
        using var process = Process.Start(start) ?? throw new HubError("无法打开 RF4 Hub 登录窗口。");
        if (process.WaitForExit(400))
            throw new HubError("登录窗口提前退出，请返回 Hub 查看服务状态和诊断。");
        Disk.NoLinks(LoginRecord);
        Disk.Write(LoginRecord, new LocalLogin(id, process.Id, process.StartTime.ToUniversalTime().Ticks));
        Commit("打开 RF4 Hub 登录窗口", w.Name, id);
        return Runtime();
    }
    // A PID alone can be reused. Match start time and executable too, including
    // after Hub restarts. Guest windows never receive a local ownership record.
    private sealed record LocalLogin(string World, int Pid, long Started);
    private string LoginRecord => Combine(Root, "reports", "local-login.json");
    internal string? LoginOwner(Running p)
    {
        if (p.Name != "join" || !CI.Equals(p.Path, UnifiedEntry.LoginPath) || !File.Exists(LoginRecord))
            return null;
        try
        {
            Disk.NoLinks(LoginRecord);
            var saved = Disk.Read<LocalLogin>(LoginRecord, 2048);
            if (saved.Pid == p.Id && saved.Started == p.Started?.Ticks && State.Worlds.Any(w => w.Id == saved.World))
                return saved.World;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or HubError) { }
        return null;
    }
    public void FocusLogin(string id)
    {
        var exe = Combine(WorldPath(State.World(id).Id), "server", "bin", "join.exe");
        foreach (var item in Processes().Where(x => x.Name == "join" && (CI.Equals(x.Path, exe) || LoginOwner(x) == id)))
        {
            using var p = Process.GetProcessById(item.Id);
            if (!CI.Equals(p.MainModule?.FileName, item.Path) || p.StartTime.ToUniversalTime() != item.Started || p.MainWindowHandle == IntPtr.Zero)
                continue;
            if (IsIconic(p.MainWindowHandle))
                ShowWindowAsync(p.MainWindowHandle, 9);
            SetForegroundWindow(p.MainWindowHandle);
            return;
        }
        throw new HubError("登录窗口正在初始化，请稍后重试。");
    }
}
