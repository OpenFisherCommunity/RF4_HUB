namespace Rf4Hub;

// Filesystem hints are cheap enough for the library view. Only an explicit check or
// an install plan may claim 0 B, after verifying the archive against the catalog.
public record ServerSource(string Tag, string Kind, string Sha256, long Bytes, long Received = 0,
    string? PackageId = null, string? ResourceName = null, string? ResourceHash = null)
{
    public bool Local => Kind is "offline" or "installed" or "cache" or "library" or "bundled" or "complete";
}

public sealed partial class Vault
{
    internal string BundleFolder { get; init; } = Combine(AppContext.BaseDirectory, "components");

    private IEnumerable<(string Kind, string File)> ServerFiles(ServerRelease release)
    {
        Require(release.Sha256 is { Length: 64 } && release.Sha256.All(char.IsAsciiHexDigit) &&
            release.Bytes is > 0 and <= 512L << 20 && !string.IsNullOrEmpty(release.Name) &&
            GetFileName(release.Name) == release.Name, "服务发布信息无效，请重新检查版本。");
        var downloads = Combine(Root, "downloads");
        yield return ("cache", Disk.Child(downloads, release.Sha256 + ".zip"));
        yield return ("library", Disk.Child(Combine(Root, "components"), release.Name));
        yield return ("bundled", Disk.Child(BundleFolder, release.Name));
        if (ResourcePin is {} pin && pin.Matches(release))
            yield return ("offline", Disk.Child(BundleFolder, pin.Name));
        yield return ("complete", Disk.Child(downloads, release.Sha256 + ".part"));
    }

    public ServerSource CheckServer(ServerRelease release, Work? verify = null)
    {
        ServerSource Source(string kind, long received = 0, string? package = null) =>
            new(release.Tag, kind, release.Sha256, release.Bytes, received, package);
        var installed = State.Packages.Find(p => p.Kind == "server" && p.Version == release.Tag &&
            p.GameVersion == release.GameVersion);
        if (installed != null) return Source("installed", package: installed.Id);
        bool invalid = false;
        long partial = 0;
        foreach (var (kind, file) in ServerFiles(release))
        {
            verify?.Token.ThrowIfCancellationRequested();
            try
            {
                Disk.NoLinks(file);
                if (!File.Exists(file)) continue;
                long size = new FileInfo(file).Length;
                if (kind == "complete" && size < release.Bytes) { partial = size; continue; }
                var resource = kind == "offline" ? ResourcePin : null;
                if (size != (resource?.Bytes ?? release.Bytes)) { invalid = true; continue; }
                if (verify == null) return Source("candidate");
                if (Disk.Transfer(file, null, resource?.Name ?? release.Name, verify, "校验缓存").Sha256 ==
                    (resource?.Sha256 ?? release.Sha256))
                    return Source(kind) with { ResourceName = resource?.Name, ResourceHash = resource?.Sha256 };
                invalid = true;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or HubError)
            {
                invalid = true;
            }
        }
        return Source(invalid ? "invalid" : partial > 0 ? "partial" : "missing", partial);
    }

    internal async Task<Package> InstallServer(ServerSource plan, Work work)
    {
        var release = State.Releases.SingleOrDefault(r => r.Tag == plan.Tag && r.Sha256 == plan.Sha256 &&
            r.Bytes == plan.Bytes) ?? throw new HubError("服务版本已变化，请重新检查。");
        if (plan.PackageId != null)
        {
            var p = State.Package(plan.PackageId);
            Require(p.Kind == "server" && p.GameVersion == release.GameVersion && p.Version == release.Tag, "请重新预览。");
            return p;
        }
        if (plan.Local)
        {
            // Never fall back to a remote download if the reviewed local file has changed.
            var file = ServerFiles(release).Single(f => f.Kind == plan.Kind).File;
            return ImportServer(file, work, release, plan.ResourceHash ?? release.Sha256);
        }
        Require(plan.Kind is "missing" or "partial", "本地服务包校验失败。请选择匹配的原始 ZIP 或明确选择重新下载。");
        work.RequireInternet();
        return await Download(release.Tag, work);
    }
}
