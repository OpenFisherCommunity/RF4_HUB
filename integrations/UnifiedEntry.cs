using System.Diagnostics;
using System.Net;

namespace Rf4Hub;

internal static class UnifiedEntry
{
    internal static void Apply(ProcessStartInfo start, World world, string root)
    {
        start.Environment["RF4_HUB_MANAGED"] = "1";
        start.Environment["RF4_HUB_WORLD_ID"] = world.Id;
        start.Environment["RF4_HUB_WORLD_ROOT"] = root;
        start.Environment["RF4_HUB_SURFACE"] = "hub";
    }

    // Only the explicitly selected session inherits these gateway overrides.
    // rf4ss filters non-LAN peers. Admin, metrics and the tunnel stay on loopback.
    internal static void HostLan(ProcessStartInfo start)
    {
        start.Environment["RF4_GATEWAY_LOGIN_ADDR"] = "0.0.0.0:443";
        start.Environment["RF4_GATEWAY_REALTIME_ADDR"] = "0.0.0.0:9341";
        start.Environment["RF4_GATEWAY_ADVERTISE_HOST"] = "auto";
        start.Environment["RF4_GATEWAY_PIN_ADVERTISE_HOST"] = "false";
        start.Environment["RF4_GATEWAY_LOGIN_PASSWORD"] = "";
        start.Environment["RF4_GATEWAY_PLAYER_REGISTER"] = "false";
    }

    internal static string LauncherPath => Combine(AppContext.BaseDirectory, "compatibility", "bin", "launcher.exe");
    internal static string SupervisorPath(string root) => Combine(root, "hub-runtime", "launcher.exe");

    // Keep ownership by world path (including after a Hub restart), without replacing
    // the service archive's indexed launcher or executing an old automatic updater.
    internal static ProcessStartInfo Supervisor(string root, string source, Work work)
    {
        var server = Combine(root, "server");
        var exe = SupervisorPath(root);
        Disk.NoLinks(source);
        Disk.NoLinks(exe);
        Require(File.Exists(source), "缺少 Hub 服务组件，请重新解压完整桌面包。");
        Directory.CreateDirectory(GetDirectoryName(exe)!);
        using var locked = File.OpenRead(source);
        var digest = Disk.Sha(source);
        if (!File.Exists(exe) || Disk.Sha(exe) != digest)
        {
            var temp = exe + "." + Guid.NewGuid().ToString("N");
            try
            {
                Require(Disk.Transfer(source, temp, "launcher.exe", work).Sha256 == digest,
                    "服务版本已变化，请重新检查。");
                File.Move(temp, exe, true);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
        var start = new ProcessStartInfo(exe) { WorkingDirectory = server, UseShellExecute = false, CreateNoWindow = true };
        // Old components reject this flag before starting any services.
        start.ArgumentList.Add("-hub-managed");
        start.ArgumentList.Add("-bin-dir");
        start.ArgumentList.Add(Combine(server, "bin"));
        return start;
    }

    internal static string LoginPath => Combine(AppContext.BaseDirectory, "compatibility", "bin", "join.exe");

    internal static bool LoginReady()
    {
        try { CheckLogin(); return true; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or HubError) { return false; }
    }

    internal static void CheckLogin()
    {
        Disk.NoLinks(LoginPath);
        Require(File.Exists(LoginPath), "缺少登录组件 compatibility/bin/join.exe。请检查安全软件的隔离记录，并核对 RF4 Hub 安装包。");
    }

    internal static bool LanAddress(IPAddress ip) => ip.GetAddressBytes() switch
    {
        [10 or 25 or 26, _, _, _] or [192, 168, _, _] or [172, >= 16 and <= 31, _, _] or
        [100, >= 64 and <= 127, _, _] or [198, 18 or 19, _, _] or [169, 254, _, _] => true,
        _ => false
    };

    internal static bool PublicKey(string key) =>
        key.Length == 44 && Convert.TryFromBase64String(key, new byte[32], out var size) && size == 32;

    internal static ProcessStartInfo GuestCommand(string invitation = "")
    {
        var start = new ProcessStartInfo(LoginPath) { WorkingDirectory = GetDirectoryName(LoginPath)!, UseShellExecute = false };
        foreach (var key in start.Environment.Keys.Where(k => k.StartsWith("RF4_", StringComparison.OrdinalIgnoreCase)).ToArray())
            start.Environment.Remove(key);
        start.Environment["RF4_HUB_MANAGED"] = "1";
        start.Environment["RF4_HUB_SURFACE"] = "lan";
        if (!string.IsNullOrWhiteSpace(invitation))
        {
            var parts = invitation.Trim().Split('|');
            Require(parts.Length == 2 && PublicKey(parts[1]) &&
                IPEndPoint.TryParse(parts[0], out var endpoint) && endpoint.Port > 0 &&
                LanAddress(endpoint.Address) && endpoint.ToString() == parts[0], "请粘贴房主提供的完整局域网邀请。");
            start.ArgumentList.Add("--server");
            start.ArgumentList.Add(parts[0]);
            start.ArgumentList.Add("--config-key");
            start.ArgumentList.Add(parts[1]);
        }
        return start;
    }
}
