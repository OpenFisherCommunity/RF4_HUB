using System.Text.Json;
using System.Diagnostics;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace Rf4Hub;

internal sealed partial class HubForm : Form
{
    private Vault vault;
    private AdminWindow? adminWindow;
    private readonly Dictionary<string, long> checkpoints = new();
    private void Mark(string name)
    {
        if (Program.CheckStartup)
            checkpoints[name] = Program.Startup.ElapsedMilliseconds;
    }
    private const string Origin = "https://hub.rf4.local";
    private WebView2 view;
    private bool browserFailed;
    private long documentVersion;
    private bool openingDocument;
    private bool foregroundRequest;
    private TaskCompletionSource? sessionIdle;
    private WebView2 CreateView() => new() { Dock = DockStyle.Fill, DefaultBackgroundColor = BackColor, AllowExternalDrop = true };
    private readonly System.Windows.Forms.Timer pulse = new() { Interval = 3200 };
    private CancellationTokenSource? operation;
    private string? liveJson;
    private LiveState? previousLive;
    private DateTime nextReturnAttempt;
    private bool terminating, checking;
    private BrowserCache? browserCache;
    private readonly HashSet<string> picks = new(StringComparer.OrdinalIgnoreCase);
    private readonly bool safeTheme;
    public HubForm(Vault store, bool safeTheme = false)
    {
        this.safeTheme = safeTheme;
        vault = store;
        session = NewSession();
        Mark("library");
        Text = "RF4 Hub";
        AllowDrop = true;
        DragEnter += OnModDragEnter;
        DragDrop += OnModDragDrop;
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        BackColor = ColorTranslator.FromHtml(Appearance.Current.Theme(store.State.Preferences.Theme).Colors["base"]);
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;
        MinimumSize = new Size(760, 530);
        Size = new Size(LogicalToDeviceUnits(1330), LogicalToDeviceUnits(850));
        var workArea = Screen.PrimaryScreen!.WorkingArea;
        Width = Math.Min(Width, workArea.Width);
        Height = Math.Min(Height, workArea.Height);
        bool invisible = Program.CheckStartup;
#if DEBUG
        invisible |= TestMode;
#endif
        if (invisible)
        {
            StartPosition = FormStartPosition.Manual;
            Location = new Point(-5800, 60);
            ShowInTaskbar = false;
            ClientSize = new Size(1350, 810);
        }
        view = CreateView();
        Controls.Add(view);
        pulse.Tick += async (_, _) => await Pulse();
        FormClosing += (_, e) =>
        {
            if (operation is { } current)
            {
                e.Cancel = true;
                if (MessageBox.Show(this, UiText("任务仍在进行。取消后会在可中断的步骤停止，已完成的操作会保留。",
                    "Stop at the next safe point? Completed work will be kept.",
                    "Arrêter dès que possible ? Les opérations terminées seront conservées.",
                    "Остановить задачу при первой возможности? Выполненные действия сохранятся.",
                    "Interromper no próximo ponto seguro? O trabalho concluído será mantido."),
                    UiText("返回还是取消？","Cancel task?","Annuler la tâche ?","Отменить задачу?","Cancelar a tarefa?"),
                    MessageBoxButtons.OKCancel, MessageBoxIcon.Question) == DialogResult.OK && operation == current)
                    current.Cancel();
            }
            else
            {
                if (e.CloseReason == CloseReason.UserClosing && !Program.CheckStartup &&
                    Environment.GetEnvironmentVariable("RF4HUB_UI_CHECK") != "1" && vault.Runtime().Lan)
                {
                    var choice = MessageBox.Show(this, UiText(
                        "保持开服并最小化 Hub？选择“否”返回房间，点「停止开服」可查看在线人数并安全停服。",
                        "Keep hosting and minimize Hub? Choose No to return to the room and stop hosting safely.",
                        "Continuer à héberger et réduire Hub ? Non revient au salon pour arrêter le serveur.",
                        "Оставить сервер включённым и свернуть Hub? Нет — вернуться в комнату для остановки.",
                        "Continuar hospedando e minimizar o Hub? Escolha Não para voltar à sala e interromper a hospedagem com segurança."),
                        "RF4 Hub", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                    e.Cancel = true;
                    if (choice == DialogResult.Yes) WindowState = FormWindowState.Minimized;
                    return;
                }
                if (vault.HoldingLinks && e.CloseReason == CloseReason.UserClosing)
                {
                    try
                    {
                        EnsureRecovered();
                        vault.ReturnAssets();
                    }
                    catch (Exception ex) when (ex is HubError or IOException or UnauthorizedAccessException)
                    {
                        e.Cancel = true;
                        MessageBox.Show(this, UiText("链接模式需要保持 Hub 打开。请先退出游戏和本地服务，再关闭 Hub。","Exit the game and local services before closing Hub in linked mode.","Quittez le jeu et les services avant de fermer Hub.","Завершите игру и службы перед закрытием Hub.","No modo vinculado, mantenha o Hub aberto. Feche o jogo e os serviços locais antes de encerrar o Hub.") + "\n" + ex.Message,
                            UiText("保护原游戏资源","Linked files","Fichiers liés","Связанные файлы","Arquivos vinculados"), MessageBoxButtons.OK, MessageBoxIcon.Information);
                        return;
                    }
                }
                if (e.CloseReason==CloseReason.UserClosing && !FinishUpdate())
                {
                    e.Cancel=true;
                    return;
                }
                terminating = true;
                pulse.Stop();
            }
        };
        FormClosed += (_, _) =>
        {
            backgroundStop?.Cancel();
            if (!transferred) prepared?.Discard();
            pulse.Dispose();
            view.Dispose();
            browserCache?.Dispose();
            vault.Dispose();
        };
    }

    private void OnModDragEnter(object? sender, DragEventArgs e)
    {
        if (e.Data is not { } data || !data.GetDataPresent(DataFormats.FileDrop))
        {
            e.Effect = DragDropEffects.None;
            return;
        }

        var files = (string[]?)data.GetData(DataFormats.FileDrop);
        e.Effect = files is { Length: 1 } && IsModDrop(files[0]!)
            ? DragDropEffects.Copy
            : DragDropEffects.None;
    }

    private async void OnModDragDrop(object? sender, DragEventArgs e)
    {
        if (e.Data is not { } data) return;
        var files = (string[]?)data.GetData(DataFormats.FileDrop);
        if (files is not { Length: 1 } || !IsModDrop(files[0]!)) return;
        await ImportDroppedMod(files[0]!);
    }

    private static bool IsModDrop(string path) =>
        File.Exists(path) && (path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ||
                              string.Equals(Path.GetFileName(path), "mod.json", StringComparison.OrdinalIgnoreCase));

    private async Task ImportDroppedMod(string path)
    {
        if (foregroundRequest || operation is not null)
        {
            MessageBox.Show(this, UiText("请先等待当前任务完成。", "Please wait for the current task to finish.",
                "Attendez la fin de la tâche en cours.", "Дождитесь завершения текущей задачи.",
                "Aguarde a conclusão da tarefa atual."), "RF4 Hub", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        operation = new CancellationTokenSource();
        try
        {
            var token = operation.Token;
            Action<ProgressUpdate> progress = p => Send(new { type = "dropModProgress", data = p });
            var work = new Work(progress, token);
            var package = await Task.Run(() => vault.ImportMod(path, work), token);
            Send(new { type = "dropModImported", package });
        }
        catch (OperationCanceledException) { }
        catch (Exception error) when (error is HubError or IOException or UnauthorizedAccessException)
        {
            Send(new { type = "dropModFailed", message = error.Message });
        }
        finally
        {
            operation.Dispose();
            operation = null;
        }
    }
    protected override async void OnShown(EventArgs e)
    {
        base.OnShown(e);
        await OpenBrowser();
    }

    private async Task OpenBrowser(bool recovering = false)
    {
        try
        {
            if (recovering)
            {
                // Leave WebView2's event callback before disposing its controller.
                // The new page must not race the old operation for its initial state.
                await Task.Yield();
                await WaitForSession();
                if (WindowClosed) return;
                view.Dispose();
                browserCache?.Dispose();
                view = CreateView();
                Controls.Add(view);
            }
            browserCache = BrowserCache.Rent();
            var directory = browserCache.Folder;
            Mark("window");
            var env = await CoreWebView2Environment.CreateAsync(null, directory);
            if (WindowClosed) return;
            Mark("environment");
            await view.EnsureCoreWebView2Async(env);
            if (WindowClosed) return;
            Mark("browser");
            var core = view.CoreWebView2;
            browserCache.SetOwner(core.BrowserProcessId);
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.AreHostObjectsAllowed = false;
            core.Settings.IsPasswordAutosaveEnabled = false;
            core.Settings.IsGeneralAutofillEnabled = false;
            core.SetVirtualHostNameToFolderMapping("hub.rf4.local", Path.Combine(AppContext.BaseDirectory, "web"),
                CoreWebView2HostResourceAccessKind.DenyCors);
            core.NavigationStarting += (_, nav) => nav.Cancel = nav.Uri != Origin + "/index.html";
            core.NewWindowRequested += (_, request) => request.Handled = true;
            core.PermissionRequested += (_, p) => p.State = CoreWebView2PermissionState.Deny;
            core.DownloadStarting += (_, download) => download.Cancel = true;
            ConfigureThemeSandbox(core);
            if (safeTheme)
                await core.AddScriptToExecuteOnDocumentCreatedAsync("if (window === top) window.RF4_SAFE_THEME = true;");
            if (WindowClosed) return;
            var owner = view;
            core.ProcessFailed += async (_, failure) =>
            {
                if (WindowClosed || browserFailed || owner != view || Program.CheckStartup ||
                    failure.ProcessFailedKind is not (CoreWebView2ProcessFailedKind.BrowserProcessExited or
                        CoreWebView2ProcessFailedKind.RenderProcessExited)) return;
                browserFailed = true;
                documentVersion++;
                pulse.Stop();
                await OpenBrowser(recovering: true);
            };
            // A reload can replace the document without replacing the control.
            core.ContentLoading += (_, _) =>
            {
                if (owner != view || BridgeClosed) return;
                documentVersion++;
                openingDocument = true;
            };
            core.WebMessageReceived += (_, message) =>
            {
                if (owner == view && !BridgeClosed) Receive(message);
            };
            browserFailed = false;
            Mark("navigation");
            core.Navigate(Origin + "/index.html");
            if (Program.CheckStartup)
            {
                await CheckStartup();
                Close();
                return;
            }
            pulse.Start();
#if DEBUG
            if (TestMode && !recovering)
                await Smoke();
#endif
        }
        catch (Exception ex)
        {
            if (WindowClosed)
                return;
            if (Program.CheckStartup)
            {
                Environment.ExitCode = 3;
                try
                {
                    File.WriteAllText(Path.Combine(vault.Root, "reports", "startup-error.txt"), ex.ToString());
                }
                catch (IOException) { }
                Close();
                return;
            }
#if DEBUG
            if (TestMode)
            {
                SaveFailure(ex);
                Close();
                return;
            }
#endif
            MessageBox.Show(this, "无法初始化桌面窗口，请检查 Microsoft Edge WebView2 运行时。\n" + ex.Message,
                "RF4 Hub", MessageBoxButtons.OK, MessageBoxIcon.Error);
            Close();
        }
    }
    private bool WindowClosed => terminating || Disposing || IsDisposed;
    private bool BridgeClosed => WindowClosed || browserFailed || view.Disposing || view.IsDisposed;

    // All transitions run on the UI thread. A reload or process exit blocks
    // new work immediately, but the old request and timer may both be awaiting I/O.
    private Task WaitForSession() => !foregroundRequest && !checking ? Task.CompletedTask :
        (sessionIdle ??= new(TaskCreationOptions.RunContinuationsAsynchronously)).Task;

    private void SignalSessionIdle()
    {
        if (foregroundRequest || checking) return;
        sessionIdle?.TrySetResult();
        sessionIdle = null;
    }

    private void Send(object message) => PostJson(JsonSerializer.Serialize(message, Disk.Json));
    private void PostJson(string json)
    {
        if (BridgeClosed) return;
        try
        {
            view.CoreWebView2?.PostWebMessageAsJson(json);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            // WebView2 may shut down between the check and the post. Never retry a possibly delivered message.
            System.Diagnostics.Trace.TraceWarning("WebView2 post failed: {0}", ex.GetType().Name);
        }
    }
    private async Task Pulse()
    {
        if (foregroundRequest || checking || BridgeClosed || openingDocument || reloadRequired)
            return;
        checking = true;
        try
        {
            var store = vault;
            var version = documentVersion;
            bool Stale() => BridgeClosed || version != documentVersion || store != vault || foregroundRequest || reloadRequired;
            var current = await Task.Run(store.Runtime);
            if (Stale()) return;
            var update = await Task.Run(() => store.CaptureDiagnostics(current));
            if (Stale()) return;
            if (store.TakeRestoreWarning()) Send(new { type = "restoreWarning" });
            if (update != null) Send(new { type = "diagnostic", update });
            if (adminWindow is { IsDisposed: false } panel && (current.Panel == null || current.WorldId != panel.WorldId))
                panel.Close();
            // Keep the resource in the client while any of its processes
            // can still need it, including map changes and Hub reconnects.
            if (!current.Busy && vault.State.ResourceWorld != null && DateTime.UtcNow >= nextReturnAttempt)
            {
                operation = new CancellationTokenSource();
                try
                {
                    await Task.Run(vault.ReturnAssets);
                    nextReturnAttempt = default;
                }
                catch (Exception) { nextReturnAttempt = DateTime.UtcNow.AddMinutes(1); }
                finally { operation.Dispose(); operation = null; }
                if (Stale()) return;
            }
            var json = JsonSerializer.Serialize(current);
            if (json == liveJson)
                return;
            liveJson = json;
            var prior = previousLive;
            pulse.Interval = current.Status == "joining" || current.Launching ? 650 : 3200;
            JobEvent? notice = null;
            if (prior?.Launching == true && current.GameSince != prior.GameSince)
                notice = vault.RecordEarlyExit(prior);
            if (current.Status == "game" && !current.Launching && (prior?.Launching == true || prior?.GameSince != current.GameSince))
                vault.RememberGame(current);
            previousLive = current;
            var lastRun = current.WorldId == null ? null : vault.State.World(current.WorldId).LastRun;
            Send(new
            {
                type = "live",
                controls = EnvironmentActions.For(store.State, current),
                current,
                notice,
                lastRun
            });
        }
        catch (Exception) { liveJson = null; }
        finally
        {
            checking = false;
            SignalSessionIdle();
        }
    }
    private string UiText(string zh, string en, string fr, string ru) => UiText(zh, en, fr, ru, en);

    private string UiText(string zh, string en, string fr, string ru, string pt)
    {
        var language = vault.State.Preferences.Language;
        if (string.IsNullOrEmpty(language)) language = System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        return language switch { "en" => en, "fr" => fr, "ru" => ru, "pt" => pt, _ => zh };
    }
    private IReadOnlyList<string> FindGames()
    {
        var roots = new List<string>();
        var fixedDrives = DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady)
            .Select(d => d.Name).ToArray();
        foreach (var drive in fixedDrives)
            foreach (var dir in new[] { @"Games\RussianFishing4", @"Games\rf4game", @"Games\RF4",
                @"RussianFishing4", @"RF4", @"Program Files\Russian Fishing 4", @"Program Files (x86)\Russian Fishing 4" })
                roots.Add(Path.Combine(drive, dir));
        foreach (var (hive, prefix) in new[] {
            (Microsoft.Win32.Registry.CurrentUser, @"Software"),
            (Microsoft.Win32.Registry.LocalMachine, @"Software"),
            (Microsoft.Win32.Registry.LocalMachine, @"Software\WOW6432Node") })
        {
            try
            {
                using var uninstall = hive.OpenSubKey(prefix + @"\Microsoft\Windows\CurrentVersion\Uninstall");
                if (uninstall == null) continue;
                foreach (var id in uninstall.GetSubKeyNames())
                {
                    using var entry = uninstall.OpenSubKey(id);
                    if (entry?.GetValue("DisplayName") is not string title ||
                        !(title.Contains("Russian Fishing", StringComparison.OrdinalIgnoreCase) ||
                          title.Contains("RF4", StringComparison.OrdinalIgnoreCase)) ||
                        entry.GetValue("InstallLocation") is not string location) continue;
                    location = location.Trim('"');
                    if (fixedDrives.Any(d => location.StartsWith(d, StringComparison.OrdinalIgnoreCase)))
                        roots.Add(location);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        }
        return Vault.GameCandidates(roots).Where(p => !Disk.Inside(vault.Root, p)).ToArray();
    }

    private string? Pick(string kind)
    {
        if (kind == "game")
        {
            var candidates = FindGames();
            if (candidates.Count > 0)
            {
                var page = new TaskDialogPage {
                    Caption = "RF4 Hub",
                    Heading = UiText("找到本机游戏，选择要检查的目录", "Choose a game folder to check",
                        "Choisissez le dossier du jeu à vérifier", "Выберите папку игры для проверки",
                        "Escolha a pasta do jogo para verificar"),
                    AllowCancel = true
                };
                var choices = candidates.Select(path => new TaskDialogCommandLinkButton(path)).ToArray();
                foreach (var choice in choices) page.Buttons.Add(choice);
                var browse = new TaskDialogCommandLinkButton(UiText("选择其他目录", "Browse…", "Parcourir…", "Обзор…", "Escolher outra pasta…"));
                page.Buttons.Add(browse);
                page.Buttons.Add(TaskDialogButton.Cancel);
                var selected = TaskDialog.ShowDialog(this, page);
                if (selected != browse)
                {
                    int index = Array.FindIndex(choices, item => item == selected);
                    if (index < 0) return null;
                    var chosen = candidates[index];
                    picks.Add(chosen);
                    return chosen;
                }
            }
            kind = "folder";
        }
        if (kind == "folder")
        {
            using var folder = new FolderBrowserDialog { Description = UiText("选择本地目录","Choose a folder","Choisir un dossier","Выберите папку","Escolher uma pasta"), UseDescriptionForTitle = true };
            if (folder.ShowDialog(this) != DialogResult.OK)
                return null;
            picks.Add(folder.SelectedPath);
            return folder.SelectedPath;
        }
        using var dialog = new OpenFileDialog
        {
            CheckFileExists = true,
            Multiselect = false,
            Filter = kind switch
            {
                "plan" => UiText("RF4 Hub 方案","RF4 Hub preset","Profil RF4 Hub","Профиль RF4 Hub","Perfil do RF4 Hub") + "|*.rf4profile;*.json",
                "manifest" => UiText("Steam 本机清单","Steam manifest","Manifeste Steam","Манифест Steam","Manifesto local do Steam") + "|*.manifest",
                "go" => UiText("Go 工具链","Go","Go","Go","Ferramentas Go") + "|go.exe",
                "mod" => UiText("Mod 包或清单","Mod or manifest","Mod ou manifeste","Мод или манифест","Pacote ou manifesto de MOD") + "|*.zip;mod.json",
                _ => UiText("ZIP 压缩包","ZIP","ZIP","ZIP","Arquivo ZIP") + "|*.zip"
            }
        };
        if (dialog.ShowDialog(this) != DialogResult.OK)
            return null;
        picks.Add(dialog.FileName);
        return dialog.FileName;
    }
    private string Chosen(string path)
    {
        Guard.Require(picks.Contains(path), "请通过本机选择窗口确认路径。");
        return path;
    }
    private bool SaveAs(object data, bool plan, bool theme = false)
    {
        using var dialog = new SaveFileDialog
        {
            Filter = theme ? "RF4 Hub |*.json" : plan ? UiText("RF4 Hub 方案","RF4 Hub preset","Profil RF4 Hub","Профиль RF4 Hub","Perfil do RF4 Hub") + "|*.rf4profile" : UiText("诊断摘要","Diagnostics","Diagnostic","Диагностика","Diagnóstico") + "|*.json",
            FileName = theme ? "theme.json" : plan ? "RF4-Profile.rf4profile" : "RF4-Hub-Report.json",
            AddExtension = true,
            OverwritePrompt = true
        };
        if (dialog.ShowDialog(this) != DialogResult.OK)
            return false;
        Guard.Require(!Disk.Inside(vault.Root, dialog.FileName), "请将导出文件保存在资料库之外。");
        if (theme) Guard.Require(Path.GetExtension(dialog.FileName).Equals(".json", StringComparison.OrdinalIgnoreCase), "请选择 JSON 文件。");
        Disk.Write(dialog.FileName, data);
        return true;
    }
}
