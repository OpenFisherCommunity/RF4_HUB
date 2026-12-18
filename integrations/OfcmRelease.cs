using System.Text.RegularExpressions;
namespace Rf4Hub;

public sealed record OfcmFile(long Id, long Bytes, string Sha256);
public sealed record OfcmRelease(string Tag, bool Preview, OfcmFile Client, OfcmFile Overlay, bool Archived = false)
{
    internal const string Player = "OFCM-Client-win-x64.zip", Patch = "OFCM-ServerOverlay.zip";
    internal static bool Valid(OfcmFile file) => file is { Id: > 0, Bytes: > 0 and <= 268435456, Sha256.Length: 64 } &&
        file.Sha256.All(char.IsAsciiHexDigit);
    internal bool Matches(string commit) => Valid(Client) && Valid(Overlay) &&
        (Preview ? Tag == "preview-" + commit[..12] : Tag is { Length: <= 32 } && Regex.IsMatch(Tag, @"\Av[0-9]+\.[0-9]+\.[0-9]+\z"));
    internal static OfcmRelease? Parse(JsonElement row, out string commit)
    {
        commit = "";
        if (row.GetProperty("draft").GetBoolean()) return null;
        var tag = row.GetProperty("tag_name").GetString() ?? "";
        var preview = row.GetProperty("prerelease").GetBoolean();
        commit = row.GetProperty("target_commitish").GetString() ?? "";
        if (!Vault.HashId(commit)) return null;
        var assets = row.GetProperty("assets").EnumerateArray().Where(a => a.GetProperty("state").GetString()=="uploaded").ToArray();
        OfcmFile? Asset(string name)
        {
            var matches = assets.Where(a => a.GetProperty("name").GetString()==name).ToArray();
            if (matches.Length!=1 || !matches[0].TryGetProperty("digest",out var d) ||
                d.GetString() is not { Length:71 } digest || !digest.StartsWith("sha256:", StringComparison.Ordinal)) return null;
            return new(matches[0].GetProperty("id").GetInt64(), matches[0].GetProperty("size").GetInt64(), digest[7..]);
        }
        if (Asset(Player) is not {} client || Asset(Patch) is not {} overlay) return null;
        var release = new OfcmRelease(tag,preview,client,overlay);
        return release.Matches(commit) ? release : null;
    }
}

public sealed partial class Vault
{
    // Offline baseline verified against the release inventory shipped at the time of this Hub build.
    internal static BuildRevision PreviewBaseline => Fallback with
    {
        Commit = "45553de2d5c56b202eafdbc59953303d09ad1986", Date = "2026-12-13", Title = "preview-45553de2d5c5",
        Release = new("preview-45553de2d5c5",true,
            new(874945204,97958106,"1e98b6b9238db18c2c76e3b956e9a5ccd06dab4c62f9e163e24c033537c835f5"),
            new(874945588,187243,"fd4d47c0d5a5ba82f429483f14003cd202d61700aba6e36e4f54f0a712af0a40"))
    };

    private string ReleasePath(OfcmFile file) => Disk.Child(Combine(Root,"downloads"),file.Sha256+".zip");
    private bool VerifiedAsset(OfcmFile file, Work work) => Cached(file) &&
        Disk.Transfer(ReleasePath(file), null, "OFCM", work, "校验缓存").Sha256 == file.Sha256;
    private bool Cached(OfcmFile file)
    {
        var path=ReleasePath(file);
        Disk.NoLinks(path);
        return File.Exists(path) && new FileInfo(path).Length==file.Bytes;
    }
    public bool CanPrepare(BuildRevision r, bool client) => r.Release is not { Archived:true } release ||
        Cached(client ? release.Client : release.Overlay) || Built(client ? "framework" : "enhanced",r)!=null;

    internal async Task<string> ReleaseZip(BuildRevision revision, bool client, Work work)
    {
        Require(Supported(revision) && revision.Release != null,"找不到匹配的增强版本，请重新选择。");
        var release=revision.Release;
        var file=client ? release.Client : release.Overlay;
        var name=client ? OfcmRelease.Player : OfcmRelease.Patch;
        var path=ReleasePath(file);
        var part=ChangeExtension(path,"part");
        Disk.NoLinks(part);
        if (Cached(file) && Disk.Transfer(path,null,name,work,"校验缓存").Sha256==file.Sha256)
            return path;
        Require(!release.Archived,"此预览版已下架，请选择可用版本。");
        Disk.Space(Root,file.Bytes);
        var meta=new ServerRelease(release.Tag,revision.Game,name,file.Bytes,file.Sha256,file.Id);
        var urls=new[] { "https://github.com/OpenFisherCommunity/OFCM/releases/download/"+release.Tag+"/"+name,
            OfcmRepo+"releases/assets/"+file.Id };
        for (var attempt=0; attempt<3; attempt++)
        {
            work.Token.ThrowIfCancellationRequested();
            try
            {
                await Fetch(urls[attempt%2],part,meta,work, client ? "下载客户端增强包" : "下载服务端补丁");
                if (new FileInfo(part).Length!=file.Bytes) throw new IOException("下载未完成，请重试。");
                if (Disk.Transfer(part,null,name,work,"核对发布摘要").Sha256!=file.Sha256)
                {
                    File.Delete(part);
                    throw new HubError("增强包摘要不符，请重新检查版本。");
                }
                File.Move(part,path,true);
                return path;
            }
            catch (Exception e) when (!work.Token.IsCancellationRequested &&
                e is IOException or HttpRequestException or TaskCanceledException)
            {
                if (attempt==2) throw new HubError("增强包下载失败，请检查版本或重试。");
                await Task.Delay(350*(attempt+1),work.Token);
            }
        }
        throw new InvalidOperationException();
    }
}
