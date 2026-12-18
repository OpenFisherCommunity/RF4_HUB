using System.Text.Json.Nodes;
namespace Rf4Hub;

public sealed partial class Vault
{
    public void SelectWorld(string id)
    {
        var world = State.World(id);
        Require(!world.Archived, "请先取消归档。");
        if (State.SelectedWorldId == id) return;
        var prior = State.SelectedWorldId;
        State.SelectedWorldId = id;
        try { Commit(); }
        catch { State.SelectedWorldId = prior; throw; }
    }

    public World Create(string name, int cover, Setup setup, Work work, string? cloneSave = null, string? restore = null, string? external = null) =>
        CreateCore(name, cover, setup, work, cloneSave, restore, external);

    private World CreateCore(string name, int cover, Setup setup, Work work, string? cloneSave = null,
        string? restore = null, string? external = null, Action<string>? stagedProgress = null, string? firstPlayRequest = null)
    {
        name = Unique(name);
        var plan = CheckPlan(setup);
        var b = State.Base(setup.BaseId);
        var server = State.Package(setup.ServerId);
        using var stage = new Stage(this);
        var id = NewId();
        var target = WorldPath(id);
        long shared = PrepareFiles(stage.Path, target, setup, plan.Temporary, work);
        var data = Combine(stage.Path, "server", "data");
        Require(new[] { cloneSave, restore, external }.Count(x => !string.IsNullOrEmpty(x)) <= 1, "只能选择一个存档来源。");
        if (!string.IsNullOrEmpty(cloneSave))
        {
            Require(cloneSave != id, "存档来源选择无效。");
            var from = State.World(cloneSave);
            Require(State.Base(from.Setup.BaseId).Version == b.Version, "跨游戏版本复制进度需先确认兼容性。");
            Require(State.Package(from.Setup.ServerId).Kind != "enhanced" || server.Kind == "enhanced",
                "带扩展数据的存档不能直接降级为原版，请使用独立新档。");
            CopyProgress(cloneSave, data, work);
            var removed = Retiring(from.Setup, setup, State.Package);
            if (removed.Length > 0)
                CheckContentOwners(data, from.Setup.Mods.Where(s => s.Enabled)
                    .Select(s => State.Package(s.PackageId).Mod!).ToArray(), removed, true);
        }
        if (!string.IsNullOrEmpty(restore))
            RestoreProgress(restore, data, setup, work);
        if (!string.IsNullOrEmpty(external))
            ImportProgress(external, data, work);
        stagedProgress?.Invoke(data);
        UnpackBindings(data, stage.Path, setup);
        var size = Disk.Files(stage.Path).Sum(path => new FileInfo(path).Length) - (State.Schema == 1 ? shared : 0);
        var world = new World(id, name, Math.Clamp(cover, 0, 6), setup, Now(), Shared: shared, Private: size,
            FirstPlayRequest:firstPlayRequest);
        work.Token.ThrowIfCancellationRequested();
        Directory.Move(stage.Path, target);
        State.Worlds.Add(world);
        var previous = State.SelectedWorldId;
        State.SelectedWorldId = id;
        try { Commit(stagedProgress != null ? "整服迁移到新副本" : !string.IsNullOrEmpty(restore) ? "恢复为新环境" : "创建环境", name, id); }
        catch
        {
            State.SelectedWorldId = previous;
            State.Worlds.Remove(world);
            Directory.Move(target, stage.Path);
            throw;
        }
        return world;
    }
    private long PrepareFiles(string folder, string target, Setup setup, long required, Work work)
    {
        var b = State.Base(setup.BaseId);
        var server = State.Package(setup.ServerId);
        var game = Combine(folder, "client");
        var service = Combine(folder, "server");
        var data = Combine(service, "data");
        Disk.Space(Root, required);
        long shared = 0, n = 0;
        var files = Index("bases", b.Id);
        Require(files.Count == b.Count && files.Sum(x => x.Bytes) == b.Bytes, "基底清单不完整。");
        var stamps = new List<LocalStamp>();
        foreach (var file in files)
        {
            work.Token.ThrowIfCancellationRequested();
            var input = ReadBaseFile(b.Id, file);
            Disk.NoLinks(input);
            var info = new FileInfo(input);
            Require(info.Exists && info.Length == file.Bytes, "游戏基底有变化，请重新检查：" + file.Path);
            var output = Disk.Child(game, file.Path);
            if (!b.Linked && file.Shared && file.VerifiedWrite != 0 && info.LastWriteTimeUtc.Ticks != file.VerifiedWrite)
                Require(Disk.Transfer(input, null, file.Path, work, "重新检查变化的基底文件").Sha256 == file.Sha256, "共享资源已变化，需重新校验基底。");
            if (file.Shared && State.Schema >= 2)
            {
                CheckAsset(b, file, input);
                shared += file.Bytes;
                stamps.Add(new(file.Path, file.Bytes, info.LastWriteTimeUtc.Ticks));
                n += file.Bytes;
                continue;
            }
            if (file.Shared && SharedAssets.Link(input, output))
            {
                shared += file.Bytes;
                work.Report("复用受保护资源", n + file.Bytes, b.Bytes, file.Path);
            }
            else
            {
                if (file.Shared)
                    Disk.Space(Root, file.Bytes);
                var result = Disk.Transfer(input, output, file.Path, work, "部署独立文件", n, b.Bytes);
                Require(result.Sha256 == file.Sha256, "基底校验失败：" + file.Path);
            }
            n += file.Bytes;
            stamps.Add(new(file.Path, file.Bytes, File.GetLastWriteTimeUtc(output).Ticks));
        }
        Disk.Write(Combine(folder, "client-files.json"), stamps);
        DeployPackage(server, service, work);
        if (setup.HasClient) StageFramework(game, setup, work);
        Directory.CreateDirectory(data);
        StageConfiguration(folder, target, folder, setup, work);
        return shared;
    }
    private void StageFramework(string game, Setup setup, Work work)
    {
        DeployPackage(State.Package(setup.FrameworkId), game, work);
        var cfg = Combine(game, "BepInEx", "config", "BepInEx.cfg");
        Directory.CreateDirectory(GetDirectoryName(cfg)!);
        File.WriteAllText(cfg, "[IL2CPP]\nUpdateInteropAssemblies = false\nUnityBaseLibrariesSource =\n");
    }
    private record LocalStamp(string Rel, long Length, long Modified);
    private void StageConfiguration(string stage, string target, string original, Setup setup, Work work)
    {
        var enhanced = State.Package(setup.ServerId).Kind == "enhanced";
        Configuration.Server(Combine(original, "server", "config.yaml"), Combine(stage, "server", "config.yaml"),
            Configuration.GameExe(target), setup, enhanced, AllowedApis(setup));
        var clientMods = Combine(stage, "client", "Mods", "OFCM");
        var serverMods = Combine(stage, "server", "ofcm-mods");
        if (enhanced)
            Directory.CreateDirectory(serverMods);
        if (setup.HasClient)
        {
            var overlay = setup.Mods.Any(slot => slot.Enabled && State.Package(slot.PackageId).Mod!.Client);
            Configuration.Client(Disk.Child(stage, Configuration.OfcmCfg), Combine(original, "server", "certs", "server.crt"), enhanced, overlay);
            Directory.CreateDirectory(clientMods);
        }
        foreach (var slot in setup.Mods)
        {
            if (!slot.Enabled)
                continue;
            var p = State.Package(slot.PackageId);
            var mod = p.Mod!;
            foreach (var dest in new[] { mod.Client ? clientMods : null, mod.Server ? serverMods : null })
            {
                if (dest == null)
                    continue;
                var folder = Disk.Child(dest, mod.Id);
                DeployPackage(p, mod.ClientBundle ? Combine(stage, "client") : folder, work);
                if (OverrideManifest(slot, mod))
                {
                    var file = Combine(folder, "mod.json");
                    var node = JsonNode.Parse(File.ReadAllText(file))!.AsObject();
                    Require(!File.Exists(Combine(folder, "ofcm-signature.json")) && !File.Exists(Combine(folder, "mod.sig")) && !File.Exists(Combine(folder, "mod.json.sig")),
                        "签名包不能覆写清单，请保留作者设置。");
                    UpdateManifest(node, slot);
                    Disk.Write(file, node);
                }
            }
        }
    }
    public World EditWorld(string id, string name, int cover, bool pin, bool archived)
    {
        var w = State.World(id);
        if (archived)
            EnsureOffline(id);
        var item = w with
        {
            Name = CI.Equals(w.Name, name.Trim()) ? Title(name) : Unique(name),
            Cover = Math.Clamp(cover, 0, 6),
            Pinned = pin,
            Archived = archived
        };
        if (pin)
        {
            for (int i = 0; i < State.Worlds.Count; i++)
                if (State.Worlds[i].Id != id)
                    State.Worlds[i] = State.Worlds[i] with
                    {
                        Pinned = false
                    };
        }
        State.Worlds[State.Worlds.IndexOf(w)] = item;
        if (archived && State.SelectedWorldId == id) State.SelectedWorldId = null;
        Commit("更新环境信息", item.Name, id);
        return item;
    }
    public World Change(string id, Setup proposed, Work work, string reason = "更新环境搭配") =>
        ApplySetup(id, proposed, work, reason, null);

    private World ApplySetup(string id, Setup proposed, Work work, string reason, ModReview? review)
    {
        var w = State.World(id);
        EnsureOffline(id);
        var plan = CheckPlan(proposed, id);
        Require(review != null || plan.Client.Count + plan.Server.Count != 0, "当前搭配没有变化。");
        var root = WorldPath(id);
        Disk.Space(Root, plan.Temporary);
        var checkMods = State.Package(w.Setup.ServerId).Kind == "enhanced" || State.Package(proposed.ServerId).Kind == "enhanced";
        if (checkMods && review == null)
            Require(!ReviewMods(id, work).HasChanges, "后台 MOD 已变化，请先在环境配置中核对。");
        CheckRetirement(id, proposed, State.Package, work);
        bool clientChanged = w.Setup.FrameworkId != proposed.FrameworkId;
        bool serverChanged = w.Setup.ServerId != proposed.ServerId;
        if (clientChanged || serverChanged)
            CheckWorld(id, work, false, allowRelocation: true);
        if ((plan.SaveRisk || review != null) && HasSave(id))
            Backup(id, work);
        using var stage = new Stage(this);
        var next = Combine(stage.Path, "new");
        Directory.CreateDirectory(next);
        var paths = new List<string> { "server/config.yaml" };
        if (clientChanged)
        {
            // Only swap the loader, never the game tree or linked resources.
            foreach (var rel in new[] { "BepInEx", "dotnet", "winhttp.dll", "doorstop_config.ini", ".doorstop_version" })
            {
                var entry = "client/" + rel;
                Require(w.Setup.HasClient || !Path.Exists(Disk.Child(root, entry)), "检测到手动安装的文件，请先移走：" + rel);
                paths.Add(entry);
            }
            bool UsesScene(Setup s) => s.HasClient &&
                State.Package(s.FrameworkId).ClientFeatures?.Contains("map.primary@1") == true;
            if (UsesScene(w.Setup) || UsesScene(proposed))
            {
                const string entry = "client/" + OfcmInventory.Scene;
                Require(UsesScene(w.Setup) || !Path.Exists(Disk.Child(root, entry)),
                    "检测到手动安装的文件，请先移走：" + OfcmInventory.Scene);
                paths.Add(entry);
            }
            if (proposed.HasClient) StageFramework(Combine(next,"client"), proposed, work);
        }
        else if (proposed.HasClient)
            paths.Add(Configuration.OfcmCfg);
        if (proposed.HasClient || w.Setup.HasClient) paths.Add("client/Mods/OFCM");
        if (serverChanged)
        {
            // The pinned overlay changes binaries only. Keep the world's
            // accounts, certificates, progress and launcher preferences.
            var temp = Combine(stage.Path, "service");
            DeployPackage(State.Package(proposed.ServerId), temp, work);
            foreach (var entry in Index("packages", proposed.ServerId).Where(x =>
                !Archives.ServerLogin(x.Path) && x.Path.StartsWith("bin/", StringComparison.OrdinalIgnoreCase) && x.Path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)))
            {
                var rel = "server/" + entry.Path;
                MoveItem(Disk.Child(temp,entry.Path), Disk.Child(next,rel));
                paths.Add(rel);
            }
        }
        var previousFiles = Companions(w.Setup);
        foreach (var f in Companions(proposed).Union(previousFiles, CI))
        {
            if (clientChanged && f.StartsWith("BepInEx/", StringComparison.Ordinal)) continue;
            Require(previousFiles.Contains(f) || !Path.Exists(Disk.Child(root, "client/" + f)),
                "已有同名文件，请先检查：" + f);
            paths.Add("client/" + f);
        }
        StageConfiguration(next, root, root, proposed, work);
        if (w.Setup.HasClient || proposed.HasClient)
        {
            StageBindings(root, w.Setup, next, proposed, work);
            if (w.Setup.HasClient != proposed.HasClient)
                paths.Add(BindingPath(w.Setup.HasClient ? proposed : w.Setup));
        }
        if (checkMods) paths.AddRange(ModSwaps(root, next));
        var snap = new Snapshot(NewId(), id, w.Name, w.Setup, Now(), reason, SaveStamp(root));
        var changed = w with
        {
            Setup = proposed,
            LastCheck = null,
            Problem = null
        };
        EnsureOffline(id);
        work.Token.ThrowIfCancellationRequested();
        if (review != null) Require(ReviewMods(id, work).Stamp == review.Stamp, "后台 MOD 已变化，请重新核对。");
        Swap(stage, snap, paths.ToArray(), () =>
        {
            State.Worlds[State.Worlds.IndexOf(w)] = changed;
            if (clientChanged || serverChanged || review != null) CheckWorld(id, work, false);
            State.Pending.RemoveAll(p => p.WorldId == id);
            Commit(reason, w.Name, id);
        }, keepOld: review != null);
        return changed;
    }
    public World Undo(string snapshot, Work work)
    {
        var prev = State.Snapshots.Single(x => x.Id == snapshot);
        var plan = CheckPlan(prev.Setup, prev.WorldId);
        if (plan.SaveRisk)
            Require(prev.SaveStamp == SaveStamp(WorldPath(prev.WorldId)), "进度已有变化，请从匹配的存档备份创建副本。");
        return Change(prev.WorldId, prev.Setup, work, "撤销搭配，保留进度");
    }
    public void CheckWorld(string id, Work work, bool deep) => CheckWorld(id, work, deep, allowRelocation: false);
    private void CheckWorld(string id, Work work, bool deep, bool allowRelocation)
    {
        var w = State.World(id);
        var root = WorldPath(id);
        var setup = w.Setup;
        var server = Combine(root, "server");
        var client = Combine(root, "client");
        var b = State.Base(setup.BaseId);
        var srv = State.Package(setup.ServerId);
        var enhanced = srv.Kind == "enhanced";
        CheckPlan(setup);
        Require(!enhanced || !InspectMods(w,work).HasChanges, "后台 MOD 已变化，请先在环境配置中核对。");
        Require(File.Exists(Configuration.GameExe(root)) && File.Exists(Combine(server, "config.yaml")),
            "客户端或服务端不完整，请从资料库重建副本。");
        CheckDataRoot(server);
        var yaml = Configuration.Load(Combine(server, "config.yaml"));
        // StageConfiguration writes the new path inside the swap; the post-swap check is strict.
        var gamePath = Configuration.Get(yaml, "launcher", "game_path");
        Require(CI.Equals(gamePath, Configuration.GameExe(root)) ||
            (allowRelocation && Configuration.IsManagedClient(root, gamePath)),
            "登录器指向其他客户端，请修复环境。");
        Configuration.CheckLocal(yaml, setup, enhanced, AllowedApis(setup));
        if (!setup.HasClient)
            Require(!LoaderTraces.Any(x => Path.Exists(Disk.Child(client, x))), "无扩展环境出现额外加载器。");
        var clientFiles = Index("bases", b.Id);
        CheckLayout(w, clientFiles, work);
        if (deep)
            VerifyFiles(client, clientFiles, work, "检查游戏文件", f => f.Shared && State.Schema >= 2 && w.Shared > 0 ?
                ReadBaseFile(b.Id, f) : Disk.Child(client, f.Path));
        else
        {
            var stamps = Disk.Read<List<LocalStamp>>(Combine(root, "client-files.json"));
            Require(stamps.Count == clientFiles.Count, "游戏文件索引不完整。");
            var expected = clientFiles.ToDictionary(f => f.Path, CI);
            foreach (var stamp in stamps)
            {
                Require(expected.Remove(stamp.Rel, out var reference) && reference.Bytes == stamp.Length, "游戏记录与基底不符。");
                if (reference.Shared && State.Schema >= 2 && w.Shared > 0)
                    continue;
                var path = Disk.Child(client, stamp.Rel);
                Disk.NoLinks(path);
                var info = new FileInfo(path);
                Require(info.Exists && info.Length == stamp.Length, "游戏文件缺失或大小变化：" + stamp.Rel);
                if (info.LastWriteTimeUtc.Ticks != stamp.Modified)
                    Require(Disk.Sha(path) == reference.Sha256, "游戏文件发生变化：" + stamp.Rel);
            }
        }
        var files = Index("packages", srv.Id);
        VerifyFiles(server, files.Where(x => x.Path.StartsWith("bin/") && x.Path.EndsWith(".exe") &&
            (!Archives.ServerLogin(x.Path) || File.Exists(Disk.Child(server, x.Path))) ||
            deep && x.Path == "server_data/static.sqlite3").ToList(), work, "检查服务组件");
        if (setup.HasClient)
        {
            Configuration.CheckClient(root, enhanced);
            VerifyFiles(client, Index("packages", setup.FrameworkId).Where(f => deep || f.Path is "winhttp.dll" or "doorstop_config.ini" ||
                f.Path.StartsWith("BepInEx/plugins/") || OfcmInventory.SceneFile(f.Path)).ToList(), work, "检查框架");
        }
        foreach (var slot in setup.Mods.Where(x => x.Enabled))
        {
            var mod = State.Package(slot.PackageId).Mod!;
            // InspectMods checks the entire server package, including scripts and data.
            if (!mod.Client) continue;
            var folder = Disk.Child(root, "client/Mods/OFCM/" + mod.Id);
            ValidateManifest(State.Package(slot.PackageId), slot, folder);
            VerifyFiles(mod.ClientBundle ? client : folder, Index("packages", slot.PackageId).Where(x => x.Path != (mod.ClientBundle ? BundleRoot(mod)+"/mod.json" : "mod.json") && (deep ||
                x.Path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) || x.Path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)))
                .ToList(), work, "检查 Mod");
        }
        if (deep)
        {
            State.Worlds[State.Worlds.IndexOf(w)] = w with
            {
                LastCheck = Now(),
                Problem = null
            };
            Commit("环境完整性检查", w.Name, id);
        }
    }
}
