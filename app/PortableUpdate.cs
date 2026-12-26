using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using static Rf4Hub.Guard;
namespace Rf4Hub;

internal static class PortableUpdate
{
    private static string Key(string root) => @"Local\RF4Hub-update-" +
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Disk.Canonical(root).ToUpperInvariant())));

    internal static bool Active(string root)
    {
        if (!EventWaitHandle.TryOpenExisting(Key(root),out var active)) return false;
        using (active) return true;
    }

    private static bool Check(HubPackage stage)
    {
        var sandbox = Path.Combine(stage.Folder,"probe");
        var info = new ProcessStartInfo(stage.App)
        {
            UseShellExecute=false, WorkingDirectory=stage.Root, WindowStyle=ProcessWindowStyle.Hidden,
            ArgumentList={"--check-startup","--workspace",sandbox}
        };
        using var process = Process.Start(info)!;
        if (!process.WaitForExit(45000))
        {
            process.Kill(true);
            process.WaitForExit(5000);
            return false;
        }
        return process.ExitCode==0 && File.Exists(Path.Combine(sandbox,"reports","startup.json"));
    }

    internal static void Start(HubPackage stage,bool restart, bool safeTheme, bool recovery=false, string mirror="")
    {
        Require(CI.Equals(Environment.ProcessPath,stage.App),"请从完整解压的便携版更新。");
        var signal = @"Local\RF4Hub-ready-" + NewId();
        using var ready = new EventWaitHandle(false,EventResetMode.ManualReset,signal);
        // Only run a fresh copy of the currently installed program during recovery.
        var worker=recovery ? Path.Combine(stage.Folder,"recover-"+NewId()+".exe") : stage.Worker;
        File.Copy(stage.App,worker);
        var info = new ProcessStartInfo(worker)
        {
            UseShellExecute=false, WorkingDirectory=stage.Folder, CreateNoWindow=true,
            ArgumentList={recovery?"--recover-update":"--finish-update",Environment.ProcessId.ToString(),recovery?"recovery":stage.Version,
                recovery?"recovery":stage.VerifiedDigest,signal,restart ? (safeTheme ? "safe" : "restart") : "exit",
                stage.PublishedSha.Length==0 ? "-" : stage.PublishedSha, mirror}
        };
        using var helper = Process.Start(info)!;
        for (int i=0;i<160;i++)
        {
            if (ready.WaitOne(50)) return;
            if (helper.HasExited) break;
        }
        throw new HubError("无法启动更新程序。");
    }

    internal static int Finish(string[] args)
    {
        if (args.Length is not (7 or 8) || args[0] is not ("--finish-update" or "--recover-update") ||
            !int.TryParse(args[1],out var parentId) || args[5] is not ("restart" or "safe" or "exit")) return 2;
        var version=args[2];
        var digest=args[3];
        var signal=args[4];
        var mode=args[5];
        var publishedSha=args[6];
        var mirror=args.Length==8 ? args[7] : "";
        try { mirror=GitHubSource.NormalizeMirror(mirror); } catch (HubError) { mirror=""; }
        var stage=HubPackage.Open(AppContext.BaseDirectory,version);
        bool recovery=args[0]=="--recover-update";
        bool success=false;
        using (var active=new EventWaitHandle(false,EventResetMode.ManualReset,Key(stage.Root),out var owned))
        {
            if (!owned) return 2;
            using var parent=Process.GetProcessById(parentId);
            string worker=Environment.ProcessPath!;
            if (!CI.Equals(parent.MainModule?.FileName,stage.App) || !CI.Equals(Path.GetDirectoryName(worker),stage.Folder) ||
                recovery!=stage.Pending || Disk.Sha(stage.App)!=Disk.Sha(worker)) return 2;
            using var ready=EventWaitHandle.OpenExisting(signal);
            ready.Set();
            if (!parent.WaitForExit(30000)) return 2;
            string result;
            try
            {
                if (recovery)
                {
                    stage.Recover();
                    result="rollback";
                }
                else if (publishedSha!="-" && !new HubUpdates(stage.Root,Application.ProductVersion?.Split('+')[0] ?? "")
                    { Mirror = mirror }.StillPublished(version,publishedSha).GetAwaiter().GetResult())
                {
                    result="withdrawn";
                }
                else
                {
                    stage.Install(digest,()=>Check(stage));
                    success=true;
                    result="installed";
                }
            }
            catch (Exception) when (stage.Pending)
            {
                MessageBox.Show(Program.UiLanguage("RF4 Hub · 更新还原未完成。请保留以下目录中的备份：",
                    "RF4 Hub could not finish restoring the update. Keep the backup at:",
                    "RF4 Hub n’a pas pu terminer la restauration. Conservez la sauvegarde dans :",
                    "RF4 Hub не удалось завершить откат обновления. Сохраните резервную копию в:",
                    "O RF4 Hub não concluiu a restauração da atualização. Mantenha o backup em:") + "\n"+stage.Folder,
                    "RF4 Hub",MessageBoxButtons.OK,MessageBoxIcon.Error);
                return 3;
            }
            catch { result="rollback"; }
            try
            {
                var report=Path.Combine(stage.Root,"Config","last-update.json");
                Disk.NoLinks(report);
                Disk.Write(report,new { result, version=stage.Version });
                stage.MarkDone();
            }
            catch (Exception ex) when (ex is HubError or IOException or UnauthorizedAccessException) { }
        }
        if (mode!="exit")
        {
            var start = new ProcessStartInfo(stage.App) { UseShellExecute=false, WorkingDirectory=stage.Root };
            if (mode=="safe") start.ArgumentList.Add("--safe-theme");
            Process.Start(start)?.Dispose();
        }
        return success || recovery ? 0 : 1;
    }
}
