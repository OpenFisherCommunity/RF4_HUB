using System.Diagnostics;

namespace Rf4Hub;

public sealed partial class Vault
{
    public const string EnhancedSourceVersion = "v0.1.13";
    public const long BuildSpace = 3200L << 20;
    internal const string SimulatorPin = "5cdae93eff49c6944a8e3947fd15652e0dcc13fb";
    internal const string FrameworkPin = "82389e5b5248c7a5b8c7a4e35cae099238defd4f";
    internal static string EnhancedBuild => EnhancedSourceVersion + "+" + SimulatorPin[..7];
    public async Task<Package> BuildEnhanced(string sourceId, string? goExe, Work work, BuildRevision? revision = null)
    {
        work.RequireInternet();
        var selected = revision == null ? Fallback : Revision(revision.Commit);
        var rel = State.Package(sourceId);
        Require(rel.Kind == "server" && rel.Version == selected.Stock && rel.GameVersion == selected.Game, $"请先安装社区标准版 {selected.Stock}。");
        using var stage = new Stage(this);
        Disk.Space(Root, BuildSpace);
        string go = string.IsNullOrWhiteSpace(goExe) ? await ToolExe(GoTool,stage.Path,work) : Disk.Input(goExe);
        Require(CI.Equals(GetFileName(go), "go.exe"), "请选择 Go 1.27.3 工具链的 go.exe。");
        string git = SystemGit() ?? await ToolExe(GitTool,stage.Path,work);
        var sim = Combine(stage.Path, "sim");
        var ofcm = Combine(stage.Path, "ofcm");
        var logs = Combine(Root, "reports", "build-ofcm.log");
        await File.WriteAllTextAsync(logs, "OFCM " + selected.Commit + Environment.NewLine, work.Token);
        async Task<string> Run(string where, string exe, string label, params string[] args)
        {
            work.Report(label);
            var start = new ProcessStartInfo(exe)
            {
                UseShellExecute = false,
                WorkingDirectory = where,
                CreateNoWindow = true,
                RedirectStandardError = true,
                RedirectStandardOutput = true
            };
            foreach (var arg in args)
                start.ArgumentList.Add(arg);
            start.Environment["GIT_TERMINAL_PROMPT"] = "0";
            start.Environment["PATH"] = GetDirectoryName(git) + ";" + GetDirectoryName(go) + ";" + Environment.GetEnvironmentVariable("PATH");
            start.Environment.Remove("GOROOT");
            // The module hashes are pinned by upstream go.sum. Keep Go verification enabled.
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("GOPROXY")) &&
                System.Globalization.CultureInfo.CurrentCulture.Name == "zh-CN")
                start.Environment["GOPROXY"] = "https://goproxy.cn|https://proxy.golang.org";
            start.Environment["GOPATH"] = Combine(stage.Path,"gp");
            start.Environment["GOCACHE"] = Combine(stage.Path,"gc");
            start.Environment["GOFLAGS"] = "-modcacherw";
            start.Environment["GOWORK"] = "off";
            start.Environment["GOTOOLCHAIN"] = "local";
            start.Environment["CGO_ENABLED"] = "0";
            using var p = Process.Start(start) ?? throw new HubError("无法启动构建工具。");
            var output = p.StandardOutput.ReadToEndAsync();
            var error = p.StandardError.ReadToEndAsync();
            // Stop at stage boundaries: do not interrupt shared compiler caches.
            await p.WaitForExitAsync();
            var text = await output;
            File.AppendAllText(logs, label + "\n" + text + await error + Environment.NewLine);
            work.Token.ThrowIfCancellationRequested();
            Require(p.ExitCode == 0, label + "失败。请查看资料库 reports/build-ofcm.log。");
            return text.Trim();
        }
        async Task Fetch(string name, string commit, string folder)
        {
            Directory.CreateDirectory(folder);
            await Run(folder, git, "准备独立工作目录", "init", "-q");
            await Run(folder, git, "获取锁定版本 · " + name, "fetch", "--depth=1", "--no-tags",
                "https://github.com/OpenFisherCommunity/" + name + ".git", commit);
            await Run(folder, git, "检出 " + name, "-c", "core.autocrlf=false", "checkout", "--detach", "FETCH_HEAD");
            Require(await Run(folder, git, "校验提交", "rev-parse", "HEAD") == commit, "上游版本与锁定记录不符。");
        }
        Require((await Run(stage.Path, go, "检查 Go 环境", "version")).Contains("go1.27.3 windows/amd64"),
            "此增强版需要 Windows x64 Go 1.27.3。");
        if (selected.Release!=null)
        {
            var zip=await ReleaseZip(selected,false,work);
            Archives.Unpack(zip,ofcm,work,64L<<20);
            var locked=InspectLock(selected.Commit,selected.Date,selected.Title,
                Disk.Read<JsonElement>(Combine(ofcm,"server/overlay/upstream.lock.json"),65536),
                selected.Api);
            Require(locked==(selected with {Release=null}),"源码与预览版本不符，请重新检查。");
        }
        else
        {
            await Fetch("OFCM", selected.Commit, ofcm);
            ValidateSource(ofcm, selected);
        }
        await Fetch("rf4_server_simulator", selected.Simulator, sim);
        var overlay = Combine(ofcm, "server", "overlay");
        var patch = Combine(overlay, "patches", "core.patch");
        await Run(sim, git, "预检增强补丁", "apply", "--check", "--whitespace=nowarn", patch);
        await Run(sim, git, "应用增强补丁", "apply", "--whitespace=nowarn", patch);
        var files = Combine(overlay, "files");
        foreach (string file in Disk.Files(files))
        {
            var dest = Disk.Child(sim, Disk.Rel(files, file));
            Directory.CreateDirectory(GetDirectoryName(dest)!);
            File.Copy(file, dest);
        }
        await Run(sim, go, "验证服务端与 OFCM · 可能需要数分钟", "test", "-count=1", "./...");
        string result = Combine(stage.Path, "result");
        DeployPackage(rel, result, work);
        foreach (string name in new[] { "gateway", "gameserver", "seed", "admin" })
        {
            var cmd = name is "gateway" or "gameserver" ? "ofcm-" + name : name;
            await Run(sim, go, "编译 " + cmd, "build", "-trimpath", "-buildvcs=false", "-ldflags",
                "-s -w -X rf4server/internal/buildinfo.GitCommit=" + selected.Simulator + " -X rf4server/internal/buildinfo.Version=" + selected.Stock[1..] + "-ofcm",
                "-o", Combine(result, "bin", name + ".exe"), "./cmd/" + cmd);
        }
        return Collect(result, stage, "enhanced", selected.ServerVersion, "OFCM 增强版", rel.GameVersion, selected.Commit, work, serverApi: selected.Api);
    }
}
