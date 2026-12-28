using System.ComponentModel;
using System.Diagnostics;
using System.Security.Principal;

namespace Rf4Hub;

internal sealed partial class HubForm
{
    private void ElevateExtraBackup(string root, ExtraBackupPlan plan, Work work)
    {
        using var identity = WindowsIdentity.GetCurrent();
        if (new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator))
            throw new HubError("管理员权限仍无法移动附加项，请检查文件夹保护设置或文件占用。\n" + root);
        work.Token.ThrowIfCancellationRequested();
        bool accepted = Invoke(() => MessageBox.Show(this,
            UiText("没有写入权限。是否仅为本次备份申请管理员权限？\n选择“是”后，请确认 Windows 授权提示。",
                "No write access. Request administrator rights just for this backup? Windows will ask for confirmation.",
                "Écriture refusée. Demander les droits administrateur pour cette sauvegarde uniquement ? Windows demandera confirmation.",
                "Нет прав на запись. Запросить права администратора только для этой копии? Windows запросит подтверждение.",
                "Sem permissão de escrita. Pedir direitos de administrador só para este backup? O Windows vai pedir confirmação.") +
            "\n\n" + root + "\n\n" + string.Join("\n", plan.Items) + "\n\n→ " + plan.Destination,
            "RF4 Hub", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes);
        if (!accepted) throw new HubError("已取消授权，附加项保留在原目录。");
        work.Token.ThrowIfCancellationRequested();
        var exe = Environment.ProcessPath!;
        if (!StringComparer.OrdinalIgnoreCase.Equals(exe, Path.Combine(AppContext.BaseDirectory, "RF4Hub.exe")))
            throw new HubError("请从 RF4Hub.exe 启动后重试。");
        var info = new ProcessStartInfo(exe)
        {
            UseShellExecute = true, Verb = "runas", WorkingDirectory = AppContext.BaseDirectory,
            WindowStyle = ProcessWindowStyle.Hidden
        };
        foreach (var arg in new[] { "--backup-extras", root, plan.Token, Vault.ExtraMask(plan) })
            info.ArgumentList.Add(arg);
        work.Report("等待 Windows 授权并移动附加项");
        try
        {
            using var helper = Process.Start(info) ?? throw new HubError("无法启动备份助手。");
            helper.WaitForExit();
            if (helper.ExitCode != 0)
                throw new HubError((helper.ExitCode switch
                {
                    5 => "管理员权限仍无法写入，请检查文件夹保护设置。",
                    32 => "文件仍被占用，请完成保存并退出后重试。",
                    2 => "目录已变化或无法完整移动，请重新检查原目录和备份。",
                    _ => "备份未完成，请核对原目录和备份。"
                }) + "\n" + plan.Destination);
        }
        catch (Win32Exception e) when (e.NativeErrorCode == 1223)
        {
            throw new HubError("已取消 Windows 授权，附加项保留在原目录。");
        }
    }
}
