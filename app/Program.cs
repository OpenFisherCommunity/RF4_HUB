using System.Security.Cryptography;
using System.Text;
namespace Rf4Hub;

internal static class Program
{
    internal static readonly System.Diagnostics.Stopwatch Startup = System.Diagnostics.Stopwatch.StartNew();
    internal static bool CanUpdate { get; private set; }
    internal static bool CheckStartup { get; private set; }
    internal static string Profile { get; private set; } = "";
    internal static string Pointer => Path.Combine(Profile, "library.txt");
    internal static string DefaultRoot => Path.Combine(AppContext.BaseDirectory, "Library");
    internal static bool BesideHub(string path) =>
        StringComparer.OrdinalIgnoreCase.Equals(Disk.Canonical(path), Disk.Canonical(DefaultRoot));

    private static void Writable(string folder)
    {
        Disk.NoLinks(folder);
        Directory.CreateDirectory(folder);
        using var probe = new FileStream(Path.Combine(folder, Guid.NewGuid().ToString("N") + ".tmp"),
            FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);
    }
    private static void PrepareTempDirectory()
    {
        // WinForms writes its activation manifest before the first window is created.
        try
        {
            using var probe = new FileStream(Path.Combine(Path.GetTempPath(), Path.GetRandomFileName()),
                FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);
            return;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }

        var folder = Path.Combine(AppContext.BaseDirectory, "Config", "Temp");
        try { Writable(folder); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or HubError)
        {
            folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "RF4 Hub", "Temp");
            Writable(folder);
        }
        Environment.SetEnvironmentVariable("TMP", folder);
        Environment.SetEnvironmentVariable("TEMP", folder);
    }
    // Hub 0.4.4–0.4.6 cannot install a loose DLL. Use the locked SDK payload
    // after choosing a writable profile, before creating the first WebView.
    private static FileStream LoadWebViewRuntime()
    {
        const string name = "WebView2Loader.dll";
        using var source = typeof(Program).Assembly.GetManifestResourceStream(name)
            ?? throw new HubError("缺少内置 WebView2 加载组件，请重新安装 Hub。");
        var digest = SHA256.HashData(source);
        var folder = Path.Combine(Profile, "Runtime", Convert.ToHexStringLower(digest));
        var path = Path.Combine(folder, name);
        Disk.NoLinks(path);
        if (!File.Exists(path) || Disk.Sha(path) != Convert.ToHexStringLower(digest))
        {
            Directory.CreateDirectory(folder);
            var tmp = path + "." + Guard.NewId() + ".tmp";
            try
            {
                source.Position = 0;
                using (var file = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    source.CopyTo(file);
                File.Move(tmp, path, true);
            }
            catch (IOException) when (File.Exists(path)) { /* another instance may have installed it */ }
            finally { File.Delete(tmp); }
        }
        Disk.NoLinks(path);
        var fileLock = File.OpenRead(path);
        try
        {
            Guard.Require(SHA256.HashData(fileLock).AsSpan().SequenceEqual(digest), "内置 WebView2 加载组件校验失败。");
            Microsoft.Web.WebView2.Core.CoreWebView2Environment.SetLoaderDllFolderPath(folder);
            return fileLock;
        }
        catch { fileLock.Dispose(); throw; }
    }

    private static bool Interactive => !CheckStartup && Environment.GetEnvironmentVariable("RF4HUB_UI_CHECK") != "1";
    internal static string UiLanguage(string zh, string en, string fr, string ru, string pt)
    {
        var language = System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        return language switch { "en" => en, "fr" => fr, "ru" => ru, "pt" => pt, _ => zh };
    }
    private static string? ChooseLibrary(string reason)
    {
        using var dialog = new FolderBrowserDialog
        {
            Description = reason + "  " + UiLanguage(
                "选择现有资料库，或选择一个位置新建 RF4 Hub Library。",
                "Select an existing library, or choose a location for a new RF4 Hub Library.",
                "Choisissez une bibliothèque existante, ou un emplacement pour une nouvelle RF4 Hub Library.",
                "Выберите существующую библиотеку или место для новой RF4 Hub Library.",
                "Escolha uma biblioteca existente ou um local para uma nova RF4 Hub Library."),
            UseDescriptionForTitle = true
        };
        if (dialog.ShowDialog() != DialogResult.OK)
            return null;
        return File.Exists(Path.Combine(dialog.SelectedPath, ".hub")) ? dialog.SelectedPath :
            Path.Combine(dialog.SelectedPath, "RF4 Hub Library");
    }
    internal static void SaveLocation(string root)
    {
        var stored = Disk.Inside(AppContext.BaseDirectory, root) ? Path.GetRelativePath(AppContext.BaseDirectory, root) : root;
        string tmp = Pointer + "." + Guid.NewGuid().ToString("N");
        try
        {
            File.WriteAllText(tmp, stored);
            File.Move(tmp, Pointer, true);
        }
        finally { File.Delete(tmp); }
    }
    private static Vault? Open(string? cli)
    {
        string app = AppContext.BaseDirectory;
        Profile = Path.Combine(app, "Config");
        if (cli != null)
        {
            // CLI tests run in a separate profile, including tests of the packed executable.
            var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(cli))))[..16];
            Profile = Path.Combine(Path.GetTempPath(), "RF4Hub-Sessions", key);
            Writable(Profile);
            return new Vault(cli);
        }
        bool readOnly = false;
        try { Writable(Profile); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            readOnly = true;
            var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(app.ToUpperInvariant())))[..16];
            Profile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RF4 Hub", "Instances", key);
            Writable(Profile);
        }
        var legacy = Path.Combine(app, "workspace.txt");
        var locator = File.Exists(Pointer) ? Pointer : File.Exists(legacy) ? legacy : null;
        string? selected = DefaultRoot;
        bool remember = false;
        if (locator != null)
        {
            Disk.NoLinks(locator);
            selected = Path.GetFullPath(File.ReadAllText(locator).Trim(), app);
            if (!File.Exists(Path.Combine(selected, ".hub")))
            {
                if (!Interactive) throw new HubError("原资料库不可用。");
                selected = ChooseLibrary(UiLanguage("原资料库不可用，请重新定位。",
                    "The original library is unavailable. Locate it again.",
                    "La bibliothèque d’origine est indisponible. Indiquez son nouvel emplacement.",
                    "Исходная библиотека недоступна. Укажите её новое расположение.",
                    "A biblioteca original está indisponível. Localize-a de novo."));
                remember = true;
            }
        }
        else if (readOnly)
        {
            if (!Interactive) throw new HubError("程序目录不可写。");
            selected = ChooseLibrary(UiLanguage("程序目录不可写。",
                "The app folder is read-only.",
                "Le dossier de l’application est en lecture seule.",
                "Папка приложения только для чтения.",
                "A pasta do aplicativo é somente leitura."));
            remember = true;
        }
        while (selected != null)
        {
            Vault store;
            try { store = new Vault(selected); }
            catch (Exception ex) when (Interactive && ex is IOException or UnauthorizedAccessException or HubError)
            {
                selected = ChooseLibrary(ex.Message);
                remember = true;
                continue;
            }
            try
            {
                if (remember) SaveLocation(store.Root);
                return store;
            }
            catch { store.Dispose(); throw; }
        }
        return null;
    }
    [STAThread]
    private static void Main(string[] args)
    {
        if (args is ["--backup-extras", ..])
        {
            // One operation only. Never open the web UI, library, updater or launchers elevated.
            Environment.ExitCode = 2;
            if (args is not [_, var root, var token, var mask]) return;
            try { Vault.RunExtraBackup(root, token, mask); Environment.ExitCode = 0; }
            catch (UnauthorizedAccessException) { Environment.ExitCode = 5; }
            catch (IOException e) when ((e.HResult & 0xffff) is 32 or 33) { Environment.ExitCode = 32; }
            catch (Exception) { Environment.ExitCode = 2; }
            return;
        }
        Startup.Start();
        if (args is ["--finish-update" or "--recover-update", ..])
        {
            try { Environment.ExitCode = PortableUpdate.Finish(args); }
            catch { Environment.ExitCode = 2; }
            return;
        }
        bool safeTheme = args is ["--safe-theme", ..];
        if (safeTheme) args = args[1..];
        CheckStartup = args is ["--check-startup"] or ["--check-startup", "--workspace", _];
        if (CheckStartup)
            args = args[1..];
        try
        {
            PrepareTempDirectory();
            ApplicationConfiguration.Initialize();
            string? cli = args.Length == 2 && args[0] == "--workspace" ? args[1] : null;
            CanUpdate = cli==null && Interactive &&
                StringComparer.OrdinalIgnoreCase.Equals(Environment.ProcessPath,Path.Combine(AppContext.BaseDirectory,"RF4Hub.exe")) &&
                !File.Exists(Path.Combine(AppContext.BaseDirectory,"RF4Hub.dll"));
            if (CanUpdate)
            {
                if (PortableUpdate.Active(AppContext.BaseDirectory))
                {
                    MessageBox.Show(UiLanguage("RF4 Hub 正在更新。",
                        "RF4 Hub is updating.",
                        "RF4 Hub est en cours de mise à jour.",
                        "RF4 Hub обновляется.",
                        "O RF4 Hub está sendo atualizado."), "RF4 Hub");
                    return;
                }
                if (HubPackage.Interrupted(AppContext.BaseDirectory) is {} interrupted)
                {
                    PortableUpdate.Start(interrupted,true,safeTheme,recovery:true);
                    return;
                }
                HubPackage.Cleanup(AppContext.BaseDirectory);
            }
            using (var components = typeof(Program).Assembly.GetManifestResourceStream("HubComponents.zip"))
                if (components != null) HubPackage.OpenEmbedded(components);
            using var vault = Open(cli);
            if (vault == null) return;
            using var loader = LoadWebViewRuntime();
            using var window = new HubForm(vault, safeTheme || (Control.ModifierKeys & Keys.Shift) != 0);
            Application.Run(window);
        }
        catch (Exception ex)
        {
            Environment.ExitCode = 2;
            if (CheckStartup || Environment.GetEnvironmentVariable("RF4HUB_UI_CHECK") == "1")
                return;
            MessageBox.Show(UiLanguage("无法打开 RF4 Hub。",
                "Could not open RF4 Hub.",
                "Impossible d’ouvrir RF4 Hub.",
                "Не удалось открыть RF4 Hub.",
                "Não foi possível abrir o RF4 Hub.") + "\n" + ex.Message, "RF4 Hub", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }
}
