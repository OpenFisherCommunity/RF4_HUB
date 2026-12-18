using System.IO.Compression;
using System.Text.Json;
using Rf4Hub;
using static Scenarios;
using static Rf4Hub.Guard;
using static System.IO.Path;

internal sealed partial class Offline
{
    private readonly string temp = Combine(GetTempPath(), "rf4-hub-offline-" + NewId());
    private string Root => Combine(temp, "library");
    private static FileRecord Put(string root, string rel, string text)
    {
        var f = Disk.Child(root, rel);
        Directory.CreateDirectory(GetDirectoryName(f)!);
        File.WriteAllText(f, text);
        return new(rel, new FileInfo(f).Length, Disk.Sha(f));
    }

    private static Package Add(Vault v, string type, params (string Path, string Text)[] entries)
    {
        var id = NewId();
        var files = entries.Select(x => Put(v.PackagePath(id), x.Path, x.Text)).ToList();
        var p = new Package(id, type, "1.0.0", type, Disk.Digest(files), files.Sum(x => x.Bytes), Now(), "4.0.25034");
        Disk.Write(Combine(v.Location("packages", id), "index.json"), files);
        v.State.Packages.Add(p);
        return p;
    }

    private static Setup Prepare(Vault v)
    {
        string id = NewId();
        var game = Put(v.BasePath(id), "rf4_x64.exe", "stub only - never executed");
        var b = new ClientBase(id, "4.0.25034", "test-build", "test", "private", "test", Now(), game.Bytes, 0, 1);
        Disk.Write(Combine(v.Location("bases", id), "index.json"), new[] { game });
        v.State.Bases.Add(b);
        var srv = Add(v, "server", ("bin/launcher.exe", "not a program"), ("config.yaml", "launcher: {}\n"),
            ("server_data/static.sqlite3", "fixture"));
        var fw = Add(v, "framework", ("winhttp.dll", "stub"));
        v.Commit();
        return new(b.Id, srv.Id, fw.Id, "CN", "info", []);
    }
    private Package Mod(Vault v, string name, string[]? deps = null, string[]? after = null)
    {
        var dir = Combine(temp, "mods", name);
        Disk.Write(Combine(dir, "mod.json"), new
        {
            id = name,
            name,
            version = "1.0",
            gameVersion = "4.0.25034",
            apiVersion = "0.8.0",
            dependencies = deps ?? [],
            loadAfter = after ?? [],
            client = new
            {
                enabled = true,
                entry = "ui.txt"
            },
            settings = new
            {
                zoom = "1",
                password = "0",
                folder = "private"
            }
        });
        Put(dir, "ui.txt", "data");
        return v.ImportMod(dir, new());
    }
    private void CheckModResolution(Vault v, Setup setup, Package a, Package b, Package c)
    {
        ChangeSet Preview(params Slot[] slots) =>
            v.PreviewInstall(setup with { Mods = [..slots] }, null, null, new()).GetAwaiter().GetResult();
        var resolved = Preview(new Slot(c.Id));
        Expect(resolved.Blocks.Count == 0 && resolved.LoadOrder!.SequenceEqual(["demo.b","demo.a","demo.c"]) &&
            resolved.Proposed.Mods.Count(x => x.Automatic) == 2 && setup.Mods.Count == 0,
            "preview resolves transitive local dependencies without mutating draft");
        var toggled = Preview(new(a.Id), new(b.Id, false, new() { ["zoom"] = "2" }));
        Expect(toggled.Proposed.Mods[1].Enabled && toggled.Proposed.Mods[1].Settings!["zoom"] == "2",
            "re-enable selected dependency without losing settings");
        var hint = Mod(v, "demo.hint", after:["absent.mod"]);
        Expect(Preview(new Slot(hint.Id)).Proposed.Mods.Count == 1, "loadAfter is not a required dependency");
        var other = b with { Id = NewId(), Version = "1.1" };
        v.State.Packages.Add(other);
        Expect(Preview(new Slot(c.Id)).Blocks.Count > 0 && Preview(new(c.Id),new(b.Id)).Blocks.Count == 0,
            "multiple dependency choices require an explicit selection");
        v.State.Packages.Remove(other);
        var root = Combine(temp, "required");
        void Manifest(string[] paths) => Disk.Write(Combine(root, "mod.json"), new
        {
            id = "demo.files", version = "1.0", apiVersion = "0.8.0", client = new { enabled=true, requiredFiles=paths }
        });
        Manifest(["lib/test.dat"]);
        Fails(() => v.ImportMod(root, new()), "reject missing requiredFiles");
        Put(root, "lib/test.dat", "content");
        Expect(v.ImportMod(root,new()).Mod!.EntryFiles.Contains("lib/test.dat"), "verify required client payload");
        Manifest(["lib/test.dat", "lib/Test.dat"]);
        Fails(() => v.ImportMod(root, new()), "reject duplicate requiredFiles");
        Manifest(["../test.dat"]);
        Fails(() => v.ImportMod(root, new()), "reject requiredFiles traversal");

        const string sample = "community.ofcm.skip-intro";
        var entry = v.State.Community.Single(m => m.Id == sample);
        if (Vault.Sample(entry) == null) return;
        var dependent = Mod(v, "demo.online", [sample]);
        var count = v.State.Packages.Count;
        var plan = Preview(new Slot(dependent.Id));
        Expect(plan.AddedDependencies!.SequenceEqual([sample]) && plan.Blocks.Count == 0 &&
            plan.Steps!.Single().Digest?.Length == 64 && count == v.State.Packages.Count,
            "preview real community manifest without installing a package");
        var installed = v.Provision(plan,null,new()).GetAwaiter().GetResult();
        Expect(v.State.Package(installed.Mods.Last().PackageId).Mod?.Id == sample,
            "provision only the verified, previewed dependency");
    }

    private void DiagnosticChecks()
    {
        string root = Combine(temp, "logs-check");
        var server = Combine(root, "server", "logs", "gameserver.log");
        var client = Combine(root, "client", "BepInEx", "LogOutput.log");
        var player = Combine(root, "Player.log");
        Directory.CreateDirectory(GetDirectoryName(server)!);
        Directory.CreateDirectory(GetDirectoryName(client)!);
        var since = DateTime.UtcNow.AddSeconds(-1);
        File.WriteAllText(server, "level=ERROR mod=demo.a stale\n");
        var watcher = new LogWatch("test", root, player,
            new(Now(), "4", "v1", "0.8.0", [new("demo.a", "1.0")], [], false));
        File.WriteAllText(player, "OFCM native overlay failed: System.InvalidProgramException\n");
        File.SetLastWriteTimeUtc(player, since.AddMinutes(-5));
        Expect(watcher.Sample(since, true, false, true) == null, "ignore unrelated previous sessions");
        File.WriteAllText(client, "[Error  : OFCM] [demo.a] MissingMethodException secret=1234\n" +
            "[Error  : OFCM] [unknown] demo.a C:/private\n" +
            "[Warning: HarmonyX] AccessTools.GetTypesFromAssembly: UnityEngine.CoreModule ReflectionTypeLoadException\n" +
            "[Warning: HarmonyX] AccessTools.GetTypes");
        var first = watcher.Sample(since, true, false, true)!;
        Expect(first.Findings.Length == 3 && first.Findings.Single(x => x.ModId == "demo.a").ExceptionType == "MissingMethodException",
            "only an enabled exact logger ID identifies the author");
        Expect(watcher.Saved(), "first warning notifies");
        File.AppendAllText(client, "FromAssembly: UnityEngine.CoreModule ReflectionTypeLoadException\n");
        File.AppendAllText(server, "level=ERROR mod=demo.a secret=1234\n");
        File.AppendAllText(player, "OFCM native overlay failed: System.InvalidProgramException\n");
        var final = watcher.Sample(null, true, true, true)!;
        var report = JsonSerializer.Serialize(final);
        Expect(!report.Contains("secret") && !report.Contains("private") && !report.Contains("unknown") &&
            final.Findings.Single(x => x.Code == "unity-types").Count == 2 &&
            final.Findings.Single(x => x.Code == "overlay-il").Count == 1 &&
            final.Findings.Any(x => x.Source == "gameserver.log" && x.ModId == "demo.a") &&
            !watcher.Saved(), "incremental grouped summary excludes private values and avoids duplicate notifications");
    }

    private sealed class ReleaseFeed : HttpMessageHandler
    {
        public string Body = "";
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token) =>
            Task.FromResult(new HttpResponseMessage(Body=="" ? System.Net.HttpStatusCode.NotFound : System.Net.HttpStatusCode.OK)
                { Content=new StringContent(Body) });
    }

    private void CheckOfcmReleases()
    {
        var preview = Vault.PreviewBaseline;
        var release = preview.Release!;
        JsonElement Listing(string tag, string? digest, bool draft = false) => JsonSerializer.SerializeToElement(new {
            tag_name = tag, draft, prerelease = true, target_commitish = preview.Commit,
            assets = new[] {
                new { state = "uploaded", name = OfcmRelease.Player, id = 10, size = 111, digest },
                new { state = "uploaded", name = OfcmRelease.Patch, id = 11, size = 222, digest }
            }
        });
        var digest = "sha256:" + release.Client.Sha256;
        Expect(OfcmRelease.Parse(Listing(release.Tag, digest), out var sha)?.Client.Id == 10 && sha == preview.Commit,
            "read published player archive and overlay with SHA-256");
        Expect(OfcmRelease.Parse(Listing(release.Tag, null), out _) == null &&
            OfcmRelease.Parse(Listing(release.Tag, digest, true), out _) == null &&
            OfcmRelease.Parse(Listing("preview-000000000000", digest), out _) == null,
            "reject unverified, draft and mismatched preview releases");

        using var feed = new ReleaseFeed();
        using var client = new HttpClient(feed);
        using var v = new Vault(Combine(temp,"release-list")) { RevisionFeed = client };
        v.State.OfcmChecked = Now();
        var archived = preview with { Release = release with { Archived = true } };
        var stable = preview with { Commit = new string('b',40), Release = release with { Preview = false, Tag = "v0.8.2" } };
        var newest = stable with { Commit = new string('c',40), Release = stable.Release! with { Tag = "v0.8.10" } };
        v.State.Revisions.AddRange([archived,stable,newest]);
        Expect(v.Builds().First() == newest && v.Builds().Last() == archived && !v.CanPrepare(archived,false),
            "numeric stable version order; withdrawn preview remains identifiable only");
        feed.Body = JsonSerializer.Serialize(new[] { newest, archived }.Select(r => new {
            sha = r.Commit, commit = new { message = "source listing", committer = new { date = Now() } }
        }));
        v.Discover(new(), sources:true).GetAwaiter().GetResult();
        Expect(v.Builds().First() == newest && v.Builds().Last() == archived &&
            !v.CanPrepare(v.Builds().Last(), true),
            "source discovery preserves release metadata and withdrawn previews");
    }

    private void CheckHubReleases()
    {
        using var feed=new ReleaseFeed();
        using var metadata=new HttpClient(feed);
        var updates = new HubUpdates(temp, "0.4.2") { Metadata=metadata };
        var hash=new string('a',64);
        feed.Body=JsonSerializer.Serialize(new { tag_name="v0.4.10",draft=false,prerelease=false,assets=new[] {
            new { name="RF4-Hub-v0.4.10-win-x64.zip",state="uploaded",size=100,digest="sha256:"+hash }
        }});
        bool Matches(HubUpdate? lookup=null) => updates.StillPublished("0.4.10",hash,lookup).GetAwaiter().GetResult();
        HubUpdate Refresh() => updates.Check(true).GetAwaiter().GetResult();
        Expect(Matches(Refresh()) && Matches(),"staged package still matches published digest");
        feed.Body=feed.Body.Replace(hash,new string('b',64));
        Expect(!Matches() && !Matches(Refresh()),"cancel same-version replacement despite cached version");
        feed.Body="";
        Expect(!Matches() && !Matches(Refresh()),"cancel withdrawn release before installation");
        HubUpdate Inspect(string tag, bool pre = false, bool zip = true) => updates.Inspect(System.Net.HttpStatusCode.OK,
            JsonSerializer.Serialize(new { tag_name = tag, draft = false, prerelease = pre, assets = new[] {
                new { name = zip ? $"RF4-Hub-{tag}-win-x64.zip" : "SDK.zip", state = "uploaded", size = 100 }
            }}));
        var available = Inspect("v0.4.10");
        Expect(available.Status == "available" && Inspect("v0.4.1").Status == "ahead" &&
            Inspect("v0.4.2").Status == "current", "numeric Hub version comparison");
        Expect(Inspect("v0.5.0", true).Status == "unavailable" && Inspect("v0.5.0-rc1").Status == "unavailable" &&
            Inspect("v0.5.0", zip:false).Status == "pending", "require stable portable release");
        Expect(updates.Inspect(System.Net.HttpStatusCode.NotFound, "").Status == "unavailable" &&
            updates.Inspect(System.Net.HttpStatusCode.TooManyRequests, "").Status == "limited" &&
            updates.Inspect(System.Net.HttpStatusCode.OK, "{}").Status == "failed", "private repo and errors are not current");
        Expect(HubUpdates.AssetHost(new Uri("https://release-assets.githubusercontent.com/test")) &&
            !HubUpdates.AssetHost(new Uri("https://github.com.example.org/test")) &&
            !HubUpdates.AssetHost(new Uri("http://github.com/test")), "restrict update redirects");
        Fails(()=>updates.LocalVersion("RF4-Hub-v0.4.2-win-x64.zip"),"no reinstall or downgrade");
        Fails(()=>HubUpdates.Checksum(new string('a',64)+"  other.zip","hub.zip"),"reject unrelated checksum");
        Expect(new[]{"compatibility/bin/join.exe", "compatibility/bin/launcher.exe", "compatibility/bin/join-config-key.exe",
            "compatibility/快速开始.txt", "docs/unified-entry.md", "docs/migration-from-ofcl.md"}.All(HubPackage.Allowed),
            "accept unified Hub components and guides");
        Expect(!HubPackage.Allowed("compatibility/bin/other.exe") && !HubPackage.Allowed("compatibility/bin/join.json")
            && !HubPackage.Allowed("compatibility/start.cmd"), "exclude extra executables, credentials and scripts");
        foreach (var name in new[]{"Config/library.txt","Library/save.db","web/../Library/save.js","web/sample.exe"})
        {
            var stage=HubPackage.Create(temp,"0.4.10");
            using (var archive=ZipFile.Open(stage.Zip,ZipArchiveMode.Create))
                archive.CreateEntry("RF4-Hub/"+name);
            Fails(()=>stage.Unpack(Disk.Sha(stage.Zip),new Work()),"reject update entry "+name);
            stage.Discard();
        }
        var app=Combine(temp,"portable");
        Put(app,"web/start.js","original");
        Put(app,"Config/library.txt","keep");
        var patch=HubPackage.Create(app,"0.4.10");
        var records=new[]{Put(Combine(patch.Folder,"next"),"web/start.js","replacement"),
            Put(Combine(patch.Folder,"next"),"web/new.js","new")};
        Disk.Write(patch.Manifest,records);
        Fails(()=>patch.Install(Disk.Sha(patch.Manifest),()=>false),"failed Hub startup");
        Expect(File.ReadAllText(Combine(app,"web/start.js"))=="original" && !File.Exists(Combine(app,"web/new.js")) &&
            File.ReadAllText(Combine(app,"Config/library.txt"))=="keep","restore original files and remove additions");
        foreach (var cut in new[]{0,1,2,3})
        {
            var root=Combine(temp,"recover-"+cut);
            Put(root,"web/start.js","old page");
            Put(root,"RF4Hub.exe","old program");
            Put(root,"Library/data","keep");
            var stage=HubPackage.Create(root,"0.4.10");
            var incoming=Combine(stage.Folder,"next");
            Disk.Write(stage.Manifest,new[]{Put(incoming,"RF4Hub.exe","new program"),
                Put(incoming,"web/start.js","new page"),Put(incoming,"web/extra.js","added")});
            var plan=stage.BeginInstall(Disk.Sha(stage.Manifest));
            foreach (var change in plan.Take(cut)) stage.Replace(change);
            HubPackage.Cleanup(root);
            var interrupted=HubPackage.Interrupted(root)!;
            if (cut==3)
            {
                File.WriteAllText(Combine(root,"web/start.js"),"external edit");
                Fails(interrupted.Recover,"protect external edit during recovery");
                Expect(interrupted.Pending,"retry partial recovery after next restart");
                File.WriteAllText(Combine(root,"web/start.js"),"new page");
            }
            HubPackage.Interrupted(root)!.Recover();
            Expect(HubPackage.Interrupted(root)==null && File.ReadAllText(Combine(root,"web/start.js"))=="old page" &&
                !File.Exists(Combine(root,"web/extra.js")) && File.ReadAllText(Combine(root,"RF4Hub.exe"))=="old program" &&
                File.ReadAllText(Combine(root,"Library/data"))=="keep","update interrupted after file "+cut);
        }
        var path = Combine(temp,"hub-update.json");
        Disk.Write(path,available);
        Expect(updates.Check(false).GetAwaiter().GetResult() == available &&
            new HubUpdates(temp, "0.4.10").Recent() == null, "daily cache tied to installed version");
        Disk.Write(path, available with { CheckedAt = available.CheckedAt.AddHours(-25) });
        Expect(updates.Recent() == null, "expire update result");
    }

    private void CheckOfcmPackages()
    {
        const string game = "4.0.25034";
        var dir = Combine(temp, "distribution");
        var path = Combine(dir, "ofcm-package.json");
        OfcmInventory Read() => OfcmInventory.Open(dir, game)!;
        var host = Put(dir, "winhttp.dll", "host");
        var tool = Put(dir, "tools/ofcm/ofcm.exe", "ignored");
        Expect(Read() == null, "loose OFCM installation without inventory");
        Disk.Write(path, new { schema = 1, target = "Sdk" });
        using (var vault = new Vault(Combine(temp, "framework-test")))
        {
            try
            {
                vault.ImportFramework(dir, new());
                throw new InvalidOperationException("SDK imported as framework");
            }
            catch (HubError e)
            {
                Expect(e.Message.Contains("SDK") && vault.State.Packages.Count == 0,
                    "SDK identified before searching for runtime assemblies");
            }
        }

        static object Entry(FileRecord file, string component) => new { file.Path, file.Bytes, file.Sha256, component };
        void Write(object[] files, string mode = "local", string version = game, string[]? requiredInterop = null) => Disk.Write(path, new
        {
            schema = 1, target = mode == "local" ? "Client" : "Staging", platform = "win-x64",
            gameVersion = version, apiVersion = Vault.OfcmVersion, files,
            framework = new { schema = 1, interop = mode, requiredInterop, bepInExVersion = "6.0.0-be.793+dbc82f0", unityVersion = "2022.3.62f3" }
        });
        var runtime = Entry(host, "framework");
        string[] required = ["UnityEngine.CoreModule.dll", "Assembly-CSharp.dll", "Il2Cppmscorlib.dll"];
        Write([runtime], requiredInterop: required);
        var clientZip = Combine(temp, "public-client.zip");
        ZipFile.CreateFromDirectory(dir, clientZip);
        foreach (var source in new[] { dir, clientZip })
        {
            try
            {
                OfcmInventory.Preview(source, game);
                throw new InvalidOperationException("Missing local interop was accepted");
            }
            catch (HubError e)
            {
                Expect(required.All(dll => e.Message.Contains("BepInEx/interop/" + dll)),
                    "all missing interop paths in one preview for " + GetFileName(source));
            }
        }
        Write([runtime, Entry(tool, "playerTools")]);
        Fails(() => Read(), "Client needs local interop");
        var unity = Put(dir, "BepInEx/interop/UnityEngine.CoreModule.dll", "unity");
        Fails(() => Read(), "incomplete local interop");
        var gameDll = Put(dir, "BepInEx/interop/Assembly-CSharp.dll", "game");
        var client = Read();
        client.Verify([host, unity, gameDll]);
        Fails(() => client.Verify([host, tool]), "player tool excluded from framework");
        Fails(() => client.Verify([host with { Bytes = 42 }]), "wrong framework file size");
        Fails(() => client.Verify([host with { Sha256 = tool.Sha256 }]), "modified framework file");
        Fails(() => client.Verify([]), "missing indexed framework file");
        Fails(() => client.Verify([host, host with { Path = "dotnet/extra.dll" }]), "unlisted framework file");
        Write([runtime, Entry(unity, "interop"), Entry(gameDll, "interop")], "bundled");
        var staged = Read();
        staged.Verify([host, unity, gameDll]);
        Fails(() => staged.Verify([host, unity]), "bundled interop must match inventory");
        Write([runtime, Entry(tool, "framework")]);
        Fails(() => Read(), "package cannot promote player tools to runtime");
        Write([runtime, Entry(host with { Path = "WinHTTP.dll" }, "framework")]);
        Fails(() => Read(), "case-insensitive duplicate");
        Write([runtime, Entry(tool with { Path = "../other" }, "playerTools")]);
        Fails(() => Read(), "inventory path outside package");
        Write([runtime], version: "0.0.0");
        Fails(() => Read(), "incompatible OFCM game version");
        Write([runtime], "bundled");
        Fails(() => Read(), "false bundled interop declaration");
        Disk.Write(path, new
        {
            schema = 1, target = "Client", platform = "win-x64", gameVersion = game, apiVersion = Vault.OfcmVersion,
            files = new[] { new { host.Path, host.Sha256 } }
        });
        var legacy = Read();
        legacy.Verify([host, unity]);
        Fails(() => legacy.Verify([host with { Sha256 = tool.Sha256 }]), "legacy inventory still checks hashes");
        Write([runtime], requiredInterop: ["../unexpected.dll"]);
        Fails(() => Read(), "reject paths in interop requirements");
        Write([runtime], requiredInterop: ["Il2Cppmscorlib.dll"]);
        Fails(() => Read(), "additional local interop is required");
        var incomplete = Combine(temp, "incomplete.zip");
        ZipFile.CreateFromDirectory(dir, incomplete, CompressionLevel.Fastest, true);
        Fails(() => OfcmInventory.Preview(incomplete, game), "incomplete wrapped ZIP");
        Put(dir, "BepInEx/interop/Il2Cppmscorlib.dll", "interop");
        Fails(() => OfcmInventory.Preview(dir, game), "incomplete framework directory");
        foreach (var file in OfcmInventory.Essential.Concat(OfcmInventory.Files))
            if (!File.Exists(Disk.Child(dir, file))) Put(dir, file, "stub");
        Fails(() => OfcmInventory.Preview(dir, game), "required files must be indexed");
        var entries = OfcmInventory.Essential.Concat(OfcmInventory.Files).Where(p => !p.StartsWith("BepInEx/interop/"))
            .Select(p => Entry(Put(dir, p, "stub"), "framework")).ToArray();
        Write(entries, requiredInterop: ["Il2Cppmscorlib.dll"]);
        OfcmInventory.Preview(dir, game);
        var complete = Combine(temp, "complete.zip");
        ZipFile.CreateFromDirectory(dir, complete, CompressionLevel.Fastest, true);
        OfcmInventory.Preview(complete, game);
        void WaterInventory(object[] files) => Disk.Write(path, new
        {
            schema = 1, target = "Client", platform = "win-x64", gameVersion = game, apiVersion = Vault.WaterApi, files,
            framework = new { schema = 1, interop = "local", requiredInterop = required, features = Vault.Client09,
                bepInExVersion = "6.0.0-be.793+dbc82f0", unityVersion = "2022.3.62f3" }
        });
        var scene = new[] { "python.exe", "python311.dll", "python311.zip", "python311._pth",
            "requirements-win-x64.txt", "ofcm_water_scene.py", "packages/UnityPy/__init__.py" }
            .Select(s => Put(dir, OfcmInventory.Scene + "/" + s, "fixture\n")).ToArray();
        var declared = scene.Select(f => Entry(f, "playerTools")).ToArray();
        WaterInventory([..entries, ..declared]);
        Fails(() => Read(), "a short manifest cannot waive mandatory water interop");
        foreach (var reference in OfcmInventory.WaterInterop)
            Put(dir, "BepInEx/interop/" + reference + ".dll", "component");
        WaterInventory([..entries, ..declared.SkipLast(1)]);
        Fails(() => Read(), "missing scene package even when a loose copy exists");
        WaterInventory([..entries, ..declared, Entry(tool, "playerTools")]);
        var verified = OfcmInventory.Preview(dir, game)!;
        Expect(verified.SceneFiles.Count() == scene.Length && !verified.SceneFiles.Contains(tool.Path),
            "select scene tools only from a verified inventory, not every tool");
        var script = Combine(dir, scene[5].Path);
        var checkout = Combine(dir, "source.py");
        File.WriteAllText(checkout, "fixture\r\n");
        Expect(OfcmInventory.SameSource(script, checkout), "CRLF checkout matches LF scene script");
        File.WriteAllText(checkout, "changed\r\n");
        Expect(!OfcmInventory.SameSource(script, checkout), "changed scene script blocks compilation");
        Write([runtime, Entry(unity, "interop"), Entry(gameDll, "interop")], "bundled", requiredInterop: ["Il2Cppmscorlib.dll"]);
        Fails(() => Read(), "bundled requirements must also be indexed");
        Disk.Write(path, new { schema = 1, target = "Sdk" });
        var sdk = Combine(temp, "sdk.zip");
        ZipFile.CreateFromDirectory(dir, sdk);
        using (var vault = new Vault(Combine(temp, "preview-library")))
        {
            var setup = Prepare(vault) with { FrameworkId = Vault.ClientIntent };
            vault.State.Packages.RemoveAll(p => p.Kind == "framework");
            ChangeSet Preview(string input) => vault.PreviewInstall(setup, null, input, new()).GetAwaiter().GetResult();
            var before = vault.State.Packages.Count;
            Expect(Preview(sdk).Blocks.Any(x => x.Contains("SDK")), "preview blocks SDK selection");
            Expect(Preview(incomplete).Blocks.Any(x => x.Contains("Il2Cppmscorlib.dll")), "preview names missing interop");
            Expect(Preview(complete).Blocks.Count == 0 && vault.State.Packages.Count == before,
                "preview reads wrapped ZIP without importing");
            var broken = Combine(temp, "broken.zip");
            File.WriteAllText(broken, "not a zip");
            Expect(Preview(broken).Blocks.Count > 0, "bad archive produces preview block");
        }
        File.WriteAllText(path, "{");
        Fails(() => Read(), "damaged OFCM inventory cannot fall back to loose import");
    }

    public void Run()
    {
        var supervisorRoot = Combine(temp, "supervisor");
        var oldLauncher = Combine(supervisorRoot, "server", "bin", "launcher.exe");
        Directory.CreateDirectory(GetDirectoryName(oldLauncher)!);
        File.WriteAllText(oldLauncher, "legacy");
        var shipped = Combine(supervisorRoot, "shipped.exe");
        File.WriteAllText(shipped, "current");
        var supervisor = UnifiedEntry.Supervisor(supervisorRoot, shipped, new());
        Expect(File.ReadAllText(supervisor.FileName) == "current" && File.ReadAllText(oldLauncher) == "legacy" &&
            supervisor.ArgumentList.Contains("-hub-managed") && supervisor.ArgumentList.Contains(GetDirectoryName(oldLauncher)!) &&
            supervisor.WorkingDirectory == Combine(supervisorRoot, "server"), "managed supervisor uses original service binaries without running the old updater");
        File.WriteAllText(supervisor.FileName, "modified");
        UnifiedEntry.Supervisor(supervisorRoot, shipped, new());
        Expect(File.ReadAllText(supervisor.FileName) == "current", "modified supervisor is replaced from the desktop package");
        var guest = UnifiedEntry.GuestCommand();
        Expect(guest.FileName.EndsWith(Combine("compatibility","bin","join.exe")) &&
            guest.Environment["RF4_HUB_SURFACE"] == "lan" && guest.ArgumentList.Count == 0 &&
            !guest.Environment.ContainsKey("RF4_JOIN_SERVER"), "LAN guests do not start or lock to a local server");
        var key = Convert.ToBase64String(new byte[32]);
        var invite = UnifiedEntry.GuestCommand("192.168.1.42:443|" + key);
        Expect(invite.ArgumentList.SequenceEqual(new[]{"--server","192.168.1.42:443","--config-key",key}), "guest pins the host public key");
        Fails(() => UnifiedEntry.GuestCommand("8.8.8.8:443|" + key), "public address rejected in LAN invitation");
        Fails(() => UnifiedEntry.GuestCommand("192.168.1.42:443|broken"), "malformed invitation rejected");
        var host = new System.Diagnostics.ProcessStartInfo();
        UnifiedEntry.HostLan(host);
        Expect(host.Environment["RF4_GATEWAY_LOGIN_PASSWORD"] == "" &&
            host.Environment["RF4_GATEWAY_PLAYER_REGISTER"] == "false" &&
            host.Environment["RF4_GATEWAY_LOGIN_ADDR"] == "0.0.0.0:443" &&
            host.Environment["RF4_GATEWAY_REALTIME_ADDR"] == "0.0.0.0:9341" &&
            !guest.Environment.ContainsKey("RF4_GATEWAY_LOGIN_ADDR"), "LAN hosting is per-process and disables default credentials");
        Directory.CreateDirectory(temp);
        try
        {
            CheckHomeSelection();
            CheckLocalResources();
            CheckServerReleases();
            CheckOfflineResources();
            CheckFirstPlay();
            PortraitChecks();
            using (var v = new Vault(Combine(temp, "legacy-server")))
            {
                var zip = Combine(temp, "old-server.zip");
                using (var z = ZipFile.Open(zip, ZipArchiveMode.Create))
                {
                    foreach (var file in new[]{"bin/launcher.exe","bin/seed.exe","bin/gateway.exe","bin/gameserver.exe",
                        "bin/admin.exe","bin/join.exe","bin/RF4 开源版启动器.exe","启动服务器.cmd","server_data/static.sqlite3","config.yaml","bin/join.json"})
                    {
                        using var writer = new StreamWriter(z.CreateEntry("old/" + file).Open());
                        writer.Write(file == "bin/join.json" ? "{}" : "fixture");
                    }
                }
                v.State.Releases.Add(new("v1.0.0", "4.0.25034", "old-server.zip", new FileInfo(zip).Length, Disk.Sha(zip)));
                var pkg = v.ImportServer(zip, new());
                var root = v.PackagePath(pkg.Id);
                Expect(!File.Exists(Combine(root, "bin", "join.exe")) && !File.Exists(Combine(root, "bin", "RF4 开源版启动器.exe")) &&
                    !File.Exists(Combine(root, "启动服务器.cmd")) && File.Exists(Combine(root, "bin", "join.json")),
                    "verified server import excludes old login programs and player scripts");
                var local = new World(NewId(), "Local", 0, new(NewId(), pkg.Id, "", "CN", "info", []), Now());
                v.State.Worlds.Add(local);
                var login = v.LoginCommand(local);
                Expect(login.FileName == guest.FileName && login.WorkingDirectory == Combine(v.WorldPath(local.Id), "server", "bin") &&
                    login.Environment["RF4_HUB_WORLD_ROOT"] == v.WorldPath(local.Id), "one desktop login with isolated world configuration");
                var now = DateTime.UtcNow;
                var process = new Running("join", 101, login.FileName, now);
                Disk.Write(Combine(v.Root,"reports","local-login.json"), new {world=local.Id,pid=101,started=now.Ticks});
                Expect(v.LoginOwner(process) == local.Id && v.LoginOwner(process with {Started=now.AddSeconds(1)}) == null &&
                    v.LoginOwner(process with {Id=102}) == null && v.LoginOwner(process with {Path="elsewhere"}) == null,
                    "login ownership requires world, path, PID and process creation time");
            }
            var archive = Combine(temp, "sample.rf4theme");
            Expect(ThemeBundle.BuiltIn.Value.Count == 10, "ten bundled designs");
            foreach (var files in ThemeBundle.BuiltIn.Value)
            {
                ThemeBundle.Write(archive, files);
                var copy = ThemeBundle.Read(archive);
                Expect(copy.Count == files.Count && files.All(x => copy[x.Key] == x.Value), "theme archive roundtrip");
            }
            const string webp = "assets/cover.webp";
            var withArt = new Dictionary<string,string>(ThemeBundle.BuiltIn.Value.First(f => f.ContainsKey(webp)))
            {
                ["README.md"] = "Author notes"
            };
            ThemeBundle.Write(archive, withArt);
            Expect(ThemeBundle.Read(archive)[webp] == withArt[webp], "complete theme and author notes");
            var frame = Convert.FromBase64String(withArt[webp]);
            frame[15] = (byte)'X';
            withArt[webp] = Convert.ToBase64String(frame);
            Fails(() => ThemeBundle.Write(archive, withArt), "reject extended WebP container");
            withArt[webp] = Convert.ToBase64String(new byte[192 * 1024 + 1]);
            Fails(() => ThemeBundle.Write(archive, withArt), "reject oversized WebP");
            using (var zip = ZipFile.Open(archive, ZipArchiveMode.Update)) zip.CreateEntry("../secret");
            try { ThemeBundle.Read(archive); throw new Exception("unsafe entry accepted"); }
            catch (HubError) { }
            var appearance = Combine(temp, "appearance");
            using (var v = new Vault(appearance))
            {
                Expect(v.State.Preferences.Theme == "morning", "fresh library starts in daylight");
                Disk.Write(Combine(appearance, "library.json"),
                    new { schema = 2, preferences = new { theme = "dusk", compact = true, keepBackups = 5 } });
                v.Reload();
                Expect(v.State.Preferences is { Theme: "morning", Compact: true, KeepBackups: 5, Layout: "classic" },
                    "dark-only library starts in daylight without losing other preferences");
                v.Preferences(v.State.Preferences with { Theme = "dusk", Layout = "deck" });
            }
            using (var v = new Vault(appearance))
            {
                Expect(v.State.Preferences is { Theme: "dusk", Layout: "deck", Compact: true, KeepBackups: 5 },
                    "explicit dark selection survives restart");
                Fails(() => v.Preferences(v.State.Preferences with { Theme = "invalid" }), "reject unknown palette");
            }
            var affected = new EditionImpact(true, false, [
                new("first", true, false, false, ["second"]),
                new("second", true, false, false, ["shop"]),
                new("shop", true, true, false, []),
                new("client", true, false, false, [])
            ]).Disabled();
            Expect(affected.ToHashSet().SetEquals(["shop", "second", "first"]), "disabling server affects only transitive dependents");
            var world = new World("a", "Example", 0, new("game", "stock", "", "CN", "info", []), Now());
            var game = new ClientBase("game", "1", "", "standalone-win64", "", "package", Now(), 0, 0, 0);
            var live = new LiveState("a", "service", true, [], [], "panel", true);
            Expect(EnvironmentActions.Resolve(world, game, true, live) is { Current: true, Primary: "login", Panel: true } &&
                EnvironmentActions.Resolve(world with { Id = "b" }, game, true, live) is { Current: false, Primary: "blocked" },
                "only the running environment can offer login and stop");
            CheckOfcmPackages();
            CheckOfcmReleases();
            CheckHubReleases();
            DiagnosticChecks();
            ArchiveChecks();
            ReuseChecks();
            LinkChecks();
            ContentLifecycle();
            ModAssembly();
            CheckModDownloads();
            string id;
            Setup target;
            using (var v = new Vault(Root))
            {
                Fails(() => { using var other = new Vault(Root); }, "single writer per library");
                var setup = Prepare(v);
                var request = setup with { FrameworkId = Vault.ClientIntent };
                var sparse = Combine(temp,"interop");
                Put(sparse,"UnityEngine.CoreModule.dll","not an assembly");
                File.Copy(typeof(Offline).Assembly.Location, Combine(sparse,"Il2Cppmscorlib.dll"));
                var badRefs = v.PreviewInstall(request with { ClientRevision=Vault.FrameworkPin }, null, sparse, new()).GetAwaiter().GetResult();
                Expect(badRefs.Blocks.Any(b => OfcmInventory.CompilerInterop.All(n=>b.Contains(n+".dll")) &&
                    b.Contains("Assembly-CSharp.dll")) && !badRefs.Steps!.Any(step => step.Key=="tool"),
                    "list missing, malformed and renamed interop assemblies before fetching tools");
                var incomplete = Put(temp, "partial.zip", "broken zip");
                var missing = v.PreviewInstall(request, null, Combine(temp, incomplete.Path), new()).GetAwaiter().GetResult();
                Expect(missing.Blocks.Count > 0 && missing.Steps!.Single().Source == "" &&
                    v.State.Worlds.Count == 0, "invalid selected runtime blocks before creating an environment");
                var cached = v.State.Package(setup.FrameworkId);
                var stale = cached with { Id = NewId(), Kind = "enhanced", Version = Vault.EnhancedBuild, Source = "old-overlay" };
                v.State.Packages.Add(stale);
                Expect(v.InstalledEnhanced(stale.GameVersion) == null, "skip stale overlay with identical server tag");
                var pinned = stale with { Id = NewId(), Source = Vault.FrameworkPin };
                v.State.Packages.Add(pinned);
                var matched = v.PreviewInstall(request with { FrameworkId = "", ServerId = Vault.ServerIntent }, null, null, new()).GetAwaiter().GetResult();
                Expect(matched.Steps!.Single().Action == "已就绪" && v.InstalledEnhanced(pinned.GameVersion) == pinned,
                    "matching enhanced server needs neither a download nor a compiler");
                var rev = Vault.Fallback with { Commit = new string('a', 40) };
                var compiled = cached with { Source = rev.Commit, Version = rev.Api, Id = NewId() };
                v.State.Revisions.Add(rev);
                v.State.RevisionsChecked = Now();
                Expect(v.Builds().First().Release?.Preview==true, "0.4.2 source list does not hide the first release");
                v.State.OfcmChecked = Now();
                v.State.Packages.Add(compiled);
                var both = request with { ClientRevision = "latest", ServerRevision = Vault.FrameworkPin,
                    StockTag = rev.Stock, ServerId = Vault.ServerIntent };
                var frozen = v.PreviewInstall(both, null, null, new()).GetAwaiter().GetResult();
                v.State.Revisions.Insert(0, rev with { Commit = new string('b', 40) });
                var resolved = v.Provision(frozen, null, new()).GetAwaiter().GetResult();
                Expect(resolved.ClientRevision == rev.Commit && resolved.FrameworkId == compiled.Id &&
                    resolved.ServerRevision == Vault.FrameworkPin && resolved.ServerId == pinned.Id,
                    "preview locks the two builds independently even after a catalog refresh");
                v.State.Revisions.Clear();
                v.State.RevisionsChecked = null;
                v.State.OfcmChecked = null;
                v.State.Packages.Remove(compiled);
                v.State.Packages.Remove(stale);
                v.State.Packages.Remove(pinned);
                v.State.Packages.Add(cached with { Id = NewId(), Version = Vault.OfcmVersion });
                var reuse = v.PreviewInstall(request, null, null, new()).GetAwaiter().GetResult();
                Expect(reuse.Steps!.Single().Action == "已就绪", "prefer the matching installed client");
                v.State.Packages.RemoveAt(v.State.Packages.Count - 1);
                string bad = Combine(temp, "empty-server");
                Disk.Write(Combine(bad, "mod.json"), new
                {
                    id = "demo.incomplete",
                    version = "1.0",
                    apiVersion = "0.8.0",
                    server = new
                    {
                        enabled = true
                    }
                });
                Fails(() => v.ImportMod(bad, new()), "reject empty server part before deploying");
                var a = Mod(v, "demo.a", ["demo.b"]);
                var b = Mod(v, "demo.b");
                var c = Mod(v, "demo.c", ["demo.a"]);
                var cycle = Mod(v, "cycle", after: ["cycle"]);
                CheckModResolution(v, setup, a, b, c);
                Fails(() => v.CheckPlan(setup with { Mods = [new(a.Id)] }), "missing required mod");
                Fails(() => v.CheckPlan(setup with { Mods = [new(cycle.Id)] }), "circular load order");
                Fails(() => v.CheckPlan(setup with { Strict = true }), "strict negotiation needs both frameworks");
                Fails(() => v.CheckPlan(setup with { FrameworkId = "", Mods = [new(b.Id)] }), "no framework on stock profile");
                Fails(() => v.CheckPlan(setup with { Mods = [new(a.Id), new(b.Id), new(b.Id)] }), "duplicate IDs");
                target = setup with
                {
                    LogLevel = "debug",
                    Mods = [new(a.Id), new(b.Id, true, new() { { "zoom", "2" }, { "password", "1234" }, { "folder", @"C:\private" } }), new(c.Id)]
                };
                var share = v.ExportPlan(target, true);
                Expect(v.ResolvePlan(share).Setup.LogLevel == "debug", "profile preserves managed log level");
                var text = JsonSerializer.Serialize(share, Disk.Json);
                Expect(!text.Contains("1234") && !text.Contains("private") && text.Contains("zoom"), "export excludes secret and path settings");
                Expect(v.ResolvePlan(share with
                {
                    ServerHash = "different"
                }).Missing.Count == 1, "pinning by digest");
                var w = v.Create("离线 · 小湖", 1, setup, new());
                id = w.Id;
                v.CheckWorld(id, new(), true);
                var log = Combine(v.WorldPath(id), "server", "logs", "launcher.log");
                Directory.CreateDirectory(GetDirectoryName(log)!);
                var localService = new LiveState(id, "service", true, ["launcher"], [], null);
                var idle = new LiveState(null, "idle", false, [], [], null);
                v.CaptureDiagnostics(localService);
                File.AppendAllText(log, "level=ERROR 初始化失败: 表归属校验失败: ofcm_schema_migrations\nseed.exe 初始化失败: exit status 1\n全部进程就绪\n");
                Expect(v.CaptureDiagnostics(idle) == null && v.Diagnostics(id).Length == 0, "no warning for recovered seed");
                for (int attempt = 0; attempt < 4; attempt++)
                {
                    v.CaptureDiagnostics(localService);
                    File.AppendAllText(log, "level=ERROR failed secret=1234\n");
                    v.CaptureDiagnostics(idle);
                }
                Expect(v.Diagnostics(id) is { Length: 3 } history && history.All(r => r.Findings.Single().Count == 1),
                    "retain only the last three affected sessions, no stale logs");
                var reference = v.State.Base(setup.BaseId);
                v.State.Bases[0] = reference with
                {
                    Channel = "steam-win64",
                    Proof = "depot"
                };
                Fails(() => v.Start(id, new()), "Steam environment is rejected before service startup");
                Fails(() => v.Login(id, new(), true), "reopening login cannot launch Steam environment");
                v.State.Bases[0] = reference;
                var pending = new LiveState(id, "game", true, ["rf4_x64"], [], null, true, DateTime.UtcNow, true);
                v.RememberGame(pending);
                Expect(v.State.World(id).LastRun == null, "short process appearance is not a completed startup");
                Expect(!Vault.ExitHint("Steamworks not running\nLocale initialization failed [personal]").Contains("personal") &&
                    Vault.ExitHint("Steamworks not running\nLocale initialization failed").Contains("Steam"), "early exit prefers first cause and strips raw data");
                var config = Combine(v.WorldPath(id), "server", "config.yaml");
                var local = File.ReadAllText(config);
                Configuration.Server(config, config, Configuration.GameExe(Combine(temp, "old", "worlds", id)),
                    setup, false);
                Configuration.Rebase(v.WorldPath(id), setup, false);
                Expect(Configuration.Get(Configuration.Load(config),"launcher","game_path")==Configuration.GameExe(v.WorldPath(id)),
                    "relocating a managed environment follows its original world id");
                File.WriteAllText(config,local);
                File.WriteAllText(config, local.Replace("127.0.0.1:9401", "0.0.0.0:9401"));
                Fails(() => v.CheckWorld(id, new(), false), "configuration drift rejected before launch");
                File.WriteAllText(config, local);
                Fails(() => v.Create(w.Name, 0, setup, new()), "name collisions");
                v.Enqueue(id, target);
                Fails(() => v.ReleaseItem(c.Id), "queue retains referenced packages");
                Fails(() => v.Enqueue(id, target), "duplicate pending task");
                var scan = v.Scan("", false, null, new(), MakeExternal());
                Expect(scan.Service is { Launcher: true, HasData: true, Standard: true }, "server-only read-only discovery");
                v.Register(scan, "现有存档");
            }
            QueueAndSaves(id, target);
            TestRecovery(id);
        }
        finally
        {
            Disk.Remove(GetTempPath(), temp);
        }
    }
    private string MakeExternal()
    {
        var dir = Combine(temp, "external");
        Put(dir, "bin/launcher.exe", "not a program");
        Put(dir, "config.yaml", "sqlite:\n  path: data/rf4server.db\n");
        Put(dir, "data/rf4server.db", "SQLite format 3\0Test database");
        return dir;
    }
    private void QueueAndSaves(string id, Setup target)
    {
        using var v = new Vault(Root);
        Expect(v.State.Pending.Single().WorldId == id, "pending task survives restart");
        v.Change(id, target, new());
        v.CheckWorld(id, new(), false);
        Expect(v.State.Pending.Count == 0 && v.State.Snapshots.Count == 1, "confirmed change creates a snapshot and clears queue");
        v.Undo(v.State.Snapshots.First().Id, new());
        Expect(v.State.World(id).Setup.Mods.Count == 0, "undo restores previous mod set");
        var migrated = v.Create("旧档", 0, target, new(), external: v.State.Externals.Single().Id);
        var db = Configuration.Db(v.WorldPath(migrated.Id));
        using (var held = File.Open(db, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            Fails(() => v.Backup(migrated.Id, new()), "exclusive file lock prevents inconsistent backup");
        var saved = v.Backup(migrated.Id, new());
        var automatic = Put(v.WorldPath(migrated.Id), "server/data/.backups/a.db", new string('A', 9100));
        Put(v.WorldPath(migrated.Id), "server/logs/gameserver.log", new string('Z', 4300));
        var extra = v.Backup(migrated.Id, new());
        var usage = v.MeasureSpace(new()).History;
        Expect(usage.Backups.Count == 2 && usage.Backups.ContainsKey(saved.Id) && usage.Backups.ContainsKey(extra.Id)
            && saved.Digest == extra.Digest && usage.NextBackup[migrated.Id] == saved.Bytes &&
            usage.Snapshots[id] > 0 && usage.ServerArchives > 0 && usage.Logs > 0,
            "full backups counted separately from config, logs and nested server archives");
        v.RemoveBackup(extra.Id, extra.Name);
        var retained = v.MeasureSpace(new()).History;
        Expect(retained.Backups.Count == 1 && retained.Backups[saved.Id] == usage.Backups[saved.Id] &&
            File.Exists(Combine(v.WorldPath(migrated.Id), automatic.Path)) && retained.NextBackup[migrated.Id] == saved.Bytes,
            "remeasure after removing one copy preserves other backups and active progress");
        var next = v.Create("副本", 1, saved.Setup, new(), restore: saved.Id);
        var hash = Disk.Sha(db);
        File.AppendAllText(Configuration.Db(v.WorldPath(next.Id)), "changed in copy");
        Expect(Disk.Sha(db) == hash && Disk.Sha(Combine(temp, "external", "data", "rf4server.db")) == hash, "migration and restore use private databases");
        var pure = target with { FrameworkId = "", Mods = [], KeepPureServer = true };
        var enhanced = Add(v,"enhanced",("bin/launcher.exe","test enhanced"),("server_data/static.sqlite3","fixture"));
        var root = v.WorldPath(migrated.Id);
        var loader = Combine(root,"client","winhttp.dll");
        var bin = Combine(root,"server","bin","launcher.exe");
        v.Change(migrated.Id,pure,new());
        Expect(!File.Exists(loader) && !Directory.Exists(Combine(root,"client","BepInEx")),"pure client removes runtime");
        Fails(()=>v.Change(migrated.Id,pure with { ServerId=enhanced.Id },new()),"protected server cannot be enhanced");
        var enhancedSetup = pure with { ServerId=enhanced.Id, KeepPureServer=false };
        var yaml = Combine(root, "server", "config.yaml");
        string PreviousClient(string worldId) => Configuration.GameExe(Combine(temp, "old", "worlds", worldId));
        Configuration.Server(yaml, yaml, PreviousClient(id), pure, false);
        var backups = v.State.Backups.Count;
        Fails(() => v.Change(migrated.Id, enhancedSetup, new()), "switch rejects a path to a different world");
        Expect(v.State.Backups.Count == backups && Configuration.Get(Configuration.Load(yaml), "launcher", "game_path") == PreviousClient(id),
            "invalid launcher path leaves configuration and backups untouched");
        Configuration.Server(yaml, yaml, PreviousClient(migrated.Id), pure, false);
        v.Change(migrated.Id,enhancedSetup,new());
        Expect(Configuration.Get(Configuration.Load(yaml), "launcher", "game_path") == Configuration.GameExe(root),
            "switching components before the first launch follows a moved library");
        Expect(File.ReadAllText(bin)=="test enhanced" && v.State.Backups.Any(x=>x.WorldId==migrated.Id && !x.Setup.HasClient),
            "server switch replaces executable and backs up existing progress");
        CheckModAdmin(v, migrated.Id, enhancedSetup);
        var broken = Add(v,"server",("bin/other.exe","wrong executable"));
        Fails(()=>v.Change(migrated.Id,pure with {ServerId=broken.Id},new()),"unexpected layout rolls back staged switch");
        Expect(!File.Exists(Combine(root,"server","bin","other.exe")) && v.State.World(migrated.Id).Setup.ServerId==enhanced.Id,
            "failed switch restores prior setup and files");
        v.Change(migrated.Id,target,new());
        Expect(File.Exists(loader) && File.ReadAllText(bin)=="not a program" && Disk.Sha(db)==hash &&
            !File.ReadAllText(Combine(root,"server","config.yaml")).Contains("ofcm:"),
            "both sides can switch independently and preserve the save");
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        try
        {
            v.VerifyBase(target.BaseId, new(null, cancellation.Token));
            throw new Exception("not cancelled");
        }
        catch (OperationCanceledException) { }
        Expect(v.State.Base(target.BaseId).Healthy, "cancelled verification preserves last known state");
        var ext = v.State.Externals.Single();
        v.Forget(ext.Id);
        Expect(File.Exists(Combine(temp, "external", "config.yaml")), "forgetting external leaves source intact");
    }
    private void CheckModAdmin(Vault v, string id, Setup setup)
    {
        using var sample = JsonDocument.Parse("""
            {"mods":[{"enabled":true,"directory":"private"},{"enabled":false}],"restartRequired":true,"warnings":["private"]}
            """);
        Expect(Vault.ProjectStatus(sample.RootElement) == new ModStatus(2,1,true,1), "project admin counts without paths or warnings");
        Package ServerMod(string name, string[] deps)
        {
            var dir = Combine(temp, "server-mod", name);
            Disk.Write(Combine(dir,"mod.json"), new {id=name, version="1.0", apiVersion=Vault.OfcmVersion,
                dependencies=deps, server=new { enabled=true,entry="main.txt" }});
            Put(dir,"main.txt","sample");
            return v.ImportMod(dir,new());
        }
        var a = ServerMod("service.base", []);
        var b = ServerMod("service.base.added", ["service.base"]);
        var active = setup with { Mods = [new(a.Id),new(b.Id)] };
        v.Change(id,active,new());
        var root = Combine(v.WorldPath(id),"server","ofcm-mods");
        Put(root,"service.base/main.txt","changed");
        Fails(() => v.CheckWorld(id,new(),false), "server content change blocks even a fast launch");
        Put(root,"service.base/main.txt","sample");
        Put(root, ".ofcm-trust.json", "{}");
        Put(root, ".ofcm-uninstalled/old/file", "preserve");
        Put(root, ".ofcm-disabled", "#test\nservice.base\n");
        var review = v.ReviewMods(id,new());
        Expect(review.Disabled.SequenceEqual(["service.base"]) && review.Cascade.SequenceEqual(["service.base.added"]),
            "read gateway disabled ids and dependent mods");
        Fails(() => v.Change(id, setup, new()), "ordinary edit cannot erase gateway changes");
        Put(root, "extra/files.txt", "external");
        Fails(() => v.ReconcileMods(id, review.Stamp, "sync", "", new()), "refuse stale reconciliation");
        var diff = v.ReviewMods(id,new());
        Expect(diff.External.SequenceEqual(["extra"]), "distinguish new mods from quarantine");
        v.ReconcileMods(id,diff.Stamp,"restore","",new());
        Expect(!v.ReviewMods(id,new()).HasChanges && File.Exists(Combine(root,".ofcm-trust.json")) &&
            File.Exists(Combine(root,".ofcm-uninstalled/old/file")), "restore keeps gateway-owned data");
        Put(root,".ofcm-disabled","service.base");
        v.ReconcileMods(id,v.ReviewMods(id,new()).Stamp,"sync","",new());
        Expect(v.State.World(id).Setup.Mods.All(slot=>!slot.Enabled), "sync disabled mods on both sides");
        v.Change(id,setup,new());
    }

    private void LinkChecks()
    {
        if (!OperatingSystem.IsWindows() || new DriveInfo(GetPathRoot(temp)!).DriveFormat != "NTFS") return;
        using var v = new Vault(Combine(temp,"linked-library"));
        var source = Combine(temp,"independent");
        string rel = "rf4_x64_Data/scene.resource";
        var original = Disk.Child(source, rel);
        Directory.CreateDirectory(GetDirectoryName(original)!);
        var data = new byte[1048576];
        var sha = Convert.ToHexStringLower(System.Security.Cryptography.SHA1.HashData(data));
        File.WriteAllBytes(original,data);
        var record = v.ReferenceAsset(original, new(rel,data.Length,sha),new(),0,data.Length);
        var id = NewId();
        Disk.Write(Combine(v.Location("bases", id),"index.json"), new[] { record });
        v.State.Schema = 3;
        v.State.Bases.Add(new(id,"fixture","test", Standalone.Channel,source,"package",Now(),data.Length,data.Length,1,Linked:true));
        var w = new World(NewId(),"test",0,new(id,"","","CN","info",[]),Now(),Shared:data.Length);
        v.State.Worlds.Add(w);
        v.Commit();
        var target = Disk.Child(Combine(v.WorldPath(w.Id),"client"),rel);
        Expect(v.VerifyBase(id,new()).Healthy && !File.Exists(target),"external data remains outside the idle library");
        v.ActivateAssets(w,new());
        Expect(Disk.Sha(target)==record.Sha256 && v.HoldingLinks,"linked checkout");
        Expect(v.MeasureSpace(new()).ExternalBytes == data.Length, "runtime links excluded from Hub allocation");
        bool blocked = false;
        try { using var write = File.OpenWrite(target); }
        catch (IOException) { blocked = true; }
        Expect(blocked, "write through active link blocked");
        v.ReturnAssets();
        Expect(!File.Exists(target) && !v.HoldingLinks && File.Exists(original),"unlink preserves original");
        File.Move(original,original+".away");
        Fails(()=>v.ActivateAssets(w,new()),"missing original stops checkout");
        v.ReturnAssets();
        File.Move(original+".away",original);
        var linkedBase = v.State.Base(id);
        var managed = v.ChangeStorage(id,false,null,new());
        File.Move(original,original+".away");
        Expect(!managed.Linked && v.VerifyBase(id,new()).Healthy && v.State.World(w.Id).Setup.BaseId == id,
            "managed conversion survives removal of the original, preserving environment references");
        Fails(()=>v.ChangeStorage(id,true,source,new()),"invalid source cannot replace a managed copy");
        Expect(!v.State.Base(id).Linked && v.VerifyBase(id,new()).Healthy,"failed conversion preserves managed copy");
        File.Move(original+".away",original);
        v.State.Worlds.Clear();
        v.ReleaseItem(id);
        Disk.Write(Combine(v.Location("bases",id),"index.json"),new[] { record });
        v.State.Bases.Add(linkedBase);
        v.Commit();
        v.ReleaseItem(id);
        Expect(File.Exists(original) && Disk.Sha(original)==record.Sha256,"releasing linked base never deletes source");
    }
    private void ReuseChecks()
    {
        if (!OperatingSystem.IsWindows() || new DriveInfo(GetPathRoot(temp)!).DriveFormat != "NTFS")
            return;
        using var v = new Vault(Combine(temp, "asset-workspace"));
        v.State.Schema = 1; // exercise migration of the original hard-link layout
        var origin = Combine(temp, "original.asset");
        string path = "rf4_x64_Data/scene.resource";
        string id = NewId();
        var data = new byte[1048576];
        File.WriteAllBytes(origin, data);
        SteamDepot.Entry Item() => new(path, data.Length, Convert.ToHexStringLower(System.Security.Cryptography.SHA1.HashData(data)));
        var first = v.MaterializeAsset(origin, Disk.Child(v.BasePath(id), path), Item(), [], new(), 0, data.Length);
        Expect(first.Shared, "private copy received NTFS write protection");
        Disk.Write(Combine(v.Location("bases", id), "index.json"), new[] { first });
        v.State.Bases.Add(new(id, "fixture", "1", "local", "fixture", "depot", Now(), data.Length, data.Length, 1));
        var pool = v.ProtectedAssets();
        var second = v.MaterializeAsset(origin, Combine(v.Root, "second.asset"), Item(), pool, new(), 0, data.Length);
        Expect(second.Shared && v.MeasureSpace(new()).Reused == data.Length, "matched asset reused across builds");
        var partial = v.MeasureSpace(new());
        Expect(partial.Idle < data.Length && partial.IdleItems[id] == partial.Idle, "retained link excludes shared bytes from cleanup");
        var other = NewId();
        Directory.CreateDirectory(v.BasePath(other));
        File.Move(Combine(v.Root, "second.asset"), Combine(v.BasePath(other), "shared.asset"));
        v.State.Bases.Add(new(other, "fixture", "2", "local", "fixture", "depot", Now(), data.Length, data.Length, 1));
        var all = v.MeasureSpace(new());
        Expect(all.Idle == partial.Idle + data.Length && all.IdleItems[other] == 0, "all idle links together release physical bytes exactly once");
        data[0] = 1;
        File.WriteAllBytes(origin, data);
        var third = v.MaterializeAsset(origin, Combine(v.Root, "changed.asset"), Item(), pool, new(), 0, data.Length);
        Expect(third.Sha256 != first.Sha256 && v.MeasureSpace(new()).Reused == data.Length, "same size, changed content is private");
        Fails(() => v.MaterializeAsset(origin, Combine(v.Root, "bad"), Item() with { Sha1 = "other" }, pool, new(), 0, data.Length),
            "new build proof is mandatory even for equal length assets");
        Disk.Write(Combine(v.Location("bases", other), "index.json"), new[] { second });
        var src = Disk.Child(v.BasePath(id), path);
        var dest = Disk.Child(v.BasePath(other), path);
        Directory.CreateDirectory(GetDirectoryName(dest)!);
        File.Move(Combine(v.BasePath(other), "shared.asset"), dest);
        var w = new World(NewId(), "pool", 0, new(id, "", "", "CN", "info", []), Now(), Shared: first.Bytes);
        v.State.Worlds.Add(w);
        var target = Disk.Child(Combine(v.WorldPath(w.Id), "client"), path);
        Directory.CreateDirectory(GetDirectoryName(target)!);
        File.Copy(origin, target);
        Fails(v.CompactAssets, "unrelated file at an expected alias prevents migration");
        Expect(v.State.Schema == 1 && File.Exists(src) && File.Exists(dest), "preflight is read only");
        File.Move(target, target + ".private");
        Expect(SharedAssets.Link(src, target), "legacy client links the base");
        v.CompactAssets();
        Expect(v.MeasureSpace(new()).Reused == 0 && v.MeasureSpace(new()).PooledSavings == data.Length * 2L,
            "Explorer counts one physical resource across two bases and a world");
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        try
        {
            v.ActivateAssets(w, new Work(token: cancel.Token));
        }
        catch (OperationCanceledException) { }
        v.Reload();
        Expect(File.Exists(v.ReadBaseFile(id, first)) && !File.Exists(target), "cancelled checkout is recoverable");
        v.ActivateAssets(w, new());
        v.Reload();
        Expect(Disk.Sha(target) == first.Sha256 && v.ReadBaseFile(other, second) == target, "active world owns the shared bytes after restart");
        v.ReturnAssets();
        Expect(!File.Exists(target) && Disk.Sha(v.ReadBaseFile(id, first)) == first.Sha256, "return restores pool without duplicate paths");
        v.ReleaseItem(other);
        Expect(File.Exists(v.ReadBaseFile(id, first)), "removing a donor keeps referenced assets");
    }
    private void ArchiveChecks()
    {
        foreach (var name in new[] { "../escape", "/abs", "nested:alt", "a/../b", "AUX.txt", "a//b" })
            Fails(() => Disk.Child(temp, name), "invalid path " + name);
        foreach (var files in new[] { new[] { "ok", "../escape" }, new[] { "first", "FIRST" } })
        {
            var zip = Combine(temp, NewId() + ".zip");
            using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
            {
                foreach (var rel in files)
                {
                    using var entry = archive.CreateEntry(rel).Open();
                    entry.WriteByte(1);
                }
            }
            var output = Combine(temp, NewId());
            Fails(() => Archives.Unpack(zip, output, new()), "reject unsafe archive before extraction");
            Expect(!Directory.Exists(output), "nothing unpacked");
        }
    }
    private void TestRecovery(string id)
    {
        string stage, root, hash;
        using (var v = new Vault(Root))
        {
            root = v.WorldPath(id);
            hash = Disk.Sha(Combine(root, "server", "config.yaml"));
            stage = v.Location("staging", NewId());
            // The process stopped after its on-disk swap, before library.json.
            var old = Combine(stage, "old", "server");
            Directory.CreateDirectory(old);
            File.Move(Combine(root, "server", "config.yaml"), Combine(old, "config.yaml"));
            Put(root, "server/config.yaml", "partial");
            Put(root, "server/temporary", "added by stopped task");
            Put(stage, "new/server/temporary.added", "");
            Disk.Write(Combine(stage, "operation.json"), new
            {
                worldId = id,
                commitId = NewId(),
                entries = new[] { "server/config.yaml", "server/temporary" }
            });
        }
        using var reopened = new Vault(Root);
        Expect(!Directory.Exists(stage) && !File.Exists(Combine(root, "server", "temporary")) &&
            hash == Disk.Sha(Combine(root, "server", "config.yaml")), "restart rolled back interrupted file swap");
        reopened.CheckWorld(id, new(), true);
    }
}
