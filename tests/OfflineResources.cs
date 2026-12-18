using System.IO.Compression;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using Rf4Hub;
using static Scenarios;
using static System.IO.Path;

internal sealed partial class Offline
{
    private void CheckOfflineResources()
    {
        using var sample = new Vault(Combine(temp, "offline-pin"));
        var pin = sample.ResourcePin ?? throw new Exception("Missing offline resource pin");
        var release = sample.State.Releases.Single(pin.Matches);
        var bundle = Combine(temp, "offline-bundle");
        Directory.CreateDirectory(bundle);
        var file = Combine(bundle, pin.Name);
        File.WriteAllText(file, "invalid");
        using var invalid = new Vault(Combine(temp, "offline-invalid")) { BundleFolder = bundle };
        Expect(invalid.CheckServer(release, new()).Kind == "invalid", "resource pack size mismatch is never advertised as ready");
        Fails(() => invalid.ImportServer(file, new()), "untrusted resource ZIP rejected before initialization");

        var desktop = Environment.GetEnvironmentVariable("RF4HUB_TEST_FULL_FOLDER");
        if (string.IsNullOrEmpty(desktop)) return;
        var bins = Combine(desktop, "compatibility", "bin");
        var original = Combine(desktop, "components", pin.Name);
        File.Copy(original, file, true);
        using (var archive = ZipFile.OpenRead(file))
        {
            Expect(archive.Entries.All(e => !e.FullName.StartsWith("certs/") && !e.FullName.StartsWith("data/") &&
                !e.FullName.EndsWith(".key") && e.FullName != "config.yaml" && !e.FullName.EndsWith(".cmd") &&
                e.FullName != "bin/join.json" && e.FullName != "bin/join.exe"), "distribution has no old trust files or login scripts");
        }
        using var requests = new NoRequests();
        using var http = new HttpClient(requests);
        using var v = new Vault(Combine(temp, "offline-full")) { BundleFolder = bundle, CompatibilityBin = bins, ServerFeed = http };
        var work = new Work(internet:false);
        var plan = v.CheckServer(release, work);
        Expect(plan is { Local:true, Kind:"offline" } && plan.ResourceHash == pin.Sha256, "full package verifies for zero-byte install");
        using (var output = File.OpenWrite(file)) output.WriteByte(0);
        Fails(() => v.InstallServer(plan, work).GetAwaiter().GetResult(), "same-size tampering after preview is rejected");
        File.Copy(original, file, true);
        var installed = v.InstallServer(plan, work).GetAwaiter().GetResult();
        Expect(v.ImportServer(file, work).Id == installed.Id && v.State.Packages.Count == 1,
            "offline install retry keeps local keys and package identity");
        string PublicKey(Vault vault, Package p)
        {
            var path = vault.PackagePath(p.Id);
            using var cert = X509Certificate2.CreateFromPemFile(Combine(path,"certs","server.crt"), Combine(path,"certs","server.key"));
            Expect(cert.HasPrivateKey && cert.MatchesHostname("127.0.0.1"), "locally generated TLS pair covers loopback");
            var key = Disk.Read<JsonElement>(Combine(path,"bin","join.json")).GetProperty("config_key").GetString()!;
            Expect(UnifiedEntry.PublicKey(key), "local invitation public key is valid");
            return key;
        }
        using var other = new Vault(Combine(temp, "offline-second"))
            { CompatibilityBin = bins, BundleFolder = GetDirectoryName(original)!, ServerFeed = http };
        var setup = Prepare(other);
        other.State.Packages.Remove(other.State.Package(setup.ServerId));
        other.State.Bases[0] = other.State.Bases[0] with { Channel = Standalone.Channel, Proof = Standalone.Proof };
        other.Preferences(other.State.Preferences with { LocalResourcesOnly = true });
        var first = other.ReviewFirstPlay(setup.BaseId, null, work);
        Expect(first.Server is { Kind:"offline", Local:true }, "first play finds the bundled offline resource");
        var world = other.PrepareFirstPlay(first, "Local test", false, work).GetAwaiter().GetResult();
        Expect(other.PrepareFirstPlay(first, "Local test", false, work).GetAwaiter().GetResult().Id == world.Id &&
            other.State.Worlds.Count == 1, "full package creates one playable setup across retries");
        var second = other.State.Package(world.Setup.ServerId);
        Expect(PublicKey(v, installed) != PublicKey(other, second) &&
            Disk.Sha(Combine(v.PackagePath(installed.Id),"certs","server.crt")) !=
            Disk.Sha(Combine(other.PackagePath(second.Id),"certs","server.crt")), "different libraries never share generated trust material");
        other.BindLogin(world, Combine(other.WorldPath(world.Id), "server"));
        Handoff.Check(other, world, Combine(bins, "launcher.exe")).GetAwaiter().GetResult();
        Expect(requests.Count == 0, "offline resources install without release or download requests");
    }
}
