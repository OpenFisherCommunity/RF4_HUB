using System.Diagnostics;
using System.Text.Json.Nodes;
namespace Rf4Hub;

public sealed partial class Vault
{
    private const string JoinAddress = "127.0.0.1:443";
    private const string JoinEndpoint = "https://" + JoinAddress + "/.well-known/rf4-join.json";

    // Each world supplies configuration, never an executable from a server archive.
    internal void BindLogin(World w, string server, bool managedIdentity = false)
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
            // Keep the previous account hint when rebinding this world.
            foreach (string field in new[] { "language", "system_language", "theme", "accent_color", "account" })
                if (preferences[field] is JsonValue value && value.TryGetValue<string>(out var text) && text.Length <= 256)
                    node[field] = text;
        }
        node["game_path"] = Configuration.GameExe(WorldPath(w.Id));
        node["region"] = w.Setup.Region;
        node["server"] = JoinAddress;
        node["config_url"] = JoinEndpoint;
        node["cert"] = Combine(WorldPath(w.Id), "server", "certs", "server.crt");
        if (managedIdentity) {
            var room = RoomRoot(w.Id);
            var identity = Disk.Read<JsonObject>(Combine(room, "bin", "join.json"), 131072);
            node["config_key"] = identity["config_key"]!.GetValue<string>();
            node["cert"] = Combine(room, "certs", "server.crt");
        }
        Disk.Write(path, node);
    }

    internal ProcessStartInfo LoginCommand(World w)
    {
        var root = WorldPath(w.Id);
        var server = Combine(root, "server");
        var bin = Combine(server, "bin");
        BindLogin(w, server, Directory.Exists(RoomRoot(w.Id)));
        var start = new ProcessStartInfo(UnifiedEntry.LoginPath) { WorkingDirectory = bin, UseShellExecute = false };
        start.ArgumentList.Add("--server");
        start.ArgumentList.Add(JoinAddress);
        ApplyJoinLanguage(start);
        LocalEnvironment(start, w);
        UnifiedEntry.Apply(start, w, root);
        if (State.Preferences.LocalResourcesOnly) start.Environment["RF4_HUB_LOCAL_ONLY"] = "1";
        return start;
    }

    internal string JoinLanguage()
    {
        var language = State.Preferences.Language;
        if (string.IsNullOrEmpty(language))
            language = System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        return language is "zh" or "en" or "fr" or "ru" or "pt" ? language : "zh";
    }

    internal void ApplyJoinLanguage(ProcessStartInfo start)
    {
        start.ArgumentList.Add("--lang");
        start.ArgumentList.Add(JoinLanguage());
    }

    private static void LocalEnvironment(ProcessStartInfo start, World w)
    {
        foreach (var key in start.Environment.Keys.Where(k => k.StartsWith("RF4_", StringComparison.OrdinalIgnoreCase)).ToArray())
            start.Environment.Remove(key);
        if (w.Setup.HasClient)
            start.Environment["RF4_OFCM_PRIVATE_SERVER_ONLY"] = "1";
    }

    public LiveState Login(string id, Work work, bool alreadyChecked = false, string account = "", string ticket = "", string password = "", bool remember = false)
    {
        var w = State.World(id);
        Standalone.RequireLaunch(State.Base(w.Setup.BaseId), Combine(WorldPath(id), "client"));
        if (!alreadyChecked)
            CheckWorld(id, work, false);
        var live = Runtime();
        Require(live.WorldId == id && live.Ready && live.Status != "game", "请等待本环境的服务就绪，再启动游戏。");
        Require(live.Status != "joining", "正在处理上一次连接，请稍后重试。");
        if (!alreadyChecked)
            ActivateAssets(w, work);
        UnifiedEntry.CheckLogin();
        Require(ticket == "" || live.Lan, "房间已关闭，请重新开房。");
        if (w.Setup.HasClient && State.Package(w.Setup.ServerId).Kind=="enhanced")
            Configuration.BindClientIdentity(WorldPath(id));
        var start = LoginCommand(w);
        if (password == "" && ticket == "" && !live.Lan)
        {
            try
            {
                if (SoloLogin(id) is { } saved) (account, password) = (saved.Account, saved.Password);
            }
            catch (Exception e) when (e is HubError or IOException or JsonException or UnauthorizedAccessException)
            { work.Report("无法读取登录收藏，请手动登录。"); }
        }
        if (account == "" && !live.Lan)
            account = Disk.Read<JsonObject>(Combine(start.WorkingDirectory, "join.json"), 131072)["account"]?.GetValue<string>() ?? "";
        var target = new PlayerTarget(id, JoinAddress, "", "", live.Lan);
        return LaunchPlayer(start, target, account, password, ticket, remember, work);
    }
    // A PID alone can be reused. Match start time and executable too, including
    // after Hub restarts. Guest sessions never receive a local ownership record.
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
}
