using System.Text.Json;
using System.Diagnostics;
using Microsoft.Web.WebView2.Core;
using static Rf4Hub.Guard;

namespace Rf4Hub;

internal sealed partial class HubForm
{
    private readonly HubUpdates updates = new(Program.Profile, Application.ProductVersion?.Split('+')[0] ?? "");
    private HubSession session;
    private HubSession NewSession() =>
        new(vault, Chosen, Application.ProductVersion?.Split('+')[0], Program.BesideHub(vault.Root), Program.DefaultRoot);

    private static string Error(Exception e) => e switch
    {
        HubError => e.Message,
        OperationCanceledException => "任务已停止，已完成的备份与下载进度将保留。",
        UnauthorizedAccessException => "文件没有访问权限，请检查是否选中了受保护或被占用的目录。",
        HttpRequestException => "无法连接 GitHub。保留已有资料，可以稍后重试或导入本地文件。",
        FileNotFoundException f => "缺少文件：" + Path.GetFileName(f.FileName),
        DirectoryNotFoundException => "目录已移动，请重新定位。",
        InvalidDataException => "压缩包损坏或格式不支持。",
        IOException => "文件读写失败，请检查可用空间及文件占用。",
        System.ComponentModel.Win32Exception => "无法启动所需的程序，请检查安装路径和权限。",
        JsonException or InvalidOperationException or KeyNotFoundException or ArgumentException => "资料格式不符合要求，检查版本和输入后重试。",
        _ => "操作未完成，请查看本机诊断记录。"
    };
    private object Report(string id)
    {
        var w = vault.State.World(id);
        var rt = vault.Runtime();
        return new
        {
            version = Application.ProductVersion?.Split('+')[0],
            created = Now(),
            negotiation = vault.LatestNegotiation(id),
            diagnostics = vault.Diagnostics(id),
            profile = vault.ExportPlan(w.Setup),
            processes = rt.WorldId == id ? rt.Active : [],
            portsInUse = rt.Conflicts,
            backupCount = vault.State.Backups.Count(x => x.WorldId == id),
            events = vault.State.Events.Where(x => x.WorldId == id).Take(15).Select(x => new { x.Task, x.When, x.State }).ToArray()
        };
    }

    private (string WorldId, object Report)? previewReport;
    private async void Receive(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (terminating || e.Source != Origin + "/index.html")
            return;
        string request = "", action = "", world = "";
        bool started = false;
        try
        {
            var message = e.WebMessageAsJson;
            Require(message.Length < 6 << 20, "请求过大。");
            using var doc = JsonDocument.Parse(message);
            var root = doc.RootElement;
            request = root.GetProperty("id").GetString()!;
            action = root.GetProperty("action").GetString()!;
            var a = root.GetProperty("args");
            string Text(string key, string def = "") => a.TryGetProperty(key, out var x) ? x.GetString() ?? def : def;
            bool Flag(string key) => a.TryGetProperty(key, out var x) && x.GetBoolean();
            T Read<T>(string key) => a.GetProperty(key).Deserialize<T>(Disk.Json) ?? throw new HubError("请求信息不完整。");
            world = Text("id");
            string id = world;
            var token = request;
            void Result(object? value) => Send(new
            {
                type = "result",
                id = token,
                result = value
            });
            if (action == "cancel")
            {
                operation?.Cancel();
                Result(true);
                return;
            }
            bool localResources = vault.State.Preferences.LocalResourcesOnly;
            if (action == "settings" && Read<Preferences>("prefs").LocalResourcesOnly && !localResources)
            {
                Require(!checkingUpdate && backgroundStop == null, "请先等待当前任务完成。");
                Require(!vault.Runtime().Busy, "请先关闭当前环境、游戏或登录窗口。");
            }
            if (localResources && (action is "hubUpdates" or "hubBackground" || action == "installHub" && Text("path") == ""))
                throw new HubError("已启用仅使用本地资源。请导入本地包，或在设置中关闭此选项。");
            if (action == "hubUpdates")
            {
                bool manual = Flag("manual");
                if (!manual && !vault.State.Preferences.CheckUpdates) { Result(null); return; }
                var lookup = await CheckUpdate(manual);
                if (!terminating) Result(lookup);
                return;
            }
            if (action=="hubResult") { Result(LastUpdate()); return; }
            if (action=="hubBackground")
            {
                var ready=await StageBackground(Text("version"));
                if (!terminating) Result(ready);
                return;
            }
            Require(operation == null, "请先等待当前任务完成。");
            switch (action)
            {
                case "hubFile":
                    UpdateIdle();
                    var local=Pick("zip");
                    Result(local==null?null:new { path=local, version=updates.LocalVersion(local) });
                    return;
                case "editionImpact":
                    Result(Read<EditionImpact>("draft").Disabled());
                    return;
                case "pick":
                    Result(Pick(Text("kind")));
                    return;
                case "pickPortrait":
                    Result(PickPortrait());
                    return;
                case "readPortrait":
                    Result(ReadPortrait(Text("key")));
                    return;
                case "importTheme":
                    var bundle = Text("kind") == "bundle";
                    using (var picker = new OpenFileDialog {
                        Filter = bundle ? "RF4 Hub |*.rf4theme" : "JSON |*.json",
                        CheckFileExists = true
                    })
                    {
                        if (picker.ShowDialog(this) != DialogResult.OK) Result(null);
                        else
                        {
                            Require(Path.GetExtension(picker.FileName).Equals(bundle ? ".rf4theme" : ".json",
                                StringComparison.OrdinalIgnoreCase), "无法导入主题");
                            if (bundle) Result(new { bundle = ThemeBundle.Read(picker.FileName) });
                            else Result(Disk.Read<JsonElement>(picker.FileName, 64 << 10));
                        }
                    }
                    return;
                case "exportBundle":
                    using (var save = new SaveFileDialog { Filter = "RF4 Hub |*.rf4theme", DefaultExt = "rf4theme",
                        FileName = "theme.rf4theme", OverwritePrompt = true })
                    {
                        if (save.ShowDialog(this) != DialogResult.OK) { Result(false); return; }
                        Require(!Disk.Inside(vault.Root, save.FileName) &&
                            Path.GetExtension(save.FileName).Equals(".rf4theme", StringComparison.OrdinalIgnoreCase),
                            "请在资料库外保存为 .rf4theme 文件。");
                        ThemeBundle.Write(save.FileName, Read<Dictionary<string,string>>("files"));
                        Result(true);
                    }
                    return;
                case "exportTheme":
                    var design = (vault.State.Preferences.LocalThemes ?? []).Single(item =>
                        item.GetProperty("id").GetString() == id);
                    Result(SaveAs(design, false, theme: true));
                    return;
                case "profile":
                    Result(SaveAs(vault.ExportPlan(vault.State.World(id).Setup, Flag("settings")), true));
                    return;
                case "report":
                    previewReport = (id, Report(id));
                    Result(previewReport.Value.Report);
                    return;
                case "copyFeedback":
                    var feedback = Text("feedback");
                    Require(feedback.Length is > 0 and <= 24000, "反馈摘要过长，请改用导出。");
                    Clipboard.SetText(feedback);
                    Result(true);
                    return;
                case "exportReport":
                    Require(previewReport?.WorldId == id, "请先预览诊断摘要。");
                    Result(SaveAs(previewReport!.Value.Report, false));
                    return;
                case "negotiation":
                    Result(vault.LatestNegotiation(id));
                    return;
                case "focusLogin":
                    vault.FocusLogin(id);
                    Result(true);
                    return;
                case "returnGame":
                    vault.ReturnToGame(id);
                    Result(true);
                    return;
                case "modAdmin":
                case "admin":
                    bool modAdmin = action == "modAdmin";
                    operation = new CancellationTokenSource();
                    started = true;
                    var snapshot = await vault.Controller(id, operation.Token);
                    Require(snapshot.PathMatches && snapshot.RegionMatches && snapshot.AdminReady,
                        "请等待本环境的管理后台就绪，并确认控制中心的路径和区域。");
                    Require(!modAdmin || snapshot.Mods != null, "MOD 后台暂不可用，请刷新服务状态。");
                    if (adminWindow is { IsDisposed: false } panel && panel.WorldId == id && panel.IsMod == modAdmin)
                    {
                        if (panel.WindowState == FormWindowState.Minimized)
                            panel.WindowState = FormWindowState.Normal;
                        panel.Activate();
                    }
                    else
                    {
                        adminWindow?.Close();
                        adminWindow = new AdminWindow(vault.State.World(id), () => vault.Focus(id), modAdmin ? vault.ModCertificate(id) : null, UiText);
                        adminWindow.Show(this);
                    }
                    Result(true);
                    return;
                case "focus":
                    vault.Focus(id);
                    Result(true);
                    return;
                case "open":
                    string target = Text("kind") switch
                    {
                        "library" => vault.Root,
                        "world" => vault.WorldPath(vault.State.World(id).Id),
                        "logs" => Path.Combine(vault.WorldPath(vault.State.World(id).Id), "server", "logs"),
                        "recovery" => Path.Combine(vault.Root, "recovery"),
                        "reports" => Path.Combine(vault.Root, "reports"),
                        "client" => Path.Combine(vault.WorldPath(vault.State.World(id).Id), "client"),
                        "server" => Path.Combine(vault.WorldPath(vault.State.World(id).Id), "server"),
                        "community" => vault.State.Community.Single(x => x.Id == id).Repo,
                        "hubReleases" => HubUpdates.Releases,
                        "ofcm" => "https://github.com/OpenFisherCommunity/OFCM",
                        "compatibility" => Path.Combine(AppContext.BaseDirectory, "docs", "unified-entry.md"),
                        "ss" => "https://github.com/OpenFisherCommunity/rf4_server_simulator/releases",
                        _ => throw new HubError("未知入口。")
                    };
                    Require(!localResources || !Vault.ValidRepo(target), "已启用仅使用本地资源。请导入本地包，或在设置中关闭此选项。");
                    Require(Vault.ValidRepo(target) || Directory.Exists(target) || File.Exists(target), "该目录还未生成。");
                    Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
                    Result(true);
                    return;
                case "switchRoot":
                    bool existingOnly = Flag("existingOnly");
                    var path = Flag("beside") ? Program.DefaultRoot : Chosen(Text("path"));
                    if (!existingOnly && !Flag("beside") && !Program.BesideHub(path) && !File.Exists(Path.Combine(path, ".hub")))
                        path = Path.Combine(path, "RF4 Hub Library");
                    if (!CI.Equals(vault.Root, path))
                    {
                        Require(vault.Runtime().WorldId == null, "请先关闭当前资料库中的游戏及服务。");
                        Require(!Disk.Inside(vault.Root, path) && !Disk.Inside(path, vault.Root), "新旧资料库不能相互嵌套。");
                        var replacement = new Vault(path, existingOnly);
                        try
                        {
                            Program.SaveLocation(replacement.Root);
                        }
                        catch { replacement.Dispose(); throw; }
                        adminWindow?.Close();
                        vault.Dispose();
                        StopBackground();
                        vault = replacement;
                        picks.Clear();
                        previewReport = null;
                        session = NewSession();
                        liveJson = null;
                        previousLive = null;
                    }
                    Result(session.Model());
                    return;
            }
            operation = new CancellationTokenSource();
            started = true;
            var progress = new Progress<ProgressUpdate>(p =>
            {
                if (!terminating && operation != null)
                    Send(new
                    {
                        type = "progress",
                        id = token,
                        data = p
                    });
            });
            var work = new Work(((IProgress<ProgressUpdate>)progress).Report, operation.Token);
            if (action=="installHub")
            {
                installingHub=true;
                try { await InstallUpdate(Text("version"),Text("path")==""?null:Chosen(Text("path")),work); }
                finally { installingHub=false; }
                return;
            }
            var result = await Task.Run(() => session.Execute(action, a, work));
            if (action=="settings" && !AutoInstall) StopBackground();
            Result(result);
        }
        catch (Exception ex)
        {
            if (started && action!="installHub")
            {
                try
                {
                    vault.Reload();
                    if (action is not ("state" or "plan" or "resolve"))
                    {
                        if (action == "verify" && ex is not OperationCanceledException && vault.State.Worlds.Find(x => x.Id == world) is { } failed)
                            vault.State.Worlds[vault.State.Worlds.IndexOf(failed)] = failed with
                            {
                                Problem = Error(ex)
                            };
                        vault.Commit(action, Error(ex), world, ex is OperationCanceledException ? "cancelled" : "error");
                    }
                    File.WriteAllText(Path.Combine(vault.Root, "reports", "last-error.log"),
                        $"{DateTime.Now:O} {action} {ex.GetType().Name}\n{ex.StackTrace}");
                }
                catch (IOException) { }
            }
            Send(new
            {
                type = "error",
                id = request,
                error = Error(ex)
            });
        }
        finally
        {
            if (started)
            {
                operation?.Dispose();
                operation=null;
                if (restartForUpdate)
                {
                    Close();
                    if (!terminating) Send(new { type="error", id=request, error="无法启动更新程序。" });
                }
            }
        }
    }
}
