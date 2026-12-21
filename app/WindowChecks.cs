#if DEBUG
using Microsoft.Web.WebView2.Core;
using System.Text.Json;
namespace Rf4Hub;

internal sealed partial class HubForm
{
    private static bool TestMode => Environment.GetEnvironmentVariable("RF4HUB_UI_CHECK") == "1";
    private string CaptureFolder => Path.Combine(vault.Root, "reports", "ui");
    private void SaveFailure(Exception e)
    {
        Directory.CreateDirectory(CaptureFolder);
        File.WriteAllText(Path.Combine(CaptureFolder, "failed.txt"), e.ToString());
        Environment.ExitCode = 10;
    }
    private async Task Smoke()
    {
        Directory.CreateDirectory(CaptureFolder);
        File.Delete(Path.Combine(CaptureFolder, "failed.txt"));
        File.Delete(Path.Combine(CaptureFolder, "success.txt"));
        var core = view.CoreWebView2;
        async Task<string> Js(string expr) => await core.ExecuteScriptAsync(expr);
        async Task Until(string expr)
        {
            for (var i = 0; i < 110; i++)
            {
                if (await Js("!!(" + expr + ")") == "true")
                    return;
                await Task.Delay(100);
            }
            throw new Exception(expr + ": " + await Js("document.body.innerText.slice(0,500)"));
        }
        var log = new List<string>();
        using (var source = new Bitmap(800, 400))
        using (var data = new MemoryStream())
        {
            using (var g = Graphics.FromImage(source))
            {
                g.Clear(Color.Blue);
                g.FillRectangle(Brushes.Red, 200, 0, 400, 400);
            }
            source.Save(data, System.Drawing.Imaging.ImageFormat.Png);
            data.Position = 0;
            using var cropped = new MemoryStream(NormalizePortrait(data));
            using var resultImage = new Bitmap(cropped);
            if (resultImage.Size != new Size(256, 256) || resultImage.GetPixel(10, 10).R != 255)
                throw new Exception("Portrait crop failed");
            log.Add("Portrait PNG center crop passed");
        }
        async Task Capture(string name)
        {
            await Task.Delay(110);
            await using var output = File.Create(Path.Combine(CaptureFolder, name + ".png"));
            await core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, output);
            log.Add(name + " " + await Js("JSON.stringify([innerWidth,innerHeight,document.documentElement.scrollWidth,document.querySelectorAll('button:not([aria-label])').length])"));
            if (await Js("document.documentElement.scrollWidth>innerWidth+2") == "true")
                throw new Exception("Overflow: " + name);
        }
        async Task Click(string action, string value = "")
        {
            var suffix = value == "" ? "" : "[data-value=\"" + value + "\"]";
            string find = $"document.querySelector('button[data-action=\"{action}\"]{suffix}')";
            await Until(find);
            await Js(find + ".click()");
            await Task.Delay(65);
        }
        await Until("document.querySelector('#main header')");
        await Capture("home");
        if (vault.State.Bases.Count == 0 && vault.State.Worlds.Count == 0)
        {
            foreach (var (lang, title) in new[] { ("en","Home"), ("fr","Accueil"), ("ru","Главная"), ("pt","Início"), ("zh","首页") })
            {
                await Js($"$('language').value='{lang}';$('language').dispatchEvent(new Event('change',{{ bubbles:true }}))");
                await Until($"!savingPreferences && language()==='{lang}' && main.querySelector('h2').textContent==='{title}'");
                if (vault.State.Preferences.Language != lang) throw new Exception("Language not saved: " + lang);
                await Capture("language-" + lang);
            }
            using var fixture = new StreamReader(typeof(HubForm).Assembly.GetManifestResourceStream("GuidedSetup.js")!);
            await Js("window.guidedResult=null;window.captureServiceCheck=true;" + await fixture.ReadToEndAsync() +
                ".then(x=>window.guidedResult=x, e=>window.guidedResult=String(e))");
            await Until("window.serviceCheckReady || window.guidedResult !== null");
            if (await Js("!!window.serviceCheckReady") == "true")
            {
                await Capture("room-services");
                await Js("window.continueServiceCheck()");
            }
            await Until("window.guidedResult !== null");
            var result = await Js("window.guidedResult");
            if (result != "\"ok\"")
                throw new Exception("Guided setup checks failed: " + result);
            log.Add("Guided setup passed");
            await Click("nav", "prefs");
            var originalTheme = vault.State.Preferences.Theme;
            foreach (var key in new[] { "blossom", "bay", "cabin", "lake", "pine", "dusk", "morning", originalTheme })
            {
                await Click("palette", key);
                await Until($"!savingPreferences && db.preferences.theme==='{key}' && document.body.classList.contains('{key}')");
                if (key == "morning") await Capture("daylight");
                if (vault.State.Preferences.Theme != key)
                    throw new Exception("Theme persistence: " + key);
            }
            await Until("!document.querySelector('[data-action=layout]')");
            await Until("""
                !main.querySelector('.themeGrid').closest('section').querySelector('[data-action=importTheme]') &&
                main.querySelector('.freeGrid').closest('section').querySelector('[data-action=importTheme][data-value=bundle]') &&
                main.querySelector('[data-action=importTheme][data-value=json]')
                """);
            await Click("studioNew");
            await Until("!!$('themeName') && main.inert && !$('themeNav') && !workshop.querySelector('[draggable=true]')");
            await Js("$('themeStyle').value='paper';$('themeStyle').dispatchEvent(new Event('change',{bubbles:true}))");
            await Until("document.body.classList.contains('style-paper')");
            await Capture("workshop");
            await Js("actions.studioNode('mods')");
            await Until("ui.page==='mods' && $('themePage').value==='mods'");
            await Capture("studio-mods");
            foreach (var node in new[] { "config", "chooser", "detail", "review" })
            {
                await Js($"actions.studioNode('{node}')");
                await Until("main.inert && !dlg.open && !!main.querySelector('.configLayout,.sampleDialog') && !workshop.querySelector('select[id^=flow-]')");
                await Capture("studio-" + node);
            }
            await Click("studioCancel");
            await Until("!main.inert && document.body.classList.contains('nav-side')");
            if (vault.State.Preferences.LocalTheme != "") throw new Exception("Preview persisted before save");
            await Click("studioNew");
            await Js("$('themeBase').value='cabin';$('themeBase').dispatchEvent(new Event('change',{bubbles:true}));actions.studioNode('mods');$('themeName').value='My local theme'");
            await Click("studioSave");
            await Until("!main.inert && !!selectedDesign() && !!document.querySelector('.designRow')");
            await Until("document.querySelector('.designPick[aria-pressed=true]')");
            await Capture("local-design");
            vault.Reload();
            if (vault.State.Preferences.LocalThemes?.Single().GetProperty("name").GetString() != "My local theme")
                throw new Exception("Local theme missing from disk");
            await Js("window.reopened=false;reload().then(()=>{draw(); window.reopened=true})");
            await Until("window.reopened && selectedDesign()?.source.extends==='cabin' && selectedDesign()?.theme.name === 'My local theme'");
            await Click("palette", "morning");
            await Until("!selectedDesign()");
            await Click("useDesign");
            await Until("selectedDesign()?.theme.name === 'My local theme'");
            await Click("removeTheme");
            await Click("accept");
            await Until("!dlg.open && localDesigns().length === 0 && !selectedDesign()");
            await Click("palette", "morning");
            await Until("!savingPreferences && freeCatalog().size === 10");
            await Until("main.querySelectorAll('.freeQuick').length === 3 && main.querySelectorAll('.themeCard').length === 7");
            await Click("openFreeLibrary");
            await Until("main.querySelectorAll('.freeCard').length === 10 && !main.querySelector('.themeCard')");
            await Click("starFree", "lake-express");
            await Until("!savingPreferences && db.preferences.freeFavorites?.includes('lake-express')");
            await Click("freeFilter", "favorites");
            await Until("main.querySelectorAll('.freeCard').length === 1 && main.querySelector('.freePoster').dataset.value === 'lake-express'");
            await Click("previewFree", "lake-express");
            await Until("studio?.free && !workshop.querySelector('[data-action=compareTheme]')");
            await Click("studioCancel");
            await Click("freeView");
            await Until("!savingPreferences && main.querySelector('.asList')");
            await Js("window.shelfReady=false; reload().then(()=>{draw();window.shelfReady=true})");
            await Until("window.shelfReady && db.preferences.freeList && db.preferences.freeFavorites.includes('lake-express')");
            await Click("freeFilter", "all");
            await Click("freeView");
            await Until("!savingPreferences && !main.querySelector('.asList')");
            await Capture("free-library");
            await Click("previewFree", "neon-tide");
            await Js("actions.studioNode('chooser')");
            await Click("compareTheme", "1");
            await Until("studio?.route === 'chooser' && appearancePreview.source.id === 'lantern-festival' && !db.preferences.freeTheme");
            await Click("compareTheme", "-1");
            await Until("$('themePage').value === 'chooser' && appearancePreview.source.id === 'neon-tide'");
            await Click("studioCancel");
            await Until("!studio && ui.tab === 'free-library' && document.activeElement.dataset.value === 'neon-tide'");
            foreach (var id in new[] { "neon-tide", "lantern-festival", "lake-express", "mist-scroll", "summer-cove", "pixel-pier", "wild-north", "moonwake", "clear-sail", "contour" })
            {
                await Click("previewFree", id);
                await Until("studio?.free && appearancePreview.api===4 && ThemeHost.ready && ThemeHost.rendered==='home' && document.querySelector('#appLayer iframe')?.sandbox.value==='allow-scripts'");
                await Capture(id);
                await Until("!workshop.querySelector('[data-option],[draggable=true],#themeNav') && !workshop.querySelector('[data-action=saveFree]').disabled");
                foreach (var page in new[] { "mods", "worlds", "library", "config", "chooser", "detail", "review", "history", "world", "saves", "transfer", "servers", "framework", "external", "space", "storage", "appearance", "help", "gallery", "overview", "editor", "archive", "diagnose" })
                {
                    await Js($"actions.studioNode('{page}')");
                    await Until($"$('themePage').value === '{page}' && ThemeHost.ready && ThemeHost.rendered === '{page}'");
                }
                await Click("saveFree");
                await Until($"!studio && !savingPreferences && activeFree()?.source.id === '{id}' && ThemeHost.ready && !!$('guestAccess')");
                if (vault.State.Preferences.FreeTheme != id) throw new Exception("Free theme persistence");
                if (id == "neon-tide")
                {
                    await Js("window.RF4_SAFE_THEME=true;draw()");
                    await Until("!selectedDesign() && !themeCollection().active && !$('appLayer') && main.offsetHeight > 0 && db.preferences.freeTheme==='neon-tide'");
                    await Js("window.RF4_SAFE_THEME=false;draw()");
                    await Until("ThemeHost.ready && !!$('guestAccess')");
                    await Js("ThemeHost.navigate('mods')");
                    await Until("ThemeHost.rendered==='mods'");
                    await Js("$('guestAccess').querySelector('[aria-controls]').click()");
                    await Until("!$('guestThemes').hidden && $('guestThemes').querySelectorAll('[data-action=palette]').length===palettes().length");
                    await Js("""$('guestThemes').querySelector('[data-value="bay"]').click()""");
                    await Until("!savingPreferences && !$('guestAccess') && !selectedDesign() && ui.page==='mods' && main.offsetHeight>0");
                    if (vault.State.Preferences.FreeTheme != "" || vault.State.Preferences.Theme != "bay")
                        throw new Exception("Built-in theme not saved");
                    await Js("go('prefs','','free-library');actions.useFree('neon-tide')");
                    await Until("!savingPreferences && ThemeHost.ready && !!$('guestAccess')");
                }
                await Js("""
                    (() => {
                        const files = structuredClone(activeFree().files)
                        const meta = JSON.parse(files['theme.json'])
                        meta.id = 'independent-test'
                        meta.author = 'QA'
                        files['theme.json'] = JSON.stringify(meta)
                        previewBundle(files, true)
                    })()
                    """);
                await Until("studio?.importing && appearancePreview.author === 'QA' && ThemeHost.ready && !workshop.querySelector('[data-action=saveFree]').disabled");
                await Click("saveFree");
                await Until("!studio && activeFree()?.source.id === 'independent-test' && ThemeHost.ready");
                if (vault.State.Preferences.FreeThemes?.Single(x => x.Id == "independent-test").Files?.Keys.Any(k => k is "assets/cover.svg" or "assets/cover.webp") != true)
                    throw new Exception("Imported theme data missing");
                await Click("removeFree", "independent-test");
                await Click("accept");
                await Until("!dlg.open && !activeFree() && freeCatalog().size === 10");
                await Click("palette", "morning");
                await Until("!savingPreferences && !selectedDesign()");
            }
            // A third-party app, built without the example library. Draw nothing
            // unless the platform actually isolates it and rejects preview mutations.
            await Js("""
                window.fixture = code => previewBundle({
                  'theme.json':JSON.stringify({id:'fixture',api:4,name:'QA',version:'1.0.0',author:'QA'}),
                  'index.html':'<main></main>', 'theme.js':code
                },true)
                fixture(`
                  ;(async()=>{
                    const state=hub.getState()
                    const isolated=fn=>{try{fn();return false}catch{return true}}
                    if(!isolated(()=>parent.document) || !isolated(()=>localStorage.length) ||
                       window.open || window.RTCPeerConnection || !state.preview ||
                       !Object.isFrozen(state.worlds[0]) || 'root' in state || 'db' in state) return
                    const response=await hub.environment.start(state.selected)
                    if(!response.accepted) document.querySelector('main').textContent='OK'
                  })()
                `)
                """);
            await Until("ThemeHost.ready && ThemeHost.rendered==='home'");
            await Js("actions.studioNode('mods')");
            await Until("!$('appLayer') && main.offsetHeight>0 && ui.page==='mods'");
            await Click("studioCancel");
            await Js("""fixture('throw Error("theme failure")')""");
            await Until("studio?.importing && !$('appLayer') && workshop.querySelector('[role=alert]') && workshop.querySelector('[data-action=saveFree]').disabled");
            await Click("studioCancel");
            await Until("!activeFree() && !studio && !document.body.classList.contains('guestActive')");
            await Click("backFreeLibrary");
            await Until("main.querySelectorAll('.freeQuick').length === 3 && main.querySelector('.freeQuick').dataset.value === 'lake-express'");
            await Click("prefsTab", "storage");
            await Until("document.querySelector('#keep')");
            await Click("prefsTab", "help");
            await Capture("help");
        }
        await AdminWindow.CheckIsolation(this);
        await Js("window.addEventListener('error',e=>window.lastScriptError=e.message);true");
        foreach (var page in new[] { "worlds", "mods", "saves", "library", "history", "prefs" })
        {
            await Click("nav", page);
            await Capture(page);
            if (page=="mods" && vault.BundledMods().Count>0 && vault.State.Packages.Count==0)
                await Until("document.querySelectorAll('#modList button[data-action=reserveSample]').length===4 && document.querySelector('#modList [data-action=reserveSample][data-value=\"community.rf4hub.local-portrait\"]')");
        }
        await Click("nav", "library");
        foreach (var key in new[] { "servers", "framework", "external", "space" })
        {
            await Click("lib", key);
            if (key == "space")
                await Until("!job && !!spaceSnapshot");
            if (key == "framework" && vault.State.Packages.Count == 0)
            {
                // A new library must not offer a download of a retired bootstrap preview.
                // Populate the view only, without a GitHub request or a real installation.
                await Until("document.querySelector('[data-action=refreshBuilds]') && !document.querySelector('[data-action=prepareRevision]')");
                await Js("""
                    window.oldOfcmView = model.ofcm
                    const sample = model.ofcm.builds.find(x => x.release)
                    model.ofcm = {...model.ofcm, needsCatalog:false, builds:[{
                      ...sample, release:{...sample.release,server:{bytes:3456789}},clientAvailable:true,serverAvailable:true
                    }]}
                    draw()
                    """);
                await Until("!!document.querySelector('[data-action=prepareRevision][data-value=server]') && !main.innerText.includes('首次构建需要几分钟')");
                foreach (var side in new[] { "client", "server" })
                {
                    await Click("prepareRevision",side);
                    await Until("dlg.open && dlg.querySelector('[data-action=startRevision]')");
                    await Click("close");
                }
                await Capture("lib-prebuilt");
                await Js("model.ofcm = window.oldOfcmView; delete window.oldOfcmView; draw()");
            }
            await Capture("lib-" + key);
        }
        await Click("measure");
        await Until("!job && dlg.open && dlg.innerText.includes('移除全部闲置项可释放')");
        await Capture("space-result");
        await Click("close");
        await Click("lib", "base");
        await Click("nav", "home");
        await Click("welcome");
        await Capture("welcome");
        await Click("close");
        if (vault.State.Worlds.Count > 0)
        {
            await Click("nav", "worlds");
            await Click("world");
            foreach (var key in new[] { "overview", "config", "save", "diagnose" })
            {
                await Click("worldTab", key);
                await Capture("detail-" + key);
            }
            await Click("nav", "worlds");
            await Click("new");
            await Capture("create");
            var pair = vault.Builds().FirstOrDefault(r => r.Release != null &&
                vault.State.Packages.Any(p => p.Kind == "enhanced" && p.Source == r.Commit) &&
                vault.State.Packages.Any(p => p.Kind == "framework" && p.Source == r.Commit));
            if (pair != null && Environment.GetEnvironmentVariable("RF4HUB_CHECK_COMMIT") != "1")
            {
                await Click("switchEdition","client");
                await Click("switchEdition","server");
                await Until("!!$('pairedBuild')");
                await Js($"$('pairedBuild').value='{pair.Commit}';$('pairedBuild').dispatchEvent(new Event('change'))");
                await Until($"$('pairedBuild')?.value==='{pair.Commit}'");
                await Capture("create-paired");
            }
            await Click("previewDraft");
            await Until("document.querySelector('[data-action=commitDraft]')");
            await Capture("preview");
            if (Environment.GetEnvironmentVariable("RF4HUB_CHECK_COMMIT") == "1" &&
                Path.GetFileName(vault.Root).StartsWith("hub-check-", StringComparison.Ordinal))
            {
                int initial = vault.State.Worlds.Count;
                await Click("commitDraft");
                await Until($"!job&&ui.page==='world'&&db.worlds.length==={initial + 1}");
                await Capture("after-create");
                await Click("worldTab", "config");
                await Click("config");
                await Js("$('level').value='debug'");
                await Click("previewDraft");
                await Click("commitDraft");
                await Until("!job&&world().setup.logLevel==='debug'");
                await Click("worldTab", "diagnose");
                await Click("undoAsk");
                await Click("accept");
                await Until("!job&&world().setup.logLevel==='info'");
                await Capture("after-undo");
                var client = vault.State.Worlds.First(w => w.Setup.HasClient && w.Setup.Mods.Count > 0);
                await Click("nav", "worlds");
                await Click("world", client.Id);
                await Click("worldTab", "config");
                await Click("toggle");
                await Click("commitDraft");
                await Until("!job&&world().setup.mods.some(x=>!x.enabled)");
                await Click("worldTab", "config");
                await Click("toggle");
                await Click("commitDraft");
                await Until("!job&&world().setup.mods.every(x=>x.enabled)");
                await Capture("after-mod-switch");
            }
            else
                await Click("close");
            await Click("nav", "mods");
            if (await Js("!!document.querySelector('[data-action=modInfo]')") == "true")
            {
                await Click("modInfo");
                await Capture("modInfo");
                await Click("close");
            }
            await Click("modTab", "community");
            await Capture("community");
            await Click("nav", "worlds");
            if (vault.State.Worlds.Count > 1)
            {
                await Click("compare");
                await Capture("compare");
                await Click("close");
            }
        }
        foreach (var width in new[] { LogicalToDeviceUnits(1320), 1280, 852, 710 })
        {
            ClientSize = new Size(width, width > 1280 ? LogicalToDeviceUnits(810) : width == 1280 ? 720 : 590);
            foreach (var page in new[] { "home", "library", "worlds", "mods", "saves", "prefs" })
            {
                await Click("nav", page);
                await Capture(page + width);
            }
        }
        if (await Js("window.lastScriptError||null") != "null")
            throw new Exception(await Js("window.lastScriptError"));
        File.WriteAllLines(Path.Combine(CaptureFolder, "success.txt"), log);
        Close();
    }
}

internal sealed partial class AdminWindow
{
    private bool fixture;
    internal static async Task CheckIsolation(Form owner)
    {
        const string status = "https://127.0.0.1/ofcm/v1/admin/status";
        if (!ModRequest("https://127.0.0.1/ofcm/admin", true) || !ModRequest(status) ||
            ModRequest(status, true) || ModRequest("https://127.0.0.1/ofcm/v1/server/status") ||
            ModRequest("http://127.0.0.1/ofcm/admin") || ModRequest("https://127.0.0.1:9500/ofcm/admin") ||
            ModRequest("https://example.org/ofcm/admin"))
            throw new Exception("Unexpected scope for MOD admin");
        var demo = new World(Guid.NewGuid().ToString("N"), "Preview", 0, new("", "", "", "", "", []), "");
        await CheckAdminFixture(owner, demo, null);
        await CheckAdminFixture(owner, demo, new string('A',64));
    }

    private static async Task CheckAdminFixture(Form owner, World demo, string? pin)
    {
        using var form = new AdminWindow(demo, pin:pin)
        {
            fixture = true,
            StartPosition = FormStartPosition.Manual,
            Location = new Point(-5000, 0),
            ShowInTaskbar = false
        };
        form.Show(owner);
        for (int i = 0; i < 100; i++)
        {
            await Task.Delay(100);
            if (form.browser.CoreWebView2 is not { } web ||
                !(form.IsMod ? ModRequest(web.Source,true) : LocalPage(web.Source)))
                continue;
            if (await web.ExecuteScriptAsync("document.querySelector('#draft')?.value==='unchanged'") != "true")
                continue;
            if (web.Settings.IsWebMessageEnabled || web.Settings.AreHostObjectsAllowed || !web.Profile.IsInPrivateModeEnabled)
                throw new Exception("Unexpected admin privileges");
            if (await web.ExecuteScriptAsync("!!document.getElementById('rf4-hub-skin')") != "false")
                throw new Exception("Unexpected custom admin theme");
            return;
        }
        throw new Exception("Admin preview failed: " + form.status.Text);
    }
}
#endif
