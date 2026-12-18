namespace Rf4Hub;

// The state file is the commit point. Directories only become visible after the
// final rename. Removed versions are purged after the commit succeeds.
public sealed partial class Vault : IDisposable
{
    private readonly FileStream lease;
    public string Root
    {
        get;
    }
    private string StateFile => Combine(Root, "library.json");
    public Library State
    {
        get; private set;
    }
    public static string Catalog => Combine(AppContext.BaseDirectory, "catalog");
    public Vault(string root, bool existingOnly = false)
    {
        Root = Disk.Canonical(root);
        Require(!Root.StartsWith(@"\\") && GetPathRoot(Root) != Root, "请选择本机磁盘上的独立资料目录。");
        Disk.NoLinks(Root);
        var marker = Combine(Root, ".hub");
        if (existingOnly)
        {
            Disk.NoLinks(marker);
            Disk.NoLinks(StateFile);
            Require(File.Exists(marker) && File.Exists(StateFile),
                "请选择包含 .hub 和 library.json 的原资料库文件夹。");
        }
        else Directory.CreateDirectory(Root);
        if (!File.Exists(marker))
        {
            Require(!existingOnly, "原资料库不可用。");
            Require(!Directory.EnumerateFileSystemEntries(Root).Any(), "资料目录不是空目录，请新建独立文件夹。");
            File.WriteAllText(marker, "RF4 Hub workspace 1");
        }
        Require(File.ReadAllText(marker) == "RF4 Hub workspace 1", "资料目录版本无法识别。");
        try
        {
            lease = new FileStream(Combine(Root, ".lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        catch (IOException) { throw new HubError("资料库已在其他窗口打开，请切换到该窗口。"); }
        try
        {
            foreach (var part in new[] { "bases", "packages", "worlds", "saves", "staging", "downloads", "reports", "recovery" })
            {
                Disk.NoLinks(Combine(Root, part));
                Directory.CreateDirectory(Combine(Root, part));
            }
            Disk.NoLinks(Combine(Root, "resources"));
            Disk.NoLinks(StateFile);
            Require(!existingOnly || File.Exists(StateFile), "原资料库不可用。");
            State = File.Exists(StateFile) ? ReadState() : new Library { Schema = 2 };
            Require(State.Schema is 1 or 2 or 3, "请使用支持此资料库版本的 Hub。");
            var bundled = Combine(Catalog, "mods", "community.json");
            if (State.Community.Count == 0 && File.Exists(bundled))
                State.Community.AddRange(Disk.Read<List<CommunityMod>>(bundled).Where(m => ValidRepo(m.Repo)));
            if (State.Releases.Count == 0)
                State.Releases.AddRange(Disk.Read<List<ServerRelease>>(Combine(Catalog, "servers", "stable.json")));
            IncludePortrait();
            Require(!State.Bases.Any(b => b.Linked) || (State.Schema == 3 && !State.Packing),
                "链接资源的资料库版本异常。");
            Recover();
            if (State.ResourceWorld is { } active && State.Base(State.World(active).Setup.BaseId) is { Linked: true } linked)
            {
                if (Runtime().WorldId == active) AttachLinks(State.World(active), linked, new());
                else ReturnAssets();
            }
            if (State.Packing)
                CompactAssets();
            if (!File.Exists(StateFile))
                Commit();
        }
        catch { ReleaseLocks(); lease.Dispose(); throw; }
    }
    public void Dispose()
    {
        ReleaseLocks();
        lease.Dispose();
    }
    public string Location(string group, string id)
    {
        Require(group is "bases" or "worlds" or "packages" or "saves" or "staging" &&
                Guid.TryParseExact(id, "N", out _), "资料索引错误。");
        string path = Combine(Root, group, id);
        Disk.NoLinks(path);
        return path;
    }
    public string WorldPath(string id) => Location("worlds", id);
    public string PackagePath(string id) => Combine(Location("packages", id), "files");
    public string BasePath(string id) => Combine(Location("bases", id), "files");
    public string SavePath(string id) => Combine(Location("saves", id), "data");
    public void Commit(string? task = null, string detail = "", string? world = null, string status = "ok")
    {
        if (task != null)
        {
            State.Events.Insert(0, new(Now(), task, status, detail, world));
            if (State.Events.Count > 280)
                State.Events.RemoveRange(280, State.Events.Count - 280);
        }
        Disk.Write(StateFile, State);
    }
    private Library ReadState()
    {
        var state = Disk.Read<Library>(StateFile);
        // Pre-0.3 profiles only offered dark colors. Start in daylight until the user chooses a palette.
        if (!state.Preferences.ThemeSelected)
            state.Preferences = state.Preferences with { Theme = "morning" };
        return state;
    }
    public void Reload()
    {
        State = ReadState();
        IncludePortrait();
    }
    internal static string Title(string name)
    {
        name = name.Trim();
        Require(name.Length is > 0 and <= 40 && !name.Any(char.IsControl), "名称请使用 1–40 个可见字符。");
        return name;
    }
    private string Unique(string name)
    {
        name = Title(name);
        Require(State.Worlds.All(w => !CI.Equals(w.Name, name)), "已有同名环境，请换一个名称。");
        return name;
    }
    public sealed class Stage : IDisposable
    {
        public string Path
        {
            get;
        }
        private readonly Vault vault;
        public Stage(Vault store)
        {
            vault = store;
            Path = vault.Location("staging", NewId());
            Directory.CreateDirectory(Path);
        }
        public void Dispose()
        {
            try
            {
                if (!File.Exists(Combine(Path, "operation.json")))
                    vault.DiscardStage(Path);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
    private void DiscardStage(string stage)
    {
        var id = GetFileName(stage);
        Require(Guid.TryParseExact(id, "N", out _) && CI.Equals(stage, Location("staging", id)), "仅清理 Hub 临时目录。");
        if (!Directory.Exists(stage))
            return;
        // Git objects and Go's module ZIP entries can be read-only on Windows.
        foreach (var objects in new[] { Combine(stage,"sim",".git","objects"),
            Combine(stage,"ofcm",".git","objects"), Combine(stage,"gp","pkg","mod") })
        {
            if (!Directory.Exists(objects))
                continue;
            foreach (var path in Disk.Files(objects))
            {
                var flags = File.GetAttributes(path);
                if (flags.HasFlag(FileAttributes.ReadOnly))
                    File.SetAttributes(path, flags & ~FileAttributes.ReadOnly);
            }
        }
        Disk.Remove(Root, stage);
    }
    private record Journal(string WorldId, string CommitId, string[] Entries, bool KeepOld = false, string[]? Added = null);
    private void Recover()
    {
        foreach (var stage in Directory.EnumerateDirectories(Combine(Root, "staging")))
        {
            Disk.NoLinks(stage);
            var record = Combine(stage, "operation.json");
            if (!File.Exists(record))
            {
                // Never discard a possible rollback tree without its journal.
                if (Guid.TryParseExact(GetFileName(stage), "N", out _) && !Directory.Exists(Combine(stage, "old")))
                {
                    try
                    {
                        DiscardStage(stage);
                    }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
                continue;
            }
            var op = Disk.Read<Journal>(record);
            if (!State.Snapshots.Exists(x => x.Id == op.CommitId))
                Rollback(stage, op);
            else
                Preserve(stage, op);
            File.Delete(record);
            DiscardStage(stage);
            Commit("恢复中断的操作", State.World(op.WorldId).Name, op.WorldId);
        }
    }
    private void Preserve(string stage, Journal op)
    {
        var old = Combine(stage, "old");
        if (!op.KeepOld || !Directory.Exists(old))
            return;
        Require(Guid.TryParseExact(op.CommitId, "N", out _), "无效的恢复记录。");
        var target = Combine(Root, "recovery", op.CommitId);
        Disk.NoLinks(target);
        Directory.Move(old, target);
    }
    private static void MoveItem(string from, string to)
    {
        Directory.CreateDirectory(GetDirectoryName(to)!);
        if (Directory.Exists(from))
            Directory.Move(from, to);
        else
            File.Move(from, to);
    }
    private void Rollback(string stage, Journal op)
    {
        var world = WorldPath(op.WorldId);
        foreach (var item in op.Entries.Reverse())
        {
            var target = Disk.Child(world, item);
            var old = Disk.Child(Combine(stage, "old"), item);
            var next = Disk.Child(Combine(stage, "new"), item);
            Disk.NoLinks(target);
            // Pre-0.4.3 journals kept markers next to the staged files.
            var added = op.Added?.Contains(item, CI) ?? File.Exists(next + ".added");
            if (!Path.Exists(next) && Path.Exists(target) && (Path.Exists(old) || added))
                MoveItem(target, next);
            if (Path.Exists(old))
                MoveItem(old, target);
        }
    }
    private void Swap(Stage stage, Snapshot snap, string[] entries, Action commit, bool keepOld = false)
    {
        var world = WorldPath(snap.WorldId);
        var added = new List<string>();
        string record = Combine(stage.Path, "operation.json");
        foreach (var rel in entries)
        {
            var target = Disk.Child(world, rel);
            Disk.NoLinks(target);
            if (!Path.Exists(target)) added.Add(rel);
        }
        var op = new Journal(snap.WorldId, snap.Id, entries, keepOld, [..added]);
        Disk.Write(record, op);
        try
        {
            foreach (var rel in entries)
            {
                var target = Disk.Child(world, rel);
                var next = Disk.Child(Combine(stage.Path, "new"), rel);
                if (Path.Exists(target))
                    MoveItem(target, Disk.Child(Combine(stage.Path, "old"), rel));
                if (Path.Exists(next))
                    MoveItem(next, target);
            }
            State.Snapshots.Add(snap);
            commit();
        }
        catch
        {
            Reload();
            Rollback(stage.Path, op);
            File.Delete(record);
            throw;
        }
        Preserve(stage.Path, op);
        File.Delete(record);
    }
}
