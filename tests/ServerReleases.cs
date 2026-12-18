using System.IO.Compression;
using System.Text.Json;
using Rf4Hub;
using static Scenarios;
using static System.IO.Path;

internal sealed partial class Offline
{
    private sealed class ServerListing : HttpMessageHandler
    {
        public string Json = "";
        public Dictionary<long, string> Files = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            var url = request.RequestUri!;
            Expect(url.Host == "api.github.com", "server requests stay on the release API");
            HttpContent content = url.AbsolutePath.EndsWith("/releases", StringComparison.Ordinal)
                ? new StringContent(Json) : new StreamContent(File.OpenRead(Files[long.Parse(url.Segments[^1])]));
            return Task.FromResult(new HttpResponseMessage { Content = content });
        }
    }

    private void CheckServerReleases()
    {
        using var feed = new ServerListing();
        using var client = new HttpClient(feed);
        using var v = new Vault(Combine(temp, "server-catalog")) { ServerFeed = client };
        const string notes = "支持客户端版本：4.0.25034";
        // Optional local outputs exercise the same flow with both real rf4ss build scripts.
        (string Tag, string Body) PackageFor(long id, string tag, string variable)
        {
            var path = Environment.GetEnvironmentVariable(variable);
            if (!string.IsNullOrEmpty(path))
            {
                feed.Files[id] = path;
                return (GetFileName(path)["rf4_server_simulator-".Length..^"-windows-amd64.zip".Length],
                    File.ReadAllText(Combine(GetDirectoryName(path)!, "release-notes.md")));
            }
            var file = feed.Files[id] = Combine(temp, "server-fixtures", tag + ".zip");
            ServerFixture(file);
            using var zip = ZipFile.Open(file, ZipArchiveMode.Update);
            zip.CreateEntry("bundle/" + tag + ".txt");
            return (tag, notes);
        }
        var stable = PackageFor(1, "v8.9.10", "RF4HUB_TEST_STABLE_ZIP");
        var preview = PackageFor(2, "preview-20261218T103000Z-abcdef0", "RF4HUB_TEST_PREVIEW_ZIP");
        var hashes = feed.Files.ToDictionary(x => x.Key, x => "sha256:" + Disk.Sha(x.Value));
        object Entry(string tag, bool prerelease, long id, string body = notes, bool draft = false,
            string? digest = null, string? name = null) => new {
            tag_name = tag, prerelease, draft, body,
            assets = new[] { new { id, digest = digest ?? hashes[id], size = new FileInfo(feed.Files[id]).Length,
                name = name ?? $"rf4_server_simulator-{tag}-windows-amd64.zip" } }
        };
        feed.Json = JsonSerializer.Serialize(new[] {
            Entry(stable.Tag, false, 1, stable.Body), Entry(preview.Tag, true, 2, preview.Body),
            Entry("preview-20261218T103000Z-1234567", false, 1), Entry("v8.9.11", true, 2),
            Entry("preview-20260230T103000Z-abcdef0", true, 2), Entry("preview-bad", true, 2),
            Entry("v8.9.12", false, 1, ""), Entry("v8.9.13", false, 1, draft:true),
            Entry("v8.9.14", false, 1, digest:""), Entry("v8.9.15", false, 1, name:"other.zip")
        });
        v.State.Releases.Clear();
        var session = new HubSession(v, p => p, "test", false, "");
        void Check(bool preview) => session.Execute("refresh", JsonSerializer.SerializeToElement(new { preview }),
            new()).GetAwaiter().GetResult();
        Check(false);
        Expect(v.State.Releases.Single().Tag == stable.Tag, "stable refresh ignores preview and invalid assets");
        Fails(() => v.ImportServer(feed.Files[2], new()), "unlisted preview cannot be imported");
        Check(true);
        Check(false);
        v.Reload();
        Expect(v.State.Releases.Select(x => x.Tag).SequenceEqual([stable.Tag, preview.Tag]),
            "explicit preview refresh persists and keeps stable first");
        foreach (var r in v.State.Releases.ToArray())
        {
            var path = feed.Files[r.AssetId];
            var installed = v.Download(r.Tag, new()).GetAwaiter().GetResult();
            Expect(installed.Version == r.Tag && v.ImportServer(path, new(internet:false)).Id == installed.Id,
                "verified download and offline reimport agree for " + r.Tag);
            var damaged = Combine(temp, "damaged-release.zip");
            File.Copy(path, damaged, true);
            using (var file = File.OpenWrite(damaged)) file.WriteByte(0);
            Fails(() => v.ImportServer(damaged, new()), "reject same-length modified ZIP");
        }
        feed.Json = JsonSerializer.Serialize(new[] { Entry(preview.Tag, true, 2, digest:hashes[1]) });
        Fails(() => Check(true), "known preview digest cannot change");
        Expect("sha256:" + v.State.Releases.Last().Sha256 == hashes[2], "failed refresh preserves trusted digest");
    }
}
