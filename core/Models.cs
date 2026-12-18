namespace Rf4Hub;

public record FileRecord(string Path, long Bytes, string Sha256, bool Shared = false, long VerifiedWrite = 0);
public record DepotLock(string BuildId, string DepotManifestId, string CacheSha256, int FileCount, long Bytes);
public record ClientReference(int SchemaVersion, string Platform, string GameVersion, string BuildId, string AppId,
    string DepotId, string DepotManifestId, string Review, List<FileRecord> Files, int FileCount = 0, long PayloadBytes = 0);
public record Finding(string Path, string State, bool FromBackup = false);
public record ScanResult(string Directory, string Reference, string Build, string Review, string Version,
    string Verdict, List<Finding> Checks, List<string> Extras, string Depot, bool WithBackup, long Bytes,
    int Total, string? RootServer = null, ServerInspection? Service = null, long LinkableBytes = 0, string LinkReason = "", bool SteamSource = false);
public record ServerInspection(string Version, bool Launcher, bool HasData, bool Standard, bool Enhanced, int ModCount);
public record ClientBase(string Id, string Version, string Build, string Channel, string Source, string Proof,
    string Created, long Bytes, long SharedBytes, int Count, bool Healthy = true, bool Linked = false, bool SteamSource = false);
public record External(string Id, string Name, ScanResult Check, string Added);
public record ServerRelease(string Tag, string GameVersion, string Name, long Bytes, string Sha256, long AssetId = 0);
public record Package(string Id, string Kind, string Version, string Label, string Digest, long Bytes,
    string Created, string GameVersion, ModInfo? Mod = null, string Source = "local",
    string? ServerApi = null, string[]? ClientFeatures = null);
public record ModInfo(string Id, string Name, string Version, string ApiVersion, string GameVersion,
    bool Client, bool Server, bool Required, string[] Dependencies, string[] LoadAfter, string[] Capabilities,
    string[] EntryFiles, string? WireHash, bool NativePatch, bool DefaultEnabled, Dictionary<string, string> Settings,
    bool ClientBundle = false, string? ContentProvider = null, ModContract? Contract = null);
public record Slot(string PackageId, bool Enabled = true, Dictionary<string, string>? Settings = null, bool Automatic = false);
public record Setup(string BaseId, string ServerId, string FrameworkId, string Region, string LogLevel,
    List<Slot> Mods, bool Strict = false, bool KeepPureServer = false, string ClientRevision = "", string ServerRevision = "", string? StockTag = null)
{
    [JsonIgnore] public bool HasClient => FrameworkId.Length > 0;
}
public record World(string Id, string Name, int Cover, Setup Setup, string Created,
    string? LastRun = null, bool Pinned = false, bool Archived = false, long Shared = 0, long Private = 0,
    string? LastCheck = null, string? Problem = null, string? FirstPlayRequest = null);
public record Snapshot(string Id, string WorldId, string Name, Setup Setup, string Created, string Reason,
    string SaveStamp);
public record SavePoint(string Id, string WorldId, string Name, Setup Setup, string Created, string Digest, long Bytes, int Count);
public record PlanMod(string Id, string Version, string Digest, bool Enabled, Dictionary<string, string>? Settings);
public record SharePlan(int Schema, string GameVersion, string Build, string Server, string ServerHash, string Framework,
    string FrameworkHash, string Region, bool Strict, List<PlanMod> Mods, string LogLevel = "info", bool KeepPureServer = false);
public record PlanCheck(SharePlan Plan, Setup Setup, List<string> Missing);
public record PendingChange(string WorldId, string Created, Setup Setup);
public record JobEvent(string When, string Task, string State, string Detail, string? WorldId);
public record Preferences(string Theme = "morning", bool ReducedMotion = false, bool Compact = false, bool Advanced = false,
    bool CheckUpdates = false, int KeepBackups = 0, bool ThemeSelected = false, string Language = "", string Layout = "classic",
    JsonElement[]? LocalThemes = null, string LocalTheme = "", bool ThemeLayout = false,
    string FreeTheme = "", FreeDesign[]? FreeThemes = null,
    string[]? FreeFavorites = null, bool FreeList = false, bool InstallUpdates = false, bool LocalResourcesOnly = false);
public record CommunityMod(string Id, string Name, string Author, string Repo, string Version, string ApiVersion,
    string[] Sides, string[] Categories, string Description);
public record ChangeSet(Setup Proposed, List<string> Client, List<string> Server, List<string> Notices,
    List<string> Blocks, long Additional, long Temporary, bool SaveRisk, List<InstallStep>? Steps = null,
    List<string>? LoadOrder = null, List<string>? AddedDependencies = null, string? MissingMod = null)
{
    public bool RequiresNetwork => Steps?.Any(x => x.Bytes > 0 || x.BuildOnline) == true;
}
public record LiveState(string? WorldId, string Status, bool Busy, string[] Active, int[] Conflicts, string? Panel, bool Ready = false,
    DateTime? GameSince = null, bool Launching = false, bool ExclusiveGame = true, bool Lan = false);
public record ProgressUpdate(string Stage, long Done = 0, long Total = 0, string? Item = null);
public sealed class Work(Action<ProgressUpdate>? onProgress = null, CancellationToken token = default, bool internet = true, bool restricted = false)
{
    public CancellationToken Token => token;
    internal Work LocalOnly() => internet ? new(onProgress, token, false, restricted) : this;
    internal Work RestrictResources() => new(onProgress, token, false, true);
    internal void RequireInternet()
    {
        token.ThrowIfCancellationRequested();
        Require(!restricted, "已启用仅使用本地资源。请导入本地包，或在设置中关闭此选项。");
        Require(internet, "本地材料已变化或不完整，请重新检查后确认联网。");
    }
    private long last;
    public void Report(string stage, long done = 0, long total = 0, string? item = null)
    {
        token.ThrowIfCancellationRequested();
        long now = Environment.TickCount64;
        if (done != 0 && done < total && now - last < 100)
            return;
        last = now;
        onProgress?.Invoke(new(stage, done, total, item));
    }
}

public sealed class Library
{
    public int Schema { get; set; } = 1;
    public bool Packing
    {
        get; set;
    }
    public string? ResourceWorld
    {
        get; set;
    }
    public List<ClientBase> Bases { get; init; } = [];
    public List<External> Externals { get; init; } = [];
    public List<Package> Packages { get; init; } = [];
    public List<World> Worlds { get; init; } = [];
    // Per library, independent of the running process, pin order and successful gameplay.
    public string? SelectedWorldId { get; set; }
    public List<Snapshot> Snapshots { get; init; } = [];
    public List<SavePoint> Backups { get; init; } = [];
    public List<PendingChange> Pending { get; init; } = [];
    public List<JobEvent> Events { get; init; } = [];
    public List<ServerRelease> Releases { get; init; } = [];
    public List<BuildRevision> Revisions { get; init; } = [];
    public string? RevisionsChecked { get; set; }
    public string? OfcmChecked { get; set; }
    public List<CommunityMod> Community { get; init; } = [];
    public List<Vault.ModReceipt> ModReceipts { get; init; } = [];
    public Preferences Preferences { get; set; } = new();
    public string? CheckedAt
    {
        get; set;
    }
    public string? CatalogTime
    {
        get; set;
    }
    public World World(string id) => Worlds.Find(x => x.Id == id) ?? throw new HubError("找不到该环境。");
    public Package Package(string id) => Packages.Find(x => x.Id == id) ?? throw new HubError("资料库缺少配套组件，请重新导入。");
    public ClientBase Base(string id) => Bases.Find(x => x.Id == id) ?? throw new HubError("请先添加已检查的客户端基底。");
    public IEnumerable<Setup> AllSetups() => Worlds.Select(x => x.Setup).Concat(Backups.Select(x => x.Setup)).Concat(Snapshots.Select(x => x.Setup)).Concat(Pending.Select(x => x.Setup));
    public static bool Uses(Setup s, string id) => s.BaseId == id || s.ServerId == id || s.FrameworkId == id || s.Mods.Exists(m => m.PackageId == id);
}
