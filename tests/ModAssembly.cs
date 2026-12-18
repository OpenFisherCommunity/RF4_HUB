using System.IO.Compression;
using System.Text.Json;
using Rf4Hub;
using static Scenarios;
using static System.IO.Path;

internal sealed partial class Offline
{
    private sealed class ModReleaseFeed(byte[] zip, string digest) : HttpMessageHandler
    {
        public long Start = -1;
        public int Count;
        public int Lookups;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            if (request.RequestUri!.AbsolutePath.EndsWith("/releases"))
            {
                Lookups++;
                object Asset(int id, long size) => new { id, name = "map-1.0.zip", size, digest = "sha256:" + digest };
                var listing = new[] { new { draft = false, tag_name = "v1.0", assets = new[] {
                    Asset(10, zip.Length), Asset(11, 1L << 30), Asset(12, (1L << 30) + 1) } } };
                return Task.FromResult(new HttpResponseMessage { Content = new StringContent(JsonSerializer.Serialize(listing)) });
            }
            Start = request.Headers.Range?.Ranges.Single().From ?? 0;
            Count++;
            var part = new ByteArrayContent(zip, (int)Start, zip.Length - (int)Start);
            part.Headers.ContentRange = new(Start, zip.Length - 1, zip.Length);
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.PartialContent) { Content = part });
        }
    }

    private void CheckModDownloads()
    {
        const string id = "sample.archive";
        string dir = Combine(temp, "downloads-source"), file = Combine(temp, "archive.zip");
        Disk.Write(Combine(dir, "mod.json"), new { id, version = "1.0", apiVersion = "0.8.0",
            server = new { enabled = true, contentFiles = new[] { "rows.json" } } });
        Disk.Write(Combine(dir, "rows.json"), new { content = Array.Empty<object>() });
        ZipFile.CreateFromDirectory(dir, file);
        var zip = File.ReadAllBytes(file);
        var hash = Disk.Sha(file);
        using var feed = new ModReleaseFeed(zip, hash);
        using var http = new HttpClient(feed);
        using var v = new Vault(Combine(temp, "mod-download")) { ModFeed = http };
        v.State.Community.Add(new(id, "Map", "Example", "https://github.com/example/maps", "1.0", "0.8.0", ["server"], [], ""));
        var offers = v.FindModAssets(id, new()).GetAwaiter().GetResult();
        Expect(offers.Select(a => a.AssetId).SequenceEqual([10L, 11L]), "catalog accepts 1 GiB but rejects one extra byte");
        var part = Combine(v.Root, "downloads", "mod-" + hash + ".part");
        var cached = ChangeExtension(part, "zip");
        Package Install() => v.AcquireMod(id, offers.First(), new()).GetAwaiter().GetResult();
        File.WriteAllBytes(part, new byte[23]);
        Fails(() => Install(), "corrupt prefix must not be imported");
        Expect(!File.Exists(part) && !File.Exists(cached) && v.State.Packages.Count == 0,
            "bad digest clears partial archive before retry");
        File.WriteAllBytes(part, zip[..31]);
        var first = Install();
        Expect(feed.Start == 31 && Disk.Sha(cached) == hash && !File.Exists(part),
            "resume by digest and promote verified bytes");
        Expect(Install().Id == first.Id && feed.Count == 2, "verified MOD cache skips repeated downloads");
        v.ReleaseItem(first.Id);
        var setup = Prepare(v) with { KeepPureServer=true, Mods=[new(Vault.ModIntent+id)] };
        var count = feed.Lookups;
        var plan = v.PreviewInstall(setup,null,null,new()).GetAwaiter().GetResult();
        Expect(plan.MissingMod==null && plan.Steps!.Any(s=>s.Asset?.Sha256==hash) && feed.Lookups==count,
            "verified MOD receipt recovers the manifest without querying the author");
        File.WriteAllBytes(cached, new byte[zip.Length]);
        plan = v.PreviewInstall(setup,null,null,new()).GetAwaiter().GetResult();
        Expect(plan.MissingMod==id && feed.Lookups==count && feed.Count==2, "tampered MOD cache requires explicit acquisition");
    }

    private void ModAssembly()
    {
        var lib = Combine(temp, "mod-assembly");
        Setup chosen;
        using (var v = new Vault(lib))
        {
            var plain = Prepare(v);
            const string tool = "tools/ofcm/scene/ofcm_water_scene.py";
            var client = Add(v, "framework", ("winhttp.dll", "version 0.9"), (tool, "scene"));
            var service = Add(v, "enhanced", ("config.yaml", "launcher: {}"));
            void Replace(Package p) => v.State.Packages[v.State.Packages.FindIndex(x => x.Id == p.Id)] = p;
            Replace(client with { Version = Vault.WaterApi, ClientFeatures = Vault.Client09 });
            Replace(service with { ServerApi = Vault.WaterApi });
            Package Pack(string id, object[] content, string[]? deps = null, string api = Vault.WaterApi, object? runtime = null)
            {
                var dir = Combine(temp, "assembly", id);
                var files = new[] { "rows.json" };
                Disk.Write(Combine(dir, "mod.json"), new
                {
                    id, version = "1.0", apiVersion = api, dependencies = deps ?? [],
                    requiresRuntime = runtime ?? new { },
                    client = new { runtime = "declarative", contentFiles = files },
                    server = new { enabled = true, runtime = "none", contentFiles = files }
                });
                Disk.Write(Combine(dir, "rows.json"), new { content });
                return v.ImportMod(dir, new());
            }
            Package Fish(string id, string api = Vault.WaterApi, bool export = true) =>
                Pack(id, [new { kind = "fish", id = id + ".fish", fishKey = "@silver",
                    properties = new { exportFish = export ? "true" : "false" } }], api: api);
            Package Map(string id, string scene, string provider) =>
                Pack(id, [new { kind = "map", id = id + ".water", sceneName = scene, mapKey = scene,
                    serverLocationKey = id + ".port", data = new
                    {
                        travel = new { mode = "independent" },
                        waterRuntime = new { version = 1, services = new { }, transport = new { } },
                        fishRoster = new[] { new { fishKey = "@silver", providerModId = provider } }
                    }
                }], [provider]);
            var oldWorld = v.Create("Switch", 0, plain, new());
            var upgraded = plain with { FrameworkId = client.Id };
            string root = Combine(v.WorldPath(oldWorld.Id), "client");
            var keep = Put(root, "tools/author/readme.txt", "keep");
            v.Change(oldWorld.Id, upgraded, new());
            v.CheckWorld(oldWorld.Id, new(), false);
            var injected = Put(root, "tools/ofcm/scene/other.py", "extra");
            Fails(() => v.CheckWorld(oldWorld.Id, new(), false), "reject unlisted scene scripts before startup");
            File.Delete(Combine(root, injected.Path));
            Put(root, tool, "other");
            Fails(() => v.CheckWorld(oldWorld.Id, new(), false), "check scene hash in quick check");
            Put(root, tool, "scene");
            v.Change(oldWorld.Id, plain, new());
            Expect(!Directory.Exists(Combine(root, "tools/ofcm/scene")) && File.Exists(Combine(root, keep.Path)),
                "downgrade removes only framework scene files");
            Put(root, tool, "manual");
            Fails(() => v.Change(oldWorld.Id, upgraded, new()), "preserve manual scene directory on upgrade");
            Expect(File.ReadAllText(Combine(root, tool)) == "manual", "leave manual tool intact");
            var legacy = Fish("sample.core", Vault.OfcmVersion);
            var extra = Fish("sample.extra");
            var rods = Pack("sample.rods", [new { kind = "item", id = "sample.rods.one", systemId = "@silver",
                properties = new { exportItem = "true" } }]);
            var lake = Map("sample.coast", "level_coast", "sample.core");
            chosen = plain with { FrameworkId = client.Id, ServerId = service.Id,
                Mods = [new(lake.Id), new(legacy.Id), new(extra.Id), new(rods.Id)] };
            var plan = v.Plan(chosen);
            Expect(plan.Blocks.Count == 0 && plan.LoadOrder![0] == "sample.core",
                "mix 0.8 and 0.9; resolve fish source and separate owner-local keys");
            var water = lake.Mod!.Contract!;
            Expect(water.Waters == 1 && water.Client.Contains("vehicle.seat@1") &&
                water.Server.Contains("water.habitat@1") && water.Server.Contains("water.services@1") &&
                rods.Mod!.Contract!.Client.Contains("placement.item@1"),
                "derive both-side water and item requirements without executing code");

            var old = Add(v, "enhanced", ("config.yaml", "old"));
            Expect(v.Plan(chosen with { ServerId = old.Id }).Blocks.Any(x => x.Contains("water.habitat@1")),
                "a stock version alone cannot prove server support");
            Expect(v.Plan(chosen with { FrameworkId = plain.FrameworkId }).Blocks.Any(x => x.Contains("map.primary@1")),
                "old framework cannot launch a primary map");
            var duplicate = Map("sample.twin", "level_coast", "sample.core");
            Expect(v.Plan(chosen with { Mods = [..chosen.Mods, new(duplicate.Id)] }).Blocks.Any(x =>
                x.Contains("sample.coast") && x.Contains("sample.twin") && x.Contains("level_coast")),
                "conflicting map route identifies both packages");
            Expect(v.Plan(chosen with { Mods = [..chosen.Mods, new(duplicate.Id, false)] }).Blocks.Count == 0,
                "disabled packages do not claim routes");
            var hidden = Fish("sample.hidden", export:false);
            var secret = Map("sample.other", "level_other", "sample.hidden");
            Expect(v.Plan(chosen with { Mods = [new(secret.Id), new(hidden.Id)] }).Blocks.Any(x =>
                x.Contains("sample.hidden") && x.Contains("sample.other")), "private fish cannot satisfy a map dependency");
            Expect(v.Plan(chosen with { Mods = [new(lake.Id), new(legacy.Id, false), new(extra.Id)] }).Blocks.Any(x =>
                x.Contains("sample.core")), "another author with the same alias cannot replace a disabled provider");

            var row = new { kind = "item", id = "sample.repeat.rod", systemId = "@rod" };
            Fails(() => Pack("sample.repeat", [row, row]), "same-side duplicate content id rejected at import");
            var future = Pack("sample.future", [], runtime:new { server = new[] { "water.habitat@2" } });
            Expect(v.Plan(chosen with { Mods = [new(future.Id)] }).Blocks.Any(x => x.Contains("water.habitat@2")),
                "future contract is blocked before installation");
            Fails(() => Pack("sample.invalid", [], runtime: new { server = "water.habitat@1" }),
                "malformed feature declaration fails on import");
            var stable = Vault.PreviewBaseline;
            var revision = new string('d', 40);
            v.State.OfcmChecked = Rf4Hub.Guard.Now();
            v.State.Revisions.AddRange([
                stable with { Release = stable.Release! with { Tag = "v0.8.0", Preview = false } },
                stable with { Commit = revision, Api = Vault.WaterApi,
                    Release = stable.Release! with { Tag = "preview-" + revision[..12] } }
            ]);
            Replace(v.State.Package(client.Id) with { Source = revision, GameVersion = stable.Game });
            Replace(v.State.Package(service.Id) with { Source = revision, Version = stable.ServerVersion });
            var auto = chosen with { FrameworkId = Vault.ClientIntent, ClientRevision = "latest",
                ServerId = Vault.ServerIntent, ServerRevision = "latest", StockTag = stable.Stock };
            var compatible = v.PreviewInstall(auto, null, null, new()).GetAwaiter().GetResult();
            Expect(compatible.Blocks.Count == 0 && compatible.Steps!.Count(x => x.Revision?.Commit == revision) == 2,
                "latest resolves compatible published pair ahead of an old stable release");
            var pinned = v.PreviewInstall(auto with { ServerRevision = stable.Commit }, null, null, new()).GetAwaiter().GetResult();
            Expect(pinned.Steps!.Any(x => x.Key == Vault.ServerIntent && x.Revision?.Commit == stable.Commit) &&
                pinned.Blocks.Any(x => x.Contains("water.habitat@1")), "keep explicit old pins and explain missing features");
            v.Commit();
        }
        using var reopened = new Vault(lib);
        Expect(reopened.Plan(chosen).Blocks.Count == 0, "rebuild object index after reopening the library");
        Expect(reopened.Plan(chosen with { Mods = [new(chosen.Mods[0].PackageId)] }).Blocks.Any(x => x.Contains("sample.core")),
            "reopened library still checks explicit map providers");
    }
}
