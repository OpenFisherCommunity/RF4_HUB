using System.Net;
using System.Net.Http.Headers;
using System.Text.RegularExpressions;

namespace Rf4Hub;

public sealed partial class Vault
{
    private const string Repo = "OpenFisherCommunity/rf4_server_simulator";
    private const string Api = "https://api.github.com/repos/" + Repo;
    private static readonly HttpClient Http = Client();
    private static HttpClient Client()
    {
        var http = new HttpClient(new HttpClientHandler { UseCookies = false, MaxAutomaticRedirections = 5 }) { Timeout = TimeSpan.FromMinutes(4) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("RF4-Hub/0.1");
        return http;
    }
    internal HttpClient ServerFeed { get; init; } = Http;

    internal static bool PreviewTag(string tag) => tag.StartsWith("preview-", StringComparison.Ordinal);

    private static bool ValidServerTag(string tag, bool preview)
    {
        if (!preview)
            return Regex.IsMatch(tag, @"\Av[0-9]+\.[0-9]+\.[0-9]+\z") && Version.TryParse(tag[1..], out _);
        return Regex.IsMatch(tag, @"\Apreview-[0-9]{8}T[0-9]{6}Z-[0-9a-f]{7}\z") &&
            DateTime.TryParseExact(tag[8..24], "yyyyMMdd'T'HHmmss'Z'", System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None, out _);
    }

    public async Task<List<ServerRelease>> Releases(Work work, bool preview = false)
    {
        work.RequireInternet();
        work.Report("检查社区发布版本");
        using var token = CancellationTokenSource.CreateLinkedTokenSource(work.Token);
        token.CancelAfter(TimeSpan.FromSeconds(30));
        var bytes = await ServerFeed.GetByteArrayAsync(Api + "/releases?per_page=100", token.Token);
        Require(bytes.Length < 6 << 20, "发布记录超过上限。");
        using var doc = JsonDocument.Parse(bytes);
        var known = State.Releases.ToList();
        foreach (var release in doc.RootElement.EnumerateArray())
        {
            if (release.GetProperty("draft").GetBoolean() || release.GetProperty("prerelease").GetBoolean() != preview)
                continue;
            string tag = release.GetProperty("tag_name").GetString() ?? "";
            if (!ValidServerTag(tag, preview))
                continue;
            var version = Regex.Match(release.GetProperty("body").GetString() ?? "", @"客户端版本[^\d\r\n]{0,15}(4\.\d+\.\d{4,6})(?!\d)").Groups[1].Value;
            foreach (var file in release.GetProperty("assets").EnumerateArray())
            {
                var name = file.GetProperty("name").GetString();
                if (name != "rf4_server_simulator-" + tag + "-windows-amd64.zip" || !file.TryGetProperty("digest", out var d))
                    continue;
                var hash = d.GetString() ?? "";
                if (!Regex.IsMatch(hash, "^sha256:[a-f0-9]{64}$"))
                    continue;
                var old = known.Find(x => x.Tag == tag);
                if (old != null)
                    Require(old.Sha256 == hash[7..], "已知发布包的摘要发生变化，保留旧版本，请查看上游发布记录。");
                var size = file.GetProperty("size").GetInt64();
                if (size <= 0 || size > 512L << 20)
                    continue;
                if (old != null)
                {
                    Require(old.Bytes == size, "服务版本已变化，请重新检查。");
                    version = old.GameVersion;
                    known.Remove(old);
                }
                if (version.Length == 0)
                    continue;
                known.Add(new(tag, version, name, size, hash[7..], file.GetProperty("id").GetInt64()));
            }
        }
        State.Releases.Clear();
        State.Releases.AddRange(known.OrderByDescending(x => Version.TryParse(x.Tag[1..], out var v) ? v : null)
            .ThenByDescending(x => x.Tag, StringComparer.Ordinal));
        State.CheckedAt = Now();
        Commit("检查服务端更新", preview ? "预览版" : "正式版");
        return State.Releases;
    }
    public async Task<List<CommunityMod>> RefreshCommunity(Work work)
    {
        work.RequireInternet();
        work.Report("更新社区名录");
        byte[] bytes = await Http.GetByteArrayAsync("https://raw.githubusercontent.com/OpenFisherCommunity/OFCM/main/community-mods/mods.json", work.Token);
        Require(bytes.Length < 2 << 20, "名录过大。");
        using var doc = JsonDocument.Parse(bytes);
        Require(doc.RootElement.GetProperty("schema").GetInt32() == 1, "社区名录格式已更新。");
        var mods = doc.RootElement.GetProperty("mods").Deserialize<List<CommunityMod>>(Disk.Json);
        Require(mods is { Count: > 0 and <= 5000 }, "没有可读取的社区名录。");
        var valid = mods.Where(x => x.Name != null && ValidRepo(x.Repo) && x.Sides is {Length: > 0} &&
            x.Sides.All(side => side != null) && !string.IsNullOrEmpty(x.Id) && !string.IsNullOrEmpty(x.Version))
            .DistinctBy(x=>x.Id).ToList();
        Require(valid.Count > 0, "未找到有效条目，保留已有名录。");
        State.Community.Clear();
        State.Community.AddRange(valid);
        IncludePortrait();
        State.CatalogTime = Now();
        Commit("更新社区名录", $"收录 {State.Community.Count} 项");
        return State.Community;
    }
    public static bool ValidRepo(string? url) => Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
        uri.Scheme == "https" && uri.Host == "github.com" && uri.IsDefaultPort &&
        string.IsNullOrEmpty(uri.UserInfo) && uri.Segments.Length >= 3;
    public long PartialSize(ServerRelease release)
    {
        var path = Disk.Child(Combine(Root, "downloads"), release.Sha256 + ".part");
        Disk.NoLinks(path);
        return File.Exists(path) ? new FileInfo(path).Length : 0;
    }
    public async Task<Package> Download(string tag, Work work)
    {
        var release = State.Releases.Single(x => x.Tag == tag);
        var part = Disk.Child(Combine(Root, "downloads"), release.Sha256 + ".part");
        var final = ChangeExtension(part, "zip");
        Disk.NoLinks(part);
        Disk.NoLinks(final);
        if (File.Exists(final) && Disk.Sha(final) == release.Sha256)
            return ImportServer(final, work, release);
        var urls = new List<string>();
        if (release.AssetId > 0)
            urls.Add(Api + "/releases/assets/" + release.AssetId);
        urls.Add("https://github.com/" + Repo + "/releases/download/" + tag + "/" + release.Name);
        Disk.Space(Root, release.Bytes);
        for (int i = 0; i < 3; i++)
        {
            work.Report(i == 0 ? "连接社区发布页" : "重新连接下载", 0, release.Bytes, tag);
            try
            {
                await Fetch(urls[i % urls.Count], part, release, work, client:ServerFeed);
                Require(new FileInfo(part).Length == release.Bytes, "下载未完成，请重试。");
                if (Disk.Transfer(part, null, release.Name, work, "核对发布摘要").Sha256 != release.Sha256)
                {
                    File.Delete(part);
                    throw new HubError("服务端 SHA-256 不匹配，已丢弃未通过校验的下载。");
                }
                File.Move(part, final, true);
                return ImportServer(final, work, release);
            }
            catch (Exception e) when ((e is IOException or HttpRequestException or TaskCanceledException) &&
                !work.Token.IsCancellationRequested && i < 2)
            {
                await Task.Delay(400 * (1 + i), work.Token);
            }
        }
        throw new HubError("社区发布页连接中断，已保留可续传的部分。");
    }

    private static async Task Fetch(string url, string part, ServerRelease rel, Work work, string title = "下载服务端",
        HttpClient? client = null)
    {
        long offset = File.Exists(part) ? new FileInfo(part).Length : 0;
        if (offset == rel.Bytes)
            return;
        work.RequireInternet();
        if (offset > rel.Bytes)
            offset = 0;
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/octet-stream"));
        if (offset > 0)
            request.Headers.Range = new RangeHeaderValue(offset, null);
        using var response = await (client ?? Http).SendAsync(request, HttpCompletionOption.ResponseHeadersRead, work.Token);
        if (response.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable)
        {
            if (File.Exists(part))
                File.Delete(part);
            throw new IOException("请重新下载。");
        }
        response.EnsureSuccessStatusCode();
        if (response.StatusCode != HttpStatusCode.PartialContent)
            offset = 0;
        else
            Require(response.Content.Headers.ContentRange?.From == offset, "服务端返回下载区间不符。");
        await using var src = await response.Content.ReadAsStreamAsync(work.Token);
        await using var dest = new FileStream(part, offset > 0 ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.Read, 131072, true);
        var buffer = new byte[131072];
        using var idle = CancellationTokenSource.CreateLinkedTokenSource(work.Token);
        while (true)
        {
            idle.CancelAfter(TimeSpan.FromSeconds(35));
            var n = await src.ReadAsync(buffer, idle.Token);
            if (n == 0)
                break;
            Require(offset + n <= rel.Bytes, "下载内容超过预期大小。");
            await dest.WriteAsync(buffer.AsMemory(0, n), work.Token);
            work.Report(title, offset += n, rel.Bytes, rel.Tag);
        }
    }
}
