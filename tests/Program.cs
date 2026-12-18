using Rf4Hub;
using static System.IO.Path;
using static Rf4Hub.Guard;

// Real-file smoke test. Prepare a new scratch library, never launch a service,
// attach game links, change the source directory or modify an existing library.
if (args is ["first-play-check", var quickRoot, var quickGame, var quickZip])
{
    await CheckFirstPlay(quickRoot, quickGame, quickZip);
    return;
}
static async Task CheckFirstPlay(string quickRoot, string quickGame, string quickZip)
{
    var scratch = GetFullPath(quickRoot);
    var folder = Vault.GameFolder(GetFullPath(quickGame));
    Require(GetFileName(scratch).StartsWith("hub-check-") && !Path.Exists(scratch) &&
        !Disk.Inside(folder, scratch), "请选择新的 hub-check- 测试目录。");
    var archivePath = GetFullPath(quickZip);
    Disk.NoLinks(archivePath);
    var digest = Disk.Sha(archivePath);
    using var vault = new Vault(scratch);
    var release = vault.State.Releases.Single(r => r.Sha256 == digest && r.Bytes == new FileInfo(archivePath).Length);
    File.Copy(archivePath, Combine(scratch, "downloads", digest + ".zip"));
    var local = new Work(internet:false);
    var scan = vault.Scan(folder, false, null, local);
    Require(scan.Verdict == "package" && scan.LinkableBytes > 0, "需要可链接的测试来源。");
    var plan = vault.ReviewFirstPlay(null, scan, local);
    Require(plan.Server is { Kind:"cache", Local:true }, "本地服务包校验失败。");
    var solo = await vault.PrepareFirstPlay(plan, "QA", true, local);
    vault.Reload();
    var retry = await vault.PrepareFirstPlay(plan, "QA", true, local);
    Require(solo.Id == retry.Id && vault.State.SelectedWorldId == solo.Id && vault.State.Worlds.Count == 1 &&
        !vault.HoldingLinks && vault.State.Package(solo.Setup.ServerId).Version == release.Tag, "首次启动复查失败。");
    Console.WriteLine($"First play OK: RF4 {scan.Version}, {release.Tag}, cache {release.Bytes} bytes, download 0 B, " +
        $"shared {solo.Shared} bytes, private {solo.Private} bytes, 1 game, no processes launched.");
}

if (args is ["build-client-check", var clientScratch, var input, var revision])
{
    Require(GetFileName(GetFullPath(clientScratch)).StartsWith("hub-check-"), "需要隔离测试库。");
    using var v = new Vault(GetFullPath(clientScratch));
    var w = new Work();
    if (revision == "latest") await v.Discover(w);
    var r = v.Builds().First(x => revision == "latest" || x.Commit == revision);
    Console.WriteLine($"revision {r.Commit} · {v.Builds().Count()} choices");
    var p = await v.BuildClient(r.Commit, GetFullPath(input), w);
    Require(p.Source == r.Commit && (await v.BuildClient(r.Commit, null, w)).Id == p.Id, "cache mismatch");
    Console.WriteLine($"client {p.Version} · {p.Bytes} · {p.Digest}");
    return;
}

if (args is ["build-server-check", var serverScratch, var archivePath])
{
    Require(GetFileName(GetFullPath(serverScratch)).StartsWith("hub-check-"), "需要隔离测试库。");
    using var v = new Vault(GetFullPath(serverScratch));
    var w = new Work();
    await v.Discover(w);
    var r = v.Builds().First(x=>x.Release!=null);
    Console.WriteLine($"OFCM {r.Release!.Tag} · {r.Stock} · {r.Simulator}");
    var stock = v.ImportServer(GetFullPath(archivePath),w);
    var p = await v.BuildEnhanced(stock.Id,null,w,r);
    Require(v.Built("enhanced",r)?.Id == p.Id, "server cache mismatch");
    Console.WriteLine($"server {p.Version} · {p.Source} · {p.Bytes}");
    return;
}

if (args is ["release-check", var releaseScratch, var game, var interop])
{
    Require(GetFileName(GetFullPath(releaseScratch)).StartsWith("hub-check-"), "仅用于独立测试库。");
    using var v = new Vault(GetFullPath(releaseScratch));
    Require(v.Runtime().Status == "idle" && v.State.Worlds.All(x=>x.Name == "Provision release"), "需要闲置的测试环境。");
    var work = new Work(p => { if (p.Total == 0) Console.WriteLine(p.Stage); });
    var b = v.State.Bases.SingleOrDefault() ?? v.ImportBase(v.Scan(GetFullPath(game),false,null,work),work,true);
    var stock = v.State.Packages.Single(p=>p.Kind == "server");
    var plain = new Setup(b.Id,stock.Id,"","CN","info",[]);
    var w = v.State.Worlds.SingleOrDefault() ?? v.Create("Provision release", 0, plain, work);
    var setup = plain with { FrameworkId=Vault.ClientIntent, ServerId=Vault.ServerIntent,
        ClientRevision="latest", ServerRevision="latest", StockTag=stock.Version,
        Mods=[new(Vault.ModIntent+"community.ofcm.remote-shop")] };
    var plan = await v.PreviewInstall(setup, w.Id, GetFullPath(interop), work);
    Require(plan.Blocks.Count==0,string.Join(";",plan.Blocks));
    var next = await v.Provision(plan,w.Id,work);
    Require(next.ClientRevision==next.ServerRevision && next.ClientRevision!="latest","版本未锁定");
    if (v.Plan(next, w.Id).Client.Count + v.Plan(next, w.Id).Server.Count > 0)
        v.Change(w.Id,next,work);
    v.CheckWorld(w.Id,work,false);
    try
    {
        var state = v.StartEnvironment(w.Id, work, false);
        Require(state.Ready,"服务未就绪");
        var ctrl = await v.Controller(w.Id,work.Token);
        Console.WriteLine(ctrl.Mods);
        Require(ctrl.Mods is { Total:1, Enabled:1 }, "未读到已部署的服务端 MOD。");
        var pin = v.ModCertificate(w.Id);
        using var admin = new HttpClient(new HttpClientHandler
        {
            UseProxy = false, AllowAutoRedirect = false, UseCookies = false,
            ServerCertificateCustomValidationCallback = (_,cert,_,_) =>
                cert?.GetCertHashString(System.Security.Cryptography.HashAlgorithmName.SHA256) == pin
        }) { Timeout = TimeSpan.FromSeconds(8) };
        var page = await admin.GetStringAsync(Vault.ModAdminPage);
        Require(page.Contains("/ofcm/v1/admin/status",StringComparison.Ordinal), "MOD 后台页面未就绪");
        var sample = v.State.Package(next.Mods.Single().PackageId).Mod!.Id;
        var endpoint = Vault.ModAdminApi + "mods/" + Uri.EscapeDataString(sample) + "/enabled";
        using var request = new StringContent("""{"enabled":false}""", System.Text.Encoding.UTF8, "application/json");
        using var result = await admin.PostAsync(endpoint,request);
        result.EnsureSuccessStatusCode();
        var updated = await v.Controller(w.Id,work.Token);
        Console.WriteLine(updated.Mods);
        Require(updated.Mods is { Total:1, Enabled:0 }, "后台停用状态未更新。");
    }
    finally
    {
        if (v.Runtime().WorldId==w.Id) v.StopEnvironment(w.Id,work);
    }
    var review = v.ReviewMods(w.Id,work);
    Require(review.Disabled.Length == 1 && v.HasModDrift(v.State.World(w.Id)), "未能读取后台停用记录。");
    v.ReconcileMods(w.Id,review.Stamp,"sync","",work);
    Require(!v.State.World(w.Id).Setup.Mods.Single().Enabled && !v.ReviewMods(w.Id,work).HasChanges,
        "后台停用变更未正确同步。");
    v.Change(w.Id,next,work);
    v.Change(w.Id,plain,work);
    v.CheckWorld(w.Id,work,false);
    Console.WriteLine("OK: matching OFCM release, sample, live MOD admin, sync, re-enable and return to stock");
    return;
}

if (args is ["migration-check", var migrationLibrary])
{
    MigrationChecks.Run(migrationLibrary);
    return;
}

if (args is ["switch-check",var switchRoot])
{
    Require(GetFileName(GetFullPath(switchRoot)).StartsWith("hub-check-"), "仅用于独立测试库。");
    using var v = new Vault(GetFullPath(switchRoot));
    var w = v.State.Worlds.Single();
    Require(w.Name.StartsWith("Provision ") && v.Runtime().Status == "idle", "需要闲置的隔离环境。");
    var stock = v.State.Packages.Single(p => p.Kind == "server" && p.Version == Vault.EnhancedSourceVersion);
    var enhanced = v.State.Packages.Single(p => p.Kind == "enhanced");
    var client = v.State.Packages.Single(p => p.Kind == "framework");
    var mod = v.State.Packages.First(p => p.Mod is { Server: true, Client: true });
    var both = w.Setup with { ServerId = enhanced.Id, FrameworkId = client.Id, Mods = [new(mod.Id)] };
    var plain = w.Setup with { ServerId = stock.Id, FrameworkId = "", Mods = [] };
    var work = new Work();
    try
    {
        foreach (var setup in new[] { both, plain, plain, both })
        {
            if (v.State.World(w.Id).Setup != setup)
            {
                var db = Configuration.Db(v.WorldPath(w.Id));
                var before = File.Exists(db) ? Disk.Sha(db) : null;
                v.Change(w.Id, setup, work);
                Require(before == null || Disk.Sha(db) == before, "切换版本改写了存档");
            }
            v.CheckWorld(w.Id, work, false);
            var previous = v.State.Events.FirstOrDefault();
            Console.WriteLine("Starting " + v.State.Package(setup.ServerId).Version);
            try
            {
                var state = v.StartEnvironment(w.Id, work, false);
                Require(state.Ready && state.Active.Length == 4 && v.HasSave(w.Id), "切换后服务或存档未就绪");
                if (setup == plain)
                    Require(v.State.Events.TakeWhile(e => e != previous).Any(e => e.WorldId == w.Id && e.Task == "沿用增强版存档启动"), "未触发存档兼容启动");
                Console.WriteLine("Ready " + string.Join(",", state.Active));
            }
            finally
            {
                if (v.Runtime().WorldId == w.Id) v.StopEnvironment(w.Id, work);
            }
            Require(v.Runtime().Status == "idle" && v.State.ResourceWorld == null, "进程或资源没有释放");
        }
    }
    finally
    {
        if (v.Runtime().Status == "idle" && v.State.World(w.Id).Setup != w.Setup)
            v.Change(w.Id, w.Setup, work);
    }
    Console.WriteLine("OK: enhanced with MOD -> stock -> stock restart -> enhanced with MOD");
    return;
}

if (args is ["samples-check",var samplesRoot])
{
    Require(GetFileName(GetFullPath(samplesRoot)).StartsWith("hub-check-"), "需要独立测试库。");
    using var v = new Vault(GetFullPath(samplesRoot));
    var w = v.State.Worlds.Single();
    Require(w.Name.StartsWith("Provision ") && v.Runtime().Status=="idle", "需要闲置的测试环境。");
    var bundled=v.BundledMods();
    Require(bundled.Keys.ToHashSet(StringComparer.Ordinal).SetEquals([
        "community.ofcm.remote-shop", "community.ofcm.map-teleport", "community.ofcm.skip-intro", Vault.PortraitId
    ]), "样例来源不正确");
    var s=w.Setup with {FrameworkId=Vault.ClientIntent,ServerId=Vault.ServerIntent,
        Mods=bundled.Keys.Select(key=>new Slot(Vault.ModIntent+key)).ToList()};
    var plan=await v.PreviewInstall(s,w.Id,null,new());
    Require(plan.Blocks.Count==0 && plan.Steps!.All(x=>x.Bytes==0),"离线预览异常");
    var result=await v.Provision(plan,w.Id,new());
    v.Change(w.Id,result,new());
    try
    {
        v.CheckWorld(w.Id,new(),false);
        foreach(var slot in result.Mods)
        {
            var m=v.State.Package(slot.PackageId).Mod!;
            var client=Combine(v.WorldPath(w.Id),"client","Mods","OFCM",m.Id);
            var server=Combine(v.WorldPath(w.Id),"server","ofcm-mods",m.Id);
            Require(m.EntryFiles.All(path=>File.Exists(Disk.Child(client,path))) &&
                Directory.Exists(server)==m.Server && (!m.Server || m.EntryFiles.Where(p=>p.StartsWith("server/")).All(p=>File.Exists(Disk.Child(server,p)))),"样例部署失败");
            Console.WriteLine($"OK {m.Id} {m.Version} · server={m.Server}");
        }
    }
    finally { v.Change(w.Id,w.Setup,new()); }
    v.CheckWorld(w.Id,new(),false);
    return;
}

if (args is ["lifecycle-check" or "login-close-check",var isolated])
{
    Require(GetFileName(GetFullPath(isolated)).StartsWith("hub-check-"),"仅用于独立测试库。");
    using var v=new Vault(GetFullPath(isolated));
    var w=v.State.Worlds.Single();
    Require(w.Name.StartsWith("Provision ") && v.Runtime().Status=="idle","需要闲置的隔离环境。");
    var server=v.State.Packages.Single(p=>p.Kind=="enhanced");
    var work=new Work(p=>{if(p.Total==0)Console.WriteLine(p.Stage);});
    if(w.Setup.ServerId!=server.Id)
        w=v.Change(w.Id,w.Setup with {ServerId=server.Id},work);
    bool login=args[0]=="login-close-check";
    for(var pass=0;pass<(login?1:2);pass++)
    {
        try
        {
            var state=v.StartEnvironment(w.Id,work,login);
            Require(state.Ready && (login ? state.Status=="joining" : state.Active.Length==4),"服务未全部就绪");
            Console.WriteLine("Ready "+string.Join(",",state.Active));
        }
        finally
        {
            if(v.Runtime().WorldId==w.Id)v.StopEnvironment(w.Id,work);
        }
        Require(v.Runtime().Status=="idle" && v.State.ResourceWorld==null,"进程或资源没有释放");
    }
    Console.WriteLine(login?"OK: login window closed with environment":"OK: cold start, stop, restart, stop");
    return;
}

if (args is ["provision-check",var qaRoot,var gameDir,var modDir])
{
    Require(GetFileName(GetFullPath(qaRoot)).StartsWith("hub-check-"), "仅用于独立测试库。");
    using var v=new Vault(GetFullPath(qaRoot));
    var work=new Work();
    var b=v.State.Bases.SingleOrDefault() ?? v.ImportBase(v.Scan(GetFullPath(gameDir),false,null,work),work,true);
    var stock=v.State.Packages.Single(x=>x.Kind=="server");
    Setup plain=new(b.Id,stock.Id,"","CN","info",[]);
    var initial=await v.PreviewInstall(plain with {ServerId=Vault.StockIntent+stock.Version},null,null,work);
    var w=v.Create("Provision "+v.State.Worlds.Count,0,await v.Provision(initial,null,work),work);
    var mod=v.ImportMod(GetFullPath(modDir),work);
    var size=v.State.Packages.Count;
    var requested=plain with {FrameworkId=Vault.ClientIntent,ServerId=Vault.ServerIntent,Mods=[new(mod.Id)]};
    var blocked=await v.PreviewInstall(requested with {KeepPureServer=true},w.Id,null,work);
    Require(blocked.Blocks.Count>0,"纯净版锁定失效");
    var plan=await v.PreviewInstall(requested,w.Id,null,work);
    Require(v.State.Packages.Count==size && plan.Blocks.Count==0,string.Join(";",plan.Blocks));
    using var cancel=new CancellationTokenSource();
    cancel.Cancel();
    try { await v.Provision(plan,w.Id,new Work(null,cancel.Token)); throw new HubError("没有取消"); }
    catch(OperationCanceledException) { }
    Require(v.State.World(w.Id).Setup==w.Setup && v.State.Snapshots.All(x=>x.WorldId!=w.Id),"取消修改改变了原环境");
    var both=await v.Provision(plan,w.Id,work);
    Require(!Vault.NeedsPreparation(both),"草稿 ID 未解析");
    foreach(var setup in new[]{both,both with { Mods=[] },plain})
    {
        v.Change(w.Id,setup,work);
        v.CheckWorld(w.Id,work,false);
    }
    var retry=await v.PreviewInstall(requested,w.Id,null,work);
    Require(retry.Steps!.All(x=>x.Action=="已就绪"),"准备好的组件未复用");
    Console.WriteLine("OK: preview, cancellation, offline component, apply, removal, pure, reuse");
    return;
}

if (args is ["edition-check",var sampleRoot,var bundle])
{
    Require(GetFileName(GetFullPath(sampleRoot)).StartsWith("hub-check-"),"仅用于独立测试库。");
    using var v = new Vault(GetFullPath(sampleRoot));
    var p = v.ImportMod(GetFullPath(bundle),new());
    Require(p.Mod is {ClientBundle:true},"需要组合包");
    string Pick(string kind) => v.State.Packages.Single(x=>x.Kind==kind).Id;
    Setup clean = new(v.State.Bases.Single().Id,Pick("server"),"","CN","info",[]);
    var w = v.Create("Edition check "+v.State.Worlds.Count,0,clean,new());
    var enhanced = clean with { FrameworkId=Pick("framework"), Mods=[new(p.Id)] };
    var both = enhanced with { ServerId=Pick("enhanced") };
    var tools = v.Index("packages",p.Id).Where(x=>x.Path.StartsWith("Tools/") || x.Path.StartsWith("BepInEx/")).ToList();
    foreach (var setup in new[] {enhanced,both,both with {Mods=[]},clean with {ServerId=both.ServerId},clean})
    {
        v.Change(w.Id,setup,new());
        v.CheckWorld(w.Id,new(),false);
        Require(tools.All(x=> File.Exists(Disk.Child(Combine(v.WorldPath(w.Id),"client"),x.Path)) == (setup.Mods.Count>0)),
            "组合包安装或移除失败");
        Console.WriteLine($"OK Client={setup.HasClient}, Server={setup.ServerId!=clean.ServerId}, MOD={setup.Mods.Count}");
    }
    return;
}

if (args is ["catalog-check", var qaFolder, var modId])
{
    var test = GetFullPath(qaFolder);
    Require(GetFileName(test).StartsWith("hub-check-") && !Path.Exists(test), "请选择全新测试目录。");
    using var v = new Vault(test);
    var options = await v.FindModAssets(modId,new());
    var result = await v.AcquireMod(modId,options.Single(),new());
    Require(result.Mod?.Id == modId && v.State.Worlds.Count == 0, "发布包验证失败");
    Console.WriteLine($"Catalog download verified: {result.Label} {result.Version}");
    v.ReleaseItem(result.Id);
    return;
}

if (args is ["compact", var compactRoot])
{
    using var vault = new Vault(GetFullPath(compactRoot));
    var prior = vault.MeasureSpace(new());
    vault.CompactAssets();
    foreach (var world in vault.State.Worlds)
    {
        vault.CheckWorld(world.Id, new(), false);
        Console.WriteLine("OK " + world.Name);
    }
    var now = vault.MeasureSpace(new());
    Console.WriteLine($"Paths {prior.Unique + prior.Reused} -> {now.Unique + now.Reused}, allocated {now.Allocated}, extra aliases {now.ExtraLinks}, pooled {now.PooledFiles}, reused {now.PooledSavings}, unreadable {now.Unreadable}");
    return;
}

// Exercise both storage transitions on one real verified resource without
// allocating a second full copy of the game. Only in a fresh scratch vault.
if (args is ["storage-sample", var testRoot, var sourceRoot])
{
    var scratch = GetFullPath(testRoot);
    Require(GetFileName(scratch).StartsWith("hub-check-") && !Path.Exists(scratch), "请选择新的 hub-check- 测试目录。");
    using var v = new Vault(scratch);
    var scan = v.Scan(GetFullPath(sourceRoot), false, null, new());
    Require(scan.Verdict == "package" && scan.LinkableBytes > 0, "需要可链接的测试来源。");
    var entry = Standalone.Read(scan.Directory, Standalone.References().Single(x => x.BuildId == scan.Build))
        .Where(x => SharedAssets.Eligible(x.Rel,x.Size)).MinBy(x => x.Size)!;
    var original = Disk.Child(scan.Directory,entry.Rel);
    var record = v.ReferenceAsset(original,entry,new(),0,entry.Size);
    var id = NewId();
    Disk.Write(Combine(v.Location("bases", id),"index.json"), new[] { record });
    v.State.Schema = 3;
    v.State.Bases.Add(new(id,scan.Version,scan.Build,Standalone.Channel,scan.Directory,"package",Now(),
        entry.Size,entry.Size,1,Linked:true));
    v.Commit();
    v.ChangeStorage(id,false,null,new());
    var copy = v.ReadBaseFile(id,record);
    Require(copy != original && Disk.Sha(copy) == record.Sha256,"托管副本异常");
    var linked = v.ChangeStorage(id,true,scan.Directory,new());
    Require(linked.Linked && !File.Exists(copy) && Disk.Sha(original) == record.Sha256,"切换后资源异常");
    v.ReleaseItem(id);
    Console.WriteLine($"Storage round-trip passed, {entry.Size} bytes; source preserved and managed copy retired.");
    return;
}

if (args is ["standalone-link", var sandbox, var originalGame])
{
    using var v = new Vault(GetFullPath(sandbox));
    Require(GetFileName(v.Root).StartsWith("hub-check-") && v.State.Worlds.Count == 0 && v.State.Bases.Count == 0,
        "使用未导入客户端的 hub-check- 专用测试库。");
    var scan = v.Scan(GetFullPath(originalGame), false, null, new());
    var b = v.ImportBase(scan, new(), true);
    Console.WriteLine($"Linked: {b.SharedBytes} of {b.Bytes} bytes; private {b.Bytes - b.SharedBytes}");
    if (v.State.Packages.FirstOrDefault(p=>p.Kind is "server" or "enhanced") is { } service)
    {
        var w = v.Create("Link test", 0, new(b.Id,service.Id,"","CN","info",[]),new());
        v.CheckWorld(w.Id,new(),false);
        var client = Combine(v.WorldPath(w.Id), "client");
        Standalone.RequireLaunch(b, client);
        Require(!File.Exists(Combine(client, "rf4_diag", "rf4_diag.exe")), "导入了清单外的文件");
        if (scan.SteamSource)
        {
            Console.WriteLine("Verified Steam source: full inventory, local deployment and launch checks passed; no source links created");
            return;
        }
        try
        {
            v.ActivateAssets(w,new());
            v.CheckWorld(w.Id,new(),false);
            Require(v.HoldingLinks,"未锁定链接资源");
        }
        finally { v.ReturnAssets(); }
        v.CheckWorld(w.Id,new(),false);
        Console.WriteLine("Linked checkout and release passed");
    }
    return;
}

if (args is ["standalone", var libraryPath, var gameRoot])
{
    using var v = new Vault(GetFullPath(libraryPath));
    var scan = v.Scan(GetFullPath(gameRoot), false, null, new());
    Require(scan.Verdict == "package", "请选择独立版原始安装目录：" + scan.Verdict);
    var b = v.ImportBase(scan, new());
    Console.WriteLine($"Standalone: {b.Id}, {b.Count} files, {b.SharedBytes} shareable bytes");
    return;
}

if (args is ["standalone-copy", var copyRoot, var sourceId, var copyName])
{
    using var v = new Vault(GetFullPath(copyRoot));
    var sourceWorld = v.State.World(sourceId);
    var original = v.State.Base(sourceWorld.Setup.BaseId);
    var target = v.State.Bases.Single(x => x.Healthy && x.Channel == "standalone-win64" && x.Version == original.Version);
    Require(original.Channel == "steam-win64" && v.Runtime().Status == "idle", "请确认旧环境并退出游戏和本地服务。");
    var hasSave = v.HasSave(sourceId);
    if (hasSave)
        v.Backup(sourceId, new());
    var copy = v.Create(copyName, sourceWorld.Cover, sourceWorld.Setup with
    {
        BaseId = target.Id
    },
        new(), hasSave ? sourceId : null);
    v.CheckWorld(copy.Id, new(), false);
    Standalone.RequireLaunch(target, Combine(v.WorldPath(copy.Id), "client"));
    v.BindLogin(copy, Combine(v.WorldPath(copy.Id), "server"));
    if (hasSave)
        Scenarios.Expect(Disk.Sha(Configuration.Db(v.WorldPath(sourceId))) == Disk.Sha(Configuration.Db(v.WorldPath(copy.Id))), "separate database matches original");
    Console.WriteLine($"Standalone copy: {copy.Name} {copy.Id}, reused {copy.Shared}, added {copy.Private}");
    return;
}

if (args.Length > 0 && args[0] == "base")
{
    using var v = new Vault(args[1]);
    var work = new Work();
    var scan = v.Scan(args[2], true, null, work);
    Console.WriteLine($"{scan.Verdict} {scan.Checks.Count} {scan.Total}");
    var b = v.ImportBase(scan, work);
    Console.WriteLine($"{b.Version} files {b.Count} bytes {b.Bytes} protected {b.SharedBytes}");
    return;
}

if (args.Length > 0 && args[0] == "prepare")
{
    using var v = new Vault(args[1]);
    var work = new Work();
    var b = v.Optimize(v.State.Bases.Single().Id, work);
    Console.WriteLine($"Protected {b.SharedBytes}/{b.Bytes}");
    Console.WriteLine(v.ImportServer(GetFullPath(args[2]), work).Label);
    Console.WriteLine("community " + (await v.RefreshCommunity(work)).Count);
    Console.WriteLine("releases " + (await v.Releases(work)).Count);
    return;
}
if (args.Length > 0 && args[0] == "packages")
{
    using var v = new Vault(GetFullPath(args[1]));
    var work = new Work();
    OfcmInventory.Preview(GetFullPath(args[2]), "4.0.25034");
    var framework = v.ImportFramework(GetFullPath(args[2]), work);
    var mod = v.ImportMod(GetFullPath(args[3]), work);
    Require(framework.Kind == "framework" && mod.Mod is { Client: true, Server: false }, "包识别失败");
    Console.WriteLine($"framework {framework.Bytes} · {mod.Mod!.Name}");
    return;
}
if (args.Length > 0 && args[0] == "enhanced")
{
    using var v = new Vault(GetFullPath(args[1]));
    var work = new Work(p => { if (p.Total == 0) Console.WriteLine(p.Stage); });
    var server = v.State.Packages.Single(x => x.Kind == "server" && x.Version == "v0.1.13");
    var built = await v.BuildEnhanced(server.Id, args.ElementAtOrDefault(2), work);
    Console.WriteLine(built.Label + " " + built.Version);
    return;
}
if (args.Length > 0 && args[0] == "worlds")
{
    using var v = new Vault(GetFullPath(args[1]));
    var work = new Work();
    var state = v.State;
    var b = state.Bases.Single();
    var srv = state.Packages.Single(x => x.Kind == "server");
    var fw = state.Packages.Single(x => x.Kind == "framework");
    var mod = state.Packages.Single(x => x.Mod?.Client == true && x.Mod.Server == false);
    var enhanced = state.Packages.Single(x => x.Kind == "enhanced");
    Setup plain = new(b.Id, srv.Id, "", "CN", "info", []);
    var choices = new[] { plain, plain with { FrameworkId = fw.Id, Mods = [new(mod.Id)] }, plain with { FrameworkId = fw.Id, ServerId = enhanced.Id } };
    string[] names = ["纯净原版", "周末湖畔", "双端试验"];
    for (int i = 0; i < 3; i++)
    {
        var w = state.Worlds.FirstOrDefault(x => x.Name == names[i]) ?? v.Create(names[i], i == 0 ? 1 : i == 1 ? 0 : 2, choices[i], work);
        v.CheckWorld(w.Id, work, false);
        Console.WriteLine($"{w.Name} private {w.Private}, shared {w.Shared}");
    }
    return;
}
if (args.Length > 0 && args[0] == "real")
{
    using var v = new Vault(GetFullPath(args[1]));
    Scenarios.Real(v);
    return;
}
if (args.Length > 0 && args[0] == "dual")
{
    using var v = new Vault(GetFullPath(args[1]));
    var work = new Work();
    var mod = v.ImportMod(GetFullPath(args[2]), work);
    Scenarios.Expect(mod.Mod is { Client: true, Server: true }, "community package uses both sides");
    var dual = v.State.Worlds.Single(x => x.Name == "双端试验");
    var client = v.State.Worlds.Single(x => x.Name == "周末湖畔");
    Scenarios.Expect(v.Plan(client.Setup with
    {
        Mods = [new(mod.Id)]
    }).Blocks.Count > 0, "stock server rejects dual plan");
    var setup = dual.Setup with
    {
        Mods = [new(mod.Id)]
    };
    if (dual.Setup.Mods.Count == 0)
        v.Change(dual.Id, setup, work);
    var entries = v.Index("packages", mod.Id);
    foreach (string path in new[] { "client/Mods/OFCM", "server/ofcm-mods" })
        Vault.VerifyFiles(Combine(v.WorldPath(dual.Id), path, mod.Mod!.Id), entries, work, "QA");
    v.CheckWorld(dual.Id, work, false);
    Console.WriteLine("OK dual package deployed, both sides verified");
    return;
}

if (args is ["download"])
{
    var root = Combine(GetTempPath(), "hub-release-" + NewId());
    try
    {
        using var v = new Vault(root);
        var rel = v.State.Releases.First();
        using var interrupt = new CancellationTokenSource();
        try
        {
            await v.Download(rel.Tag, new Work(p => { if (p.Done >= 1000000) interrupt.Cancel(); }, interrupt.Token));
            throw new Exception("Expected an interrupted download.");
        }
        catch (OperationCanceledException) when (interrupt.IsCancellationRequested) { }
        var part = Directory.GetFiles(Combine(root, "downloads"), "*.part").Single();
        var size = new FileInfo(part).Length;
        Scenarios.Expect(size > 0 && v.State.Packages.Count == 0, "interrupted download kept " + size + " bytes, no package installed");
        var pkg = await v.Download(rel.Tag, new Work());
        Scenarios.Expect(!File.Exists(part) && pkg.Version == rel.Tag, "retry verified release " + rel.Tag + " and installed ZIP");
    }
    finally { Disk.Remove(GetTempPath(), root); }
    return;
}
if (args is ["controller", var controlRoot, var controlWorld])
{
    using var store = new Vault(GetFullPath(controlRoot));
    var target = store.State.World(controlWorld);
    store.CheckWorld(target.Id, new(), false);
    await Handoff.Check(store, target);
    return;
}
if (args is ["replica", var source])
{
    Replica.Run(GetFullPath(source));
    return;
}
if (args is ["bench", var library, var exe])
{
    Replica.Run(GetFullPath(library), GetFullPath(exe));
    return;
}
if (args is ["timings", var rootPath, var desktop])
{
    StartupTimes.Run(GetFullPath(desktop), GetFullPath(rootPath), false);
    return;
}
if (args is ["space", var data])
{
    using var v = new Vault(GetFullPath(data));
    var size = v.MeasureSpace(new());
    Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(size));
    return;
}
if (args is ["ui", var testLibrary, var debug])
{
    Replica.Run(GetFullPath(testLibrary), ui: GetFullPath(debug));
    return;
}
if (args is ["verify", var workspace])
{
    using var v = new Vault(GetFullPath(workspace));
    var work = new Work();
    foreach (var b in v.State.Bases.ToArray())
    {
        Scenarios.Expect(v.VerifyBase(b.Id, work).Healthy, "verified " + b.Count + " base files");
    }
    foreach (var w in v.State.Worlds.ToArray())
    {
        v.CheckWorld(w.Id, work, true);
        Console.WriteLine("OK deep verification " + w.Name);
    }
    return;
}
if (args.Length != 0) throw new ArgumentException("Unknown check mode");
new Offline().Run();
Console.WriteLine("Offline checks passed.");
