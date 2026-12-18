namespace Rf4Hub;

// All previews and scan handles belong to one library session. The host supplies
// the system picker capability, never a generic filesystem command.
public sealed class HubSession(Vault vault, Func<string, string> Chosen, string? version, bool portable, string beside)
{
    private ScanResult? lastScan;
    private ServerSource? serverCheck;
    private FirstPlayPlan? firstPlay;
    private (Vault Vault,string Id,ChangeSet Plan)? preview;
    private (Vault Vault, TransferRequest Request, string Stamp)? transferPreview;
    public object Model(bool withThemes = true)
    {
        var db = vault.State;
        var current = vault.Runtime();
        var saveIds = db.Worlds.Where(x => vault.HasSave(x.Id)).Select(x => x.Id).ToArray();
        return new
        {
            db,
            systemLanguage = System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName,
            root = vault.Root,
            bundledMods = vault.BundledMods(),
            localClient = vault.HasLocalClient(),
            portable,
            beside,
            reserve = Disk.ReserveBytes,
            ofcm = new
            {
                api = Vault.OfcmVersion, supportedApis = new[] { Vault.OfcmVersion, Vault.WaterApi }, stock = Vault.EnhancedSourceVersion, buildSpace = Vault.BuildSpace,
                builds = vault.Builds().Select(r=>new {
                    r.Commit,r.Date,r.Title,r.Stock,r.Simulator,r.Api,r.Game,r.Go,r.ServerVersion,r.Release,
                    clientAvailable=vault.CanPrepare(r,true), serverAvailable=vault.CanPrepare(r,false)
                }).ToArray(),
                compatibleBuilds = vault.Builds().Select(r => vault.Built("enhanced",r)?.Id).OfType<string>().ToArray()
            },
            available = new DriveInfo(Path.GetPathRoot(vault.Root)!).AvailableFreeSpace,
            current,
            entry = new
            {
                name = "RF4 Hub",
                managesServices = true,
                managesLogin = true,
                loginReady = UnifiedEntry.LoginReady(),
                canStartFresh = vault.CanStartFresh,
                onlineModes = new[] { "local", "lan" },
                compatibility = "RF4 Hub Compatibility",
            },
            controls = EnvironmentActions.For(db, current),
            appearance = Appearance.Current,
            themeBundles = withThemes ? ThemeBundle.BuiltIn.Value : null,
            saveIds,
            modDrift = db.Worlds.Where(vault.HasModDrift).Select(w => w.Id).ToArray(),
            diagnostics = db.Worlds.ToDictionary(w => w.Id, w => vault.Diagnostics(w.Id)),
            downloadSize = vault.DownloadSize(),
            serverSources = db.Releases.Select(r => vault.CheckServer(r)).ToArray(),
            partials = db.Releases.Select(r => new { r.Tag, r.Bytes, received = vault.PartialSize(r) }).Where(x => x.received > 0).ToArray(),
            version
        };
    }

    public async Task<object?> Execute(string action, JsonElement a, Work work)
    {
        if (vault.State.Preferences.LocalResourcesOnly) work = work.RestrictResources();
        string Text(string key, string def = "") => a.TryGetProperty(key, out var x) ? x.GetString() ?? def : def;
        bool Flag(string key) => a.TryGetProperty(key, out var x) && x.GetBoolean();
        T Read<T>(string key) => a.GetProperty(key).Deserialize<T>(Disk.Json) ?? throw new HubError("请求信息不完整。");
        string id = Text("id");
        string? optional(string key) => Text(key).Length > 0 ? Chosen(Text(key)) : null;
        async Task<Setup> Resolved()
        {
            var setup=Read<Setup>("setup");
            if (!Vault.NeedsPreparation(setup)) return setup;
            if (preview is not {} p || p.Vault!=vault || p.Id!=id ||
                JsonSerializer.Serialize(p.Plan.Proposed,Disk.Json)!=JsonSerializer.Serialize(setup,Disk.Json))
                throw new HubError("选择已变化，请重新预览。");
            preview = null;
            return await vault.Provision(p.Plan,id,Flag("network") && p.Plan.RequiresNetwork ? work : work.LocalOnly());
        }
        switch (action)
        {
            case "state":
                return Model(!Flag("themesLoaded"));
            case "selectWorld":
                vault.SelectWorld(id);
                break;
            case "reviewMods":
                return vault.ReviewMods(id, work);
            case "reconcileMods":
                return vault.ReconcileMods(id, Text("stamp"), Text("mode"), Text("key"), work);
            case "controller":
                return await vault.Controller(id, work.Token);
            case "scan":
                firstPlay = null;
                lastScan = null;
                var folder = optional("path") ?? "";
                if (Flag("quick")) folder = Vault.GameFolder(folder);
                return lastScan = vault.Scan(folder, Flag("backup"), optional("manifest"), work, optional("server"));
            case "firstPlayPlan":
                firstPlay = null;
                return firstPlay = vault.ReviewFirstPlay(id, lastScan, work.LocalOnly());
            case "firstPlay":
                if (firstPlay is not {} accepted || accepted.Token != Text("token"))
                    throw new HubError("选择已变化，请重新预览。");
                UnifiedEntry.CheckLogin();
                Require(!vault.Runtime().Busy, "请先关闭当前环境、游戏或登录窗口。");
                return await vault.PrepareFirstPlay(accepted, Text("name", "我的单机"), Flag("linked"),
                    Flag("network") && accepted.Server?.Local == false ? work : work.LocalOnly());
            case "rescan":
                firstPlay = null;
                var from = vault.State.Externals.Single(x => x.Id == id).Check;
                lastScan = null;
                return lastScan = vault.Scan(from.Directory, from.WithBackup, from.Depot, work, from.RootServer);
            case "register":
                return vault.Register(lastScan ?? throw new HubError("请重新检查目录。"), Text("name"));
            case "base":
                return vault.ImportBase(lastScan ?? throw new HubError("请先检查目录。"), work, Flag("linked"));
            case "changeStorage":
                return vault.ChangeStorage(id, Flag("linked"), optional("path"), work);
            case "relink":
                return vault.Relink(id, Chosen(Text("path")), work);
            case "relinkScan":
                var scan = lastScan ?? throw new HubError("请先检查目录。");
                Require(scan.Verdict == "package" && scan.Build == vault.State.Base(id).Build, "请重新检查目录。");
                return vault.Relink(id, scan.Directory, work);
            case "forget":
                vault.Forget(id);
                break;
            case "verifyBase":
                return vault.VerifyBase(id, work);
            case "optimize":
                return vault.Optimize(id, work);
            case "refresh":
                return await vault.Releases(work, Flag("preview"));
            case "modAssets":
                return await vault.FindModAssets(id, work);
            case "acquireMod":
                return await vault.AcquireMod(id, Read<Vault.ModAsset>("asset"), work);
            case "community":
                return await vault.RefreshCommunity(work);
            case "inspectServer":
                serverCheck = null;
                var release = vault.State.Releases.Single(r => r.Tag == Text("tag"));
                return serverCheck = vault.CheckServer(release, work.LocalOnly());
            case "download":
                if (serverCheck is not {} checkedServer || checkedServer.Tag != Text("tag") ||
                    checkedServer.Sha256 != Text("sha256")) throw new HubError("服务版本已变化，请重新检查。");
                if (checkedServer.Kind == "invalid" && Flag("network"))
                    checkedServer = checkedServer with { Kind = "missing" };
                return await vault.InstallServer(checkedServer, Flag("network") ? work : work.LocalOnly());
            case "server":
                return vault.ImportServer(Chosen(Text("path")), work);
            case "autoFramework":
                return vault.PrepareClient(work);
            case "framework":
                return vault.ImportFramework(Chosen(Text("path")), work);
            case "mod":
                return vault.ImportMod(Chosen(Text("path")), work);
            case "revisions":
                return await vault.Discover(work, a.GetProperty("page").GetInt32(), sources:Flag("sources"));
            case "buildClient":
                return await vault.BuildClient(Text("revision"), optional("path"), work);
            case "buildServer":
                return await vault.PrepareServer(Text("revision"),work);
            case "build":
                return await vault.BuildEnhanced(id, optional("go"), work);
            case "readPlan":
                return vault.ResolvePlan(Disk.Read<SharePlan>(Chosen(Text("path")), 1048576));
            case "resolve":
                return vault.ResolvePlan(Read<SharePlan>("profile"));
            case "plan":
                preview=null;
                var plan=await vault.PreviewInstall(Read<Setup>("setup"),id,optional("componentPath"),work);
                preview=(vault,id,plan);
                return plan;
            case "transferPlayers":
                transferPreview = null;
                return vault.TransferPlayers(Read<TransferRequest>("transfer"), work);
            case "previewTransfer":
                transferPreview = null;
                var requestPlan = Read<TransferRequest>("transfer");
                var transfer = vault.PreviewTransfer(requestPlan, work);
                transferPreview = (vault, requestPlan, transfer.Stamp);
                return transfer;
            case "applyTransfer":
                if (transferPreview is not { } reviewed || reviewed.Vault != vault || reviewed.Stamp != Text("stamp"))
                    throw new HubError("请先重新检查迁移方案。");
                transferPreview = null;
                return vault.ApplyTransfer(reviewed.Request, reviewed.Stamp, Text("confirmation"), work);
            case "create":
                return vault.Create(Text("name"), Read<int>("cover"), await Resolved(), work,
                Text("clone"), Text("restore"), Text("external"));
            case "edit":
                return vault.EditWorld(id, Text("name"), Read<int>("cover"), Flag("pinned"), Flag("archived"));
            case "enqueue":
                vault.Enqueue(id, await Resolved());
                break;
            case "dequeue":
                vault.Dequeue(id);
                break;
            case "apply":
                return vault.Change(id, await Resolved(), work);
            case "undo":
                return vault.Undo(id, work);
            case "joinLan":
                vault.JoinLan(Text("invitation"));
                break;
            case "lanInvitations":
                return vault.LanInvitations(id);
            case "hostLan":
                vault.SelectWorld(id);
                return vault.StartEnvironment(id, work, false, hostLan: true);
            case "login":
                vault.SelectWorld(id);
                return vault.Login(id, work);
            case "stop":
                return vault.StopEnvironment(id, work);
            case "start":
                vault.SelectWorld(id);
                return vault.Start(id, work);
            case "repair":
                return vault.Repair(id, work);
            case "verify":
                vault.CheckWorld(id, work, true);
                break;
            case "backup":
                return vault.Backup(id, work);
            case "checkBackup":
                vault.CheckBackup(id, work);
                break;
            case "removeWorld":
                vault.RemoveWorld(id, Text("name"), work);
                break;
            case "removeBackup":
                vault.RemoveBackup(id, Text("name"));
                break;
            case "removeSnapshot":
                vault.ForgetSnapshot(id);
                break;
            case "release":
                vault.ReleaseItem(id);
                break;
            case "settings":
                vault.Preferences(Read<Preferences>("prefs"));
                break;
            case "compactAssets":
                vault.CompactAssets();
                return vault.MeasureSpace(work);
            case "measure":
                return vault.MeasureSpace(work);
            case "clear":
                vault.ClearDownloads();
                break;
            default:
                throw new HubError("此操作不受支持。");
        }
        return true;
    }
}
