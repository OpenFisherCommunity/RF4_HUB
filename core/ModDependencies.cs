namespace Rf4Hub;

public sealed partial class Vault
{
    private sealed class MissingManifest(string id) : Exception
    {
        public string Id { get; } = id;
    }

    // A catalog row cannot describe transitive requirements. Inspect the checksum-verified
    // ZIP in staging first, without registering it or changing any environment.
    private async Task<(Setup Setup, List<string> Added)> ResolveDependencies(Setup input, string game,
        Dictionary<string, Package> virtuals, List<InstallStep> steps, List<string> failures, Work work)
    {
        var slots = input.Mods.ToList();
        var chosen = new Dictionary<string, int>(CI);
        var added = new List<string>();
        var processed = new HashSet<string>(CI);
        var queue = new Queue<int>();
        for (int i = 0; i < slots.Count; i++)
        {
            var key = slots[i].PackageId;
            var id = key.StartsWith(ModIntent, StringComparison.Ordinal) ? key[ModIntent.Length..] :
                State.Package(key).Mod?.Id ?? throw new HubError("选中的组件不是 Mod。");
            Require(chosen.TryAdd(id, i), "同一 Mod 只能保留一个版本：" + id);
            queue.Enqueue(i);
        }

        async Task<ModInfo> Manifest(string key)
        {
            if (!key.StartsWith(ModIntent, StringComparison.Ordinal)) return State.Package(key).Mod!;
            if (virtuals.TryGetValue(key, out var prior)) return prior.Mod!;
            Require(virtuals.Count < 24, "请分批添加社区 MOD，每次最多 24 个。");
            var entry = Listed(key[ModIntent.Length..]);
            var local = State.Packages.Where(p => p.Mod?.Id == entry.Id && p.Version == entry.Version).ToArray();
            Require(local.Length <= 1, entry.Name + " 有多个本地包，请手动选择。");
            if (local.Length == 1)
            {
                virtuals.Add(key, local[0]);
                steps.Add(new(key, entry.Name + " " + entry.Version, "已就绪", PackageId:local[0].Id, Digest:local[0].Digest));
                return local[0].Mod!;
            }
            var asset = Sample(entry) ?? CachedMod(entry, work) ?? throw new MissingManifest(entry.Id);
            var path = await ModArchive(entry, asset, work.LocalOnly());
            var preview = ReadPackage(path, work, entry, key);
            virtuals.Add(key, preview);
            var bundled = asset.BundledCommit != null;
            steps.Add(new(key, entry.Name + " " + entry.Version, bundled ? "提取随附示例" : "从缓存安装",
                0, bundled ? "Hub 随附 · " + asset.Tag : entry.Repo, asset, Digest:preview.Digest));
            return preview.Mod!;
        }

        bool client = false, server = false;
        while (queue.TryDequeue(out int index))
        {
            work.Token.ThrowIfCancellationRequested();
            var slot = slots[index];
            var mod = await Manifest(slot.PackageId);
            if (!slot.Enabled || !processed.Add(mod.Id)) continue;
            client |= mod.Client || mod.Required;
            server |= mod.Server;
            foreach (var id in mod.Dependencies)
            {
                if (chosen.TryGetValue(id, out var found))
                {
                    if (slots[found].Enabled) continue;
                    slots[found] = slots[found] with { Enabled = true };
                    added.Add(id);
                    queue.Enqueue(found);
                    continue;
                }
                var matches = State.Packages.Where(p => p.Mod is {} m && m.Id == id &&
                    SupportedApi(m.ApiVersion) && (m.GameVersion == "*" || m.GameVersion == game) && !m.NativePatch).ToArray();
                if (matches.Length > 1)
                {
                    failures.Add(id + " 有多个本地包，请手动选择。");
                    continue;
                }
                if (matches.Length == 0 && !State.Community.Any(m => m.Id == id && SupportedApi(m.ApiVersion)))
                    continue; // PlanCore reports who needs this missing dependency.
                Require(slots.Count < 200, "方案内的 Mod 数量超过上限。");
                chosen.Add(id, slots.Count);
                added.Add(id);
                queue.Enqueue(slots.Count);
                slots.Add(new(matches.FirstOrDefault()?.Id ?? ModIntent + id, Automatic:true));
            }
        }
        var result = input with { Mods = slots };
        if (client && !result.HasClient)
            result = result with { FrameworkId = ClientIntent, ClientRevision = result.ClientRevision is "" ? "latest" : result.ClientRevision };
        if (server && !result.KeepPureServer && (result.ServerId.StartsWith(StockIntent, StringComparison.Ordinal) ||
            result.ServerId != ServerIntent && State.Package(result.ServerId).Kind == "server"))
        {
            var tag = result.ServerId.StartsWith(StockIntent, StringComparison.Ordinal) ?
                result.ServerId[StockIntent.Length..] : State.Package(result.ServerId).Version;
            result = result with { ServerId = ServerIntent, StockTag = tag, ServerRevision = result.ServerRevision is "" ? "latest" : result.ServerRevision };
        }
        return (result, added);
    }
}
