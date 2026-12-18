using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace Rf4Hub;

public sealed partial class Vault
{
    private string LauncherLog(World w)
    {
        var path = Combine(WorldPath(w.Id), "server", "logs", "launcher.log");
        Disk.NoLinks(path);
        return path;
    }

    // The compatibility service stops before StartAll if seed rejects an existing overlay table.
    // Switching back to stock keeps the same save, including the overlay's metadata.
    private bool KnownOverlayRestart(World w, long? offset)
    {
        var pkg = State.Package(w.Setup.ServerId);
        var supported = pkg.Kind switch
        {
            "server" => pkg.Version == EnhancedSourceVersion,
            "enhanced" => pkg.Version == EnhancedBuild,
            _ => false
        };
        if (!supported || !HasSave(w.Id))
            return false;
        var path = LauncherLog(w);
        if (!File.Exists(path))
            return false;
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        file.Position = Math.Max(file.Length - 65536, offset is > 0 && offset <= file.Length ? offset.Value : 0);
        using var reader = new StreamReader(file);
        var tail = reader.ReadToEnd();
        var init = tail.LastIndexOf("正在初始化 rf4ss 数据库", StringComparison.Ordinal);
        if (init < 0)
            return false;
        var latest = tail[init..].Replace("\\\"", "\"");
        return latest.Contains("表归属校验失败: 发现未登记归属的表 \"ofcm_schema_migrations\"") &&
            latest.Contains("seed.exe 初始化失败: exit status 1");
    }

    private LiveState AwaitServices(World w, Work work, bool openLogin, long? offset)
    {
        work.Report("等待游戏服务、登录网关和管理后台");
        var requested = false;
        var id = w.Id;
        for (var attempt = 0; attempt < 100; attempt++)
        {
            work.Token.ThrowIfCancellationRequested();
            var state = Runtime();
            Require(state.WorldId == id && state.Active.Contains("launcher"), "Hub 服务提前退出，请检查服务端日志。");
            if (state.Panel != null)
            {
                ControlSummary info;
                try
                {
                    info = Controller(id, work.Token).GetAwaiter().GetResult();
                }
                catch (HubError) when (attempt < 5) { work.Token.WaitHandle.WaitOne(400); continue; }
                Require(info.PathMatches && info.RegionMatches, "控制中心指向其他客户端，已停止启动。");
                if (state.Ready && info.AdminReady && info.Services.Length == 3 &&
                    info.Services.All(x => x.State == "running" && Processes().Any(p => p.Id == x.Pid &&
                        CI.Equals(p.Path, Combine(WorldPath(id), "server", "bin", x.Name + ".exe")))))
                    return openLogin && state.Status != "game" ? Login(id, work, offset.HasValue) : state;

                if (!requested && info.Services.Length == 3 && !state.Active.Contains("seed"))
                {
                    var retry = info.SeedFailed && KnownOverlayRestart(w, offset);
                    if (info.SeedFailed && !retry)
                        throw new HubError("存档初始化失败，已暂停启动。请查看服务端日志中的 seed.exe 错误。");
                    if (retry || (offset == null && !info.HasError && info.Services.Any(x => x.State == "stopped")))
                    {
                        work.Report(retry ? "保留已有存档，正在按当前配置启动服务" : "正在补齐本环境的服务");
                        try
                        {
                            using var response = LocalController.PostAsync("http://127.0.0.1:9500/api/start", null, work.Token).GetAwaiter().GetResult();
                            Require(response.IsSuccessStatusCode, "控制中心启动服务失败，请查看服务状态。");
                        }
                        catch (TaskCanceledException) when (!work.Token.IsCancellationRequested)
                        {
                            // The supervisor may still be starting services. Poll instead of posting twice.
                        }
                        catch (HttpRequestException) { throw new HubError("控制中心连接已中断，请检查服务状态。"); }
                        requested = true;
                        Commit(retry ? "沿用增强版存档启动" : "补齐服务", w.Name, id);
                    }
                }
            }
            work.Token.WaitHandle.WaitOne(450);
        }
        throw new HubError("本地服务尚未全部就绪。可从「服务状态」查看失败项，或关闭环境后重试。");
    }

    private delegate bool VisitWindow(IntPtr hwnd, IntPtr data);
    [DllImport("user32.dll")]
    private static extern bool EnumWindows(VisitWindow visit, IntPtr data);
    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hwnd, StringBuilder name, int count);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool PostMessage(IntPtr hwnd, uint msg, IntPtr w, IntPtr l);

    // getlantern/systray v1.2.2 implements Quit via WM_CLOSE on its hidden window.
    private static bool CloseTray(Process process)
    {
        bool sent = false;
        EnumWindows((hwnd, _) =>
        {
            GetWindowThreadProcessId(hwnd, out var pid);
            if (pid != process.Id || process.HasExited)
                return true;
            var name = new StringBuilder(128);
            GetClassName(hwnd, name, name.Capacity);
            if (name.ToString() == "SystrayClass")
                sent = PostMessage(hwnd, 0x0010, IntPtr.Zero, IntPtr.Zero);
            return !sent;
        }, IntPtr.Zero);
        return sent;
    }

    public LiveState StopEnvironment(string id, Work work)
    {
        var world = State.World(id);
        var root = WorldPath(id);
        var bin = Combine(root, "server", "bin");
        Require(Runtime().WorldId == id, "此环境已经关闭或运行环境已变化。");
        void Close(string exe, string title, bool tray = false)
        {
            foreach (var item in Processes().Where(p => CI.Equals(p.Path, exe) &&
                (!CI.Equals(exe, UnifiedEntry.LoginPath) || LoginOwner(p) == id)).ToArray())
            {
                work.Token.ThrowIfCancellationRequested();
                work.Report("正在关闭" + title);
                try
                {
                    using var process = Process.GetProcessById(item.Id);
                    if (process.HasExited || !CI.Equals(process.MainModule?.FileName, exe) ||
                        item.Started.HasValue && process.StartTime.ToUniversalTime() != item.Started)
                        continue;
                    bool sent = tray ? CloseTray(process) : process.CloseMainWindow();
                    Require(process.HasExited || (sent && process.WaitForExit(25000)),
                        title + "还在运行，请完成保存或退出确认，再关闭环境。");
                }
                catch (ArgumentException) { /* already exited */ }
                catch (InvalidOperationException) when (!Processes().Any(p => CI.Equals(p.Path, exe))) { }
            }
        }
        CaptureDiagnostics(Runtime());
        Close(Configuration.GameExe(root), "游戏");
        Close(UnifiedEntry.LoginPath, "登录器");
        Close(Combine(bin, "join.exe"), "旧版登录器");
        Require(!Processes().Any(p => p.Path != null && Disk.Inside(root, p.Path) &&
            p.Name is "rf4_x64" or "join" or "seed"), "游戏或初始化程序仍在运行，请稍后再试。");
        Close(UnifiedEntry.SupervisorPath(root), "控制中心和本地服务", true);
        Close(Combine(bin, "launcher.exe"), "控制中心和本地服务", true);
        for (int i = 0; i < 40 && Runtime().WorldId == id; i++)
            Thread.Sleep(250);
        EnsureOffline(id);
        if (State.ResourceWorld == id)
            ReturnAssets();
        Commit("关闭环境", world.Name, id);
        var stopped = Runtime();
        CaptureDiagnostics(stopped);
        return stopped;
    }
}
