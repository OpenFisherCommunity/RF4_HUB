namespace Rf4Hub;

public record InstallStep(string Key, string Label, string Action, long Bytes = 0, string Source = "",
    Vault.ModAsset? Asset = null, BuildRevision? Revision = null, string? PackageId = null, string? Digest = null,
    ServerSource? Stock = null, bool BuildOnline = false);
public sealed partial class Vault
{
    private const string NeedScene = "从源码构建 OFCM 0.9 需要完整的场景运行库，请选择对应的发布包或完整本地目录。";

    // Temporary selection keys are valid only in the planner. The persisted
    // setup, including queued work, always references verified package ids.
    public const string ClientIntent = "@client";
    public const string ServerIntent = "@enhanced";
    public const string StockIntent = "@stock:";
    public const string ModIntent = "@mod:";
    public string OfflineClient => Combine(Root, "components", "client-" + GameVersion + "-" + OfcmVersion + ".zip");

    // Inspect only known local locations. Never load a DLL, extract a ZIP or
    // traverse arbitrary game folders during a preview.
    private IEnumerable<string> ClientCandidates(string? game)
    {
        var water = Combine(Root, "components", "client-" + GameVersion + "-" + WaterApi + ".zip");
        yield return water;
        yield return Combine(AppContext.BaseDirectory, "components", GetFileName(water));
        yield return OfflineClient;
        yield return Combine(AppContext.BaseDirectory, "components", GetFileName(OfflineClient));
        foreach (var entry in State.Externals.Where(x => x.Check.Version == GameVersion))
            yield return entry.Check.Directory;
        foreach (var b in State.Bases.Where(x => x.Version == GameVersion && x.Healthy).OrderByDescending(x => x.Id == game))
            yield return b.Source;
    }
    private static bool MatchesClient(string path, bool selected, bool build)
    {
        var files = (build ? BootstrapFiles.Take(2) : BootstrapFiles).Concat(RuntimeFiles);
        if (Directory.Exists(path))
        {
            var root = selected ? Archives.FindRoot(path, "BepInEx/core") : path;
            foreach (var file in files)
            {
                var full = Combine(root, file);
                if (!File.Exists(full)) return false;
                Disk.NoLinks(full);
            }
            return build || SupportedApi(ApiVersion(Combine(root, ApiAssembly)));
        }
        using var zip = System.IO.Compression.ZipFile.OpenRead(path);
        if (zip.Entries.Count is 0 or > 12000) return false;
        var entries = zip.Entries.Where(e => e.Length > 0).ToDictionary(e => e.FullName.Replace('\\', '/'), CI);
        const string marker = "BepInEx/interop/UnityEngine.CoreModule.dll";
        var roots = entries.Keys.Where(x => x.EndsWith("/" + marker, StringComparison.OrdinalIgnoreCase))
            .Select(x => x[..^marker.Length]).Where(x => x.Count(c => c == '/') == 1);
        var prefix = entries.ContainsKey(marker) ? "" : roots.SingleOrDefault();
        if (prefix == null || !files.All(f => entries.ContainsKey(prefix + f))) return false;
        if (build) return true;
        var api = entries[prefix + ApiAssembly];
        if (api.Length > 4 << 20) return false;
        using var stream = api.Open();
        var bytes = new byte[api.Length];
        stream.ReadExactly(bytes);
        return SupportedApi(ApiVersion(new MemoryStream(bytes, false)));
    }
    private string ClientSource(string? selected, string? game = null, bool build = false, bool playerOnly = false,
        Action<OfcmInventory?>? inspect = null, bool water = false)
    {
        bool manual = !string.IsNullOrWhiteSpace(selected);
        IEnumerable<string> candidates = manual ? [selected!] : (build ? State.Packages
            .Where(p => p.Kind == "framework" && p.GameVersion == GameVersion)
            .Select(p => PackagePath(p.Id)) : Enumerable.Empty<string>()).Concat(ClientCandidates(game));
        if (build && !manual)
        {
            var leaf = "interop-" + GameVersion;
            candidates = candidates.Concat([Combine(Root, "components", leaf), Combine(AppContext.BaseDirectory, "components", leaf)])
                .Concat(ClientCandidates(game).Where(Directory.Exists).Select(dir => Combine(dir, "BepInEx/interop")));
        }
        foreach (var path in candidates.Distinct(CI))
        {
            if (string.IsNullOrEmpty(path) || !IsPathFullyQualified(path) || path.StartsWith(@"\\") || !Path.Exists(path))
                continue;
            try
            {
                var local = Disk.Input(path);
                if (build && InteropOnly(local))
                {
                    if (water && !playerOnly)
                    {
                        if (!manual) continue;
                        throw new HubError(NeedScene);
                    }
                    OfcmInventory.CheckReferences(local, bare:true, playerOnly:playerOnly, water:water);
                    return local;
                }
                if (!manual && !MatchesClient(local, false, build)) continue;
                var inventory = OfcmInventory.Preview(local, GameVersion, build, playerOnly, water);
                if (build && water && !playerOnly && (inventory?.Api != WaterApi || !inventory.Features.Contains("map.primary@1")))
                {
                    if (!manual) continue;
                    throw new HubError(NeedScene);
                }
                inspect?.Invoke(inventory);
                return local;
            }
            catch (Exception e) when (e is IOException or HubError or UnauthorizedAccessException or
                InvalidDataException or ArgumentException or InvalidOperationException or BadImageFormatException)
            {
                if (manual) throw e as HubError ?? new HubError("无法读取客户端运行库，请检查目录权限或 ZIP 是否完整。");
                // An obsolete optional pack must not mask the next valid source.
            }
        }
        return "";
    }
    internal Package? InstalledClient(string version) => State.Packages.Where(p =>
        p.Kind == "framework" && p.GameVersion == version && SupportedApi(p.Version))
        .OrderByDescending(p => p.Version == WaterApi).FirstOrDefault();

    // A stock tag can have several builds. Reuse only the pinned simulator + overlay pair.
    internal static bool PinnedBuild(Package p) =>
        p.Kind == "enhanced" && p.Version == EnhancedBuild && p.Source == FrameworkPin;
    internal Package? InstalledEnhanced(string version) =>
        State.Packages.Find(p => p.GameVersion == version && PinnedBuild(p));

    public bool HasLocalClient() => ClientSource(null, build:true,playerOnly:true).Length != 0;
    public Package PrepareClient(Work work) => ImportFramework(ClientSource(null), work);

    public static bool NeedsPreparation(Setup s) => s.ServerId.StartsWith('@') ||
        s.FrameworkId.StartsWith('@') || s.Mods.Any(m => m.PackageId.StartsWith('@'));

    public async Task<ChangeSet> PreviewInstall(Setup s, string? existing, string? source, Work work)
    {
        Require(s.Mods.Count <= 200 && s.Mods.Count(m => m.PackageId.StartsWith(ModIntent, StringComparison.Ordinal)) <= 24,
            "请分批添加社区 MOD，每次最多 24 个。");
        var version = State.Base(s.BaseId).Version;
        var virtuals = new Dictionary<string, Package>();
        var steps = new List<InstallStep>();
        var failures = new List<string>();
        (Setup Setup, List<string> Added) resolved;
        work = work.LocalOnly();
        try { resolved = await ResolveDependencies(s, version, virtuals, steps, failures, work); }
        catch (MissingManifest pending)
        {
            return new(s, [], [], [], ["需要先取得 MOD 包才能检查前置。"], 0, 0, false, [], MissingMod:pending.Id);
        }
        s = resolved.Setup;
        Package Stub(string id, string kind, string label, string ver, long size, ModInfo? mod = null) =>
            new(id, kind, ver, label, "", size, "", version, mod);
        void Stock(string tag)
        {
            string id = StockIntent + tag;
            var ready = State.Packages.Find(p => p.Kind == "server" && p.Version == tag && p.GameVersion == version);
            var rel = State.Releases.Find(r => r.Tag == tag && r.GameVersion == version);
            Require(ready != null || rel != null, "缺少匹配的纯净版服务端，请刷新版本或导入完整包。");
            virtuals[id] = ready ?? Stub(id, "server", "纯净版", tag, 3 * rel!.Bytes);
            string label = "服务端 · 纯净版 " + tag;
            if (ready != null)
            {
                steps.Add(new(id, label, "已就绪", PackageId:ready.Id, Digest:ready.Digest));
                return;
            }
            var stock = CheckServer(rel!, work);
            var action = stock.Kind switch
            {
                "offline" or "library" or "bundled" => "使用本地服务包",
                "cache" or "complete" => "从缓存安装",
                "invalid" => "本地服务包校验失败。请选择匹配的原始 ZIP 或明确选择重新下载。",
                "partial" => "尝试续传",
                _ => "下载并校验"
            };
            if (stock.Kind == "invalid") failures.Add(action);
            steps.Add(new(id, label, action, stock.Kind is "partial" or "missing" ? stock.Bytes : 0,
                stock.Local ? stock.ResourceName ?? rel!.Name : "GitHub · OpenFisherCommunity", Stock:stock));
        }

        var wantsClient = s.FrameworkId == ClientIntent && s.ClientRevision != "";
        var wantsServer = s.ServerId == ServerIntent && s.ServerRevision != "";
        // "latest" is resolved from the local catalog. Refreshing that catalog is a separate action.
        // An older stable release can rank before a newer compatible preview.
        // Only resolve floating choices; never change a user's explicit pin.
        var needsWater = s.Mods.Where(slot => slot.Enabled)
            .Any(slot => (virtuals.GetValueOrDefault(slot.PackageId) ?? State.Package(slot.PackageId)).Mod?.ApiVersion == WaterApi);
        var paired = wantsClient && wantsServer && s.ClientRevision == "latest" && s.ServerRevision == "latest";
        BuildRevision Pick(string value, string kind, string? tag = null)
        {
            if (value != "latest") return Revision(value, tag);
            var local = Builds().FirstOrDefault(r => (tag == null || tag == r.Stock) &&
                (!needsWater || r.Api == WaterApi) && (paired
                    ? Built("enhanced", r) != null && Built("framework", r) != null
                    : Built(kind, r) != null));
            if (local != null) return local;
            if (needsWater && Builds().FirstOrDefault(r => r.Api == WaterApi &&
                r.Release is { Archived: false } && (tag == null || r.Stock == tag)) is { } compatible)
                return compatible;
            return Revision("", tag);
        }
        if (s.FrameworkId == ClientIntent)
        {
            Require(version == GameVersion, "当前版本缺少匹配的客户端增强组件。");
            var client = wantsClient ? Pick(s.ClientRevision, "framework", paired ? s.StockTag : null) : null;
            var available = client == null ? InstalledClient(version) : Built("framework", client);
            var path = "";
            OfcmInventory? inventory = null;
            try
            {
                if (available == null)
                    path = ClientSource(source, s.BaseId, wantsClient, client?.Release != null,
                        manifest => inventory = manifest, client?.Api == WaterApi);
            }
            catch (HubError ex) { failures.Add(ex.Message); }
            if (client?.Release==null && InteropOnly(path))
            {
                var cached = VerifiedTool(BepRuntime, work);
                steps.Add(new("tool", BepRuntime.Name, cached ? "校验缓存" : "下载并校验", cached ? 0 : BepRuntime.Bytes));
            }
            var api = available?.Version ?? client?.Api ?? inventory?.Api ?? OfcmVersion;
            if (client is { Api: WaterApi, Release: null } && available == null && path.Length == 0 && failures.Count == 0)
                failures.Add(NeedScene);
            virtuals[ClientIntent] = available ?? Stub(ClientIntent, "framework", "客户端 MOD 增强版", api, 192L << 20)
                with { ClientFeatures = api == WaterApi ? client?.Release != null ? Client09 : inventory?.Features : null };
            if (client!=null && !CanPrepare(client,true)) failures.Add("此预览版已下架，请选择可用版本。");
            var asset=client?.Release?.Client;
            steps.Add(new(ClientIntent, "客户端 · MOD 增强版 " + api,
                available != null ? "已就绪" : path.Length == 0 ? "缺少本地组件" :
                asset!=null ? "安装发布包" : wantsClient ? "下载源码并构建" : "复用本地组件",
                available==null && asset!=null && !VerifiedAsset(asset,work) ? asset.Bytes : 0, path, Revision:client,
                BuildOnline:available == null && wantsClient && asset == null));
            if (available == null && path.Length == 0 && failures.Count==0)
                failures.Add(string.IsNullOrWhiteSpace(source)
                    ? "客户端增强需要匹配的本机运行组件。可在这里指定已有增强客户端或离线包。"
                    : "所选客户端组件不完整或版本不匹配，请重新选择。");
        }
        if (s.ServerId.StartsWith(StockIntent, StringComparison.Ordinal))
            Stock(s.ServerId[StockIntent.Length..]);
        if (s.ServerId == ServerIntent)
        {
            var server = wantsServer ? Pick(s.ServerRevision, "enhanced", s.StockTag) : Fallback;
            Require(version == server.Game, "游戏版本与服务端增强不匹配。");
            var ready = Built("enhanced", server);
            if (ready == null)
            {
                Stock(server.Stock);
                foreach (var tool in new[] { GoTool, GitTool })
                {
                    if (tool == GitTool && SystemGit() != null)
                        continue;
                    var cached = VerifiedTool(tool,work);
                    steps.Add(new("tool", tool.Name, cached ? "校验缓存" : "下载构建工具", cached ? 0 : tool.Bytes));
                }
            }
            virtuals[ServerIntent] = ready ?? Stub(ServerIntent, "enhanced", "服务端 MOD 增强版", server.Stock, 130L << 20)
                with { ServerApi = server.Api };
            if (!CanPrepare(server,false)) failures.Add("此预览版已下架，请选择可用版本。");
            steps.Add(new(ServerIntent, "服务端 · MOD 增强版 " + server.Stock,
                ready!=null ? "已就绪" : server.Release!=null ? "应用补丁并构建" : "下载源码并构建",
                ready==null && server.Release is {} release && !VerifiedAsset(release.Overlay,work) ? release.Overlay.Bytes : 0,
                Revision:server, BuildOnline:ready==null));
        }
        if (steps.Any(x => x.Key == ClientIntent && x.Action == "下载源码并构建") &&
            SystemGit() == null && !steps.Any(x => x.Label == GitTool.Name))
            steps.Insert(0,new("tool", GitTool.Name, "下载构建工具", VerifiedTool(GitTool, work) ? 0 : GitTool.Bytes));
        var plan = PlanCore(s, existing, virtuals);
        plan.Blocks.AddRange(failures);
        if (!string.IsNullOrEmpty(existing) && plan.Blocks.Count == 0)
        {
            try { CheckRetirement(existing, s, key => virtuals.GetValueOrDefault(key) ?? State.Package(key), work); }
            catch (HubError e) { plan.Blocks.Add(e.Message); }
        }
        long staging = steps.Any(x => x.Key == ServerIntent && x.Action != "已就绪") ? BuildSpace : 0;
        if (steps.Any(x => x.Key == ClientIntent && x.Action != "已就绪")) staging += 768L << 20;
        return plan with
        {
            Steps = steps,
            AddedDependencies = resolved.Added,
            Temporary = plan.Temporary + staging + steps.Sum(x => x.Stock?.Bytes ?? x.Bytes) * 3
        };
    }


    public async Task<Setup> Provision(ChangeSet plan, string? existing, Work work)
    {
        Require(plan.Blocks.Count == 0, "请先解决预览中的问题。");
        if (plan.RequiresNetwork) work.RequireInternet();
        else work = work.LocalOnly();
        Disk.Space(Root, plan.Temporary);
        var ids = new Dictionary<string, string>();
        var s = plan.Proposed;
        var version = State.Base(s.BaseId).Version;
        foreach (var step in plan.Steps ?? [])
        {
            work.Token.ThrowIfCancellationRequested();
            var key = step.Key;
            if (step.Revision is {} locked)
            {
                var current = Revision(locked.Commit);
                Require(current.Api == locked.Api && current.Stock == locked.Stock && current.Simulator == locked.Simulator &&
                    current.Release?.Client == locked.Release?.Client && current.Release?.Overlay == locked.Release?.Overlay,
                    "增强版本信息已变更，请重新预览。");
            }
            if (key == "tool")
                continue;
            work.Report("准备 " + step.Label);
            Package item;
            if (key == ClientIntent)
                item = step.Revision is {} client ? await BuildClient(client.Commit, step.Source,
                    step.BuildOnline || step.Bytes > 0 ? work : work.LocalOnly()) :
                    InstalledClient(version) ?? ImportFramework(step.Source, work);
            else if (key == ServerIntent)
            {
                var server = step.Revision ?? throw new HubError("请重新预览。");
                item = Built("enhanced", server) ?? await BuildEnhanced(ids[StockIntent + server.Stock], null, work, server);
            }
            else if (key.StartsWith(StockIntent, StringComparison.Ordinal))
            {
                item = step.PackageId != null ? State.Package(step.PackageId) :
                    await InstallServer(step.Stock ?? throw new HubError("请重新预览。"), work);
                Require(item.Kind == "server" && item.Version == key[StockIntent.Length..] && item.GameVersion == version &&
                    (step.Digest == null || item.Digest == step.Digest), "服务版本已变化，请重新检查。");
            }
            else
            {
                var entry = Listed(key[ModIntent.Length..]);
                if (step.PackageId is {} pinned)
                    item = State.Package(pinned);
                else
                {
                    var asset = step.Asset ?? throw new HubError("请重新预览社区 MOD。");
                    Require((asset.BundledCommit != null ? Sample(entry) == asset : entry.Repo == step.Source),
                        "请重新预览社区 MOD。");
                    item = ImportMod(await ModArchive(entry, asset, work.LocalOnly()), work, entry);
                }
                Require(item.Digest == step.Digest && item.Mod?.Id == entry.Id && item.Version == entry.Version,
                    "请重新预览社区 MOD。");
            }
            ids.Add(key, item.Id);
        }
        string Resolve(string key) => ids.GetValueOrDefault(key, key);
        var result = s with
        {
            ClientRevision = plan.Steps?.FirstOrDefault(x=>x.Key==ClientIntent)?.Revision?.Commit ?? s.ClientRevision,
            ServerRevision = plan.Steps?.FirstOrDefault(x=>x.Key==ServerIntent)?.Revision?.Commit ?? s.ServerRevision,
            ServerId = Resolve(s.ServerId),
            FrameworkId = Resolve(s.FrameworkId),
            Mods = s.Mods.Select(m => m with { PackageId = Resolve(m.PackageId) }).ToList()
        };
        work.Token.ThrowIfCancellationRequested();
        CheckPlan(result, existing);
        return result;
    }
}
