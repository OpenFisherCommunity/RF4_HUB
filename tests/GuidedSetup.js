// Only the read-only dependency query uses the bridge; all saves remain simulated.
;(async () => {
  const original = { post, model, ofcm:model.ofcm, controls: model.controls, db, live, draft, diagnostics: model.diagnostics, ui: { ...ui } }
  const expect = (ok, label) => {
    if (!ok) throw Error(label)
  }
  try {
    const paths = ['Assembly-CSharp.dll', 'Il2Cppmscorlib.dll', 'UnityEngine.CoreModule.dll']
      .map(file => 'BepInEx/interop/' + file).join(', ')
    for (const language of ['en', 'fr', 'ru']) {
      db = { ...original.db, preferences: { ...original.db.preferences, language } }
      const message = nativeText('该 OFCM 包需要本地互操作组件。请补齐 ' + paths + ' 后选择完整的客户端目录。')
      expect(message.includes(paths) && !/[一-龥]/.test(message), 'Localized interop warning ' + language)
    }
    db = original.db
    const version = '4.0.25034'
    const steam = { id: 'steam', healthy: true, version, channel: 'steam-win64' }
    const game = { ...steam, id: 'local', channel: 'standalone-win64', proof: 'package' }
    live = { busy: false }
    db = { ...db, worlds: [], backups: [], packages: [], bases: [steam] }
    actions.guide()
    expect(main.querySelector('[data-action=joinLan]') && !main.querySelector('[data-action=confirmHost]'), 'Guest can join without a world')
    actions.joinLan()
    expect(dlg.open && $('lanInvite') && dlg.querySelector('[data-action=openGuest]'), 'Invitation form opens without starting services')
    dlg.close()
    expect($('hubStatus') && main.querySelector('[data-action=autoHub]').getAttribute('aria-checked') === 'false', 'Update checks opt in')
    const initialPrefs = db.preferences
    const initialPost = post
    try {
      const calls = []
      post = async (action,args) => { calls.push(action); return null }
      db.preferences = { ...initialPrefs, checkUpdates:true, installUpdates:true }
      await actions.localResourcesOnly()
      await checkHub(true)
      await actions.autoInstall()
      expect(db.preferences.localResourcesOnly && !db.preferences.checkUpdates && !db.preferences.installUpdates &&
        main.querySelector('[data-action=checkHub]').disabled && calls.join(',') === 'settings',
        'Local-only preference stops manual and automatic Hub lookups')
      await actions.localResourcesOnly()
      expect(!db.preferences.checkUpdates && !db.preferences.installUpdates, 'Leaving local mode does not opt into updates')
    } finally { db.preferences = initialPrefs; post = initialPost }
    try {
      hubRelease = {status:'available',latest:'0.4.10'}
      refreshUpdateStatus()
      expect(!$('hubBadge').hidden && $('hubStatus').textContent.includes('0.4.10'), 'Notify for portable release')
      expect(main.querySelector('[data-action=autoInstall]').getAttribute('aria-checked')==='false' &&
        main.querySelector('[data-action=installHub]') && main.querySelector('[data-action=localUpdate]'),'Update choices')
      actions.installHub()
      expect(dlg.open && dlg.textContent.includes('0.4.10') && dlg.querySelector('[data-action=accept]'),'Review before installation')
      dlg.close()
      hubRelease = {status:'unavailable'}
      refreshUpdateStatus()
      expect(!main.querySelector('[data-action=installHub]') && $('hubBadge').hidden && $('hubStatus').textContent.includes('GitHub'), 'Private release remains unknown')
    } finally { hubRelease = null }
    go('home', '')
    expect(main.querySelector('.hero .hot').dataset.action === 'scan', 'Legacy records need a rescan')
    expect(main.querySelector('.hero [data-action=confirmHost]') && main.querySelector('.hero [data-action=joinLan]') &&
      main.querySelector('.hero [data-action=switchRoot][data-value=existing]'), 'Guest and old library on empty home')
    const scan = {
      version,
      verdict: 'package',
      directory: 'X:/Game',
      checks: [],
      extras: [],
      bytes: 5000,
      linkableBytes: 4000,
      build: 'qa',
    }
    scanResult(scan)
    expect($('linked').checked && !$('managed').checked, 'Prefer eligible links')
    $('managed').click()
    expect(!$('linked').checked, 'Allow switching to managed copy')
    scanResult({ ...scan, linkableBytes: 0, linkReason: 'NTFS' })
    expect(
      $('linked').disabled && $('managed').checked && dlg.textContent.includes('NTFS'),
      'Explain disabled links'
    )
    dlg.close()
    const beforeQuick = { model, db, live, post }
    try {
      db = { ...db, bases: [], worlds: [], backups: [], packages: [] }
      model = { ...model, db, current: live, controls: {}, entry: { ...model.entry, canStartFresh:true, loginReady:true } }
      go('home', '')
      expect(main.querySelector('.hero .hot')?.dataset.action === 'quickPick', 'Empty home opens the native picker directly')
      const plan = { token:'review', version, loginReady:true, scan, privateBytes:1000, serviceBytes:2000,
        server:{ kind:'cache', tag:'v1', local:true, bytes:47358 } }
      showFirstPlay({ ...plan, loginReady:false })
      expect(dlg.textContent.includes('join.exe') && dlg.querySelector('[data-action=quickRetry]') &&
        !dlg.querySelector('[data-action=quickStart],[data-action=quickOnline],#linked'), 'Login is required before expensive preparation')
      showFirstPlay({ ...plan, server:{...plan.server,kind:'partial',local:false,received:20} })
      expect(dlg.querySelector('[data-action=quickOnline]') && dlg.querySelector('[data-action=quickZip]') &&
        !dlg.querySelector('[data-action=quickStart]') && dlg.textContent.includes('GitHub'), 'Missing package offers explicit network or local file')
      showFirstPlay({ ...plan, server:{...plan.server, kind:'invalid',local:false} })
      expect(!dlg.querySelector('[data-action=quickOnline],[data-action=quickStart]') &&
        dlg.querySelector('[data-action=quickZip]'), 'A damaged package cannot fall through to online play')
      const calls = []
      post = async (action, args) => {
        if (action === 'state') return model
        calls.push(action)
        if (action === 'pick') return scan.directory
        if (action === 'scan' && args.quick && args.path === scan.directory) return scan
        if (action === 'firstPlayPlan') return { ...plan }
        if (action === 'firstPlay' && args.token === plan.token && !args.network && !args.linked) {
          const solo = { id:'solo', name:args.name, setup:{baseId:'local',serverId:'stock',mods:[]}, cover:3, created:'2026-01-01' }
          db.bases.push(game)
          db.packages.push({id:'stock',kind:'server',gameVersion:version,version:'v1'})
          db.worlds.push(solo)
          model.controls.solo = { status:'idle', primary:'start' }
          return solo
        }
        if (action === 'start' && args.id === 'solo') return { status:'joining' }
        throw Error('Unexpected quick start command ' + action)
      }
      await actions.quickPick()
      expect(dlg.querySelector('[data-action=quickStart]') && !dlg.querySelector('#envName') &&
        $('linked').checked && dlg.textContent.includes('0 B') && dlg.textContent.includes(scan.directory), 'First confirmation includes folder, storage and transfer')
      $('managed').click()
      await Promise.all([actions.quickStart(),actions.quickStart()])
      expect(calls.join(',') === 'pick,scan,firstPlayPlan,firstPlay,start' && db.worlds.length === 1 &&
        db.worlds[0].name === '我的单机' && !job, 'Two actions prepare and start exactly one local game')
    } finally {
      model = beforeQuick.model
      db = beforeQuick.db
      live = beforeQuick.live
      post = beforeQuick.post
      ui.pick = ui.quick = null
      go('home', '')
    }
    db.bases.push(game)
    const stock = { id: 'stock', gameVersion: version, kind: 'server', version: model.ofcm.stock }
    const mod = {
      id: 'sample',
      name: 'Sample',
      gameVersion: '*',
      client: true,
      server: true,
      apiVersion: model.ofcm.api,
      dependencies: [],
      version: '1',
    }
    db.packages = [
      { ...stock, id: 'other', gameVersion: 'other', version: 'v9' },
      { ...stock, kind: 'enhanced', id: 'enhanced' },
      stock,
      { ...stock, kind: 'framework', version: model.ofcm.api, id: 'loader' },
      { id: 'sample', kind: 'mod', mod },
    ]
    model.ofcm = {...model.ofcm,compatibleBuilds:['enhanced']}
    const installed = db.packages
    const localRows = installRows([{key:'@stock:v0.1.13', bytes:0, action:'从缓存安装', label:'stock', stock:{local:true}}])
    expect(localRows.includes('下载 0 B') && !localRows.includes('draftServer'), 'Verified local service shows zero download')
    const partialRows = installRows([{key:'@stock:v0.1.13', bytes:100, action:'尝试续传', label:'stock', stock:{local:false,received:23}}])
    expect(partialRows.includes('draftServer') && !partialRows.includes('下载 0 B'), 'Incomplete service offers local import')
    expect(!installRows([{key:'@enhanced',bytes:0,label:'source',buildOnline:true}]).includes('下载 0 B'),
      'Online build never advertises zero transfer')
    db.community = [{id:'demo.remote',name:'Remote',version:'1.0',repo:'https://github.com/example/mod',
      sides:['client'],apiVersion:model.ofcm.api,author:'Example',description:'Example'}]
    renderPreview({}, {missingMod:'demo.remote'})
    expect(dlg.querySelector('[data-action=importListing]') && dlg.querySelector('[data-action=findAssets]') &&
      !dlg.querySelector('[data-action=commitDraft]'), 'Missing manifest offers local or explicit online lookup')
    dlg.close()
    db.community = []
    db.packages = []
    const previewTag = 'preview-20261218T103000Z-abcdef0'
    db.releases = [{ gameVersion: version, tag: previewTag, bytes: 100 }]
    db.packages = [{ gameVersion: version, kind: 'server', id: 'testpreview', version: previewTag }]
    expect(!matchingRelease(version) && !suggest(game).serverId, 'Preview-only catalog never defaults to a test build')
    db.releases.push({ gameVersion: version, tag: model.ofcm.stock, bytes: 100 })
    expect(matchingRelease(version).tag === model.ofcm.stock && suggest(game).serverId === '@stock:' + model.ofcm.stock,
      'Stable offer beats an installed preview')
    expect(serverPage().includes('refreshPreview') && serverPage().includes('fromServer'), 'Preview is available by explicit action')
    db.packages = []
    db.releases = [{ gameVersion: version, tag: model.ofcm.stock, bytes: 100 }]
    actions.new()
    $('envName').value = 'Deferred'
    await actions.switchEdition('client')
    await actions.switchEdition('server')
    expect(
      mode(draft.setup) === 3 && db.packages.length === 0 && $('envName').value === 'Deferred',
      'Pure draft, deferred components'
    )
    const release = model.ofcm.builds.find(x => x.release && !x.release.archived)
    expect($('pairedBuild')?.value === 'latest' && release, 'Offer a paired release')
    $('pairedBuild').value = release.commit
    $('pairedBuild').dispatchEvent(new Event('change'))
    actions.linkVersions('split')
    expect($('clientBuild').value === release.commit && $('serverBuild').value === release.commit, 'Split preserves both selections')
    $('clientBuild').value = 'latest'
    $('clientBuild').dispatchEvent(new Event('change'))
    expect(draft.setup.clientRevision === 'latest' && draft.setup.serverRevision === release.commit, 'Separate draft revisions')
    actions.linkVersions('link')
    expect($('pairedBuild').value === release.commit && $('envName').value === 'Deferred', 'Rejoin using selected server')
    await actions.switchEdition('server')
    await actions.switchEdition('client')
    expect(
      draft.setup.serverId === '@stock:' + model.ofcm.stock && mode(draft.setup) === 0,
      'Return to deferred stock'
    )
    db.packages = [...installed, { ...stock, id:'legacy', version:'v0.1.10' }]
    const old = { ...suggest(), serverId:'legacy', mods:[{packageId:'sample',enabled:true}] }
    expect(matchMods(old).issues.length && old.serverId === 'legacy', 'MOD selection must not change server version')
    db.packages = installed
    const pair = model.ofcm.builds[0]
    const chosen = {...suggest(), frameworkId:'loader',serverId:'enhanced'}
    expect(changeEdition(chosen,'client',false) && changeEdition(chosen,'server',false),'Deactivate both sides')
    model.ofcm.builds = [{...pair,commit:'e'.repeat(40)},pair]
    expect(changeEdition(chosen,'client',true) && chosen.frameworkId==='loader' &&
      changeEdition(chosen,'server',true) && chosen.serverId==='enhanced','Remember selected pair after catalog update')
    model.ofcm.builds = original.ofcm.builds
    const setup = suggest()
    expect(
      setup.serverId === stock.id && setup.baseId === game.id,
      'Match the game before choosing a service'
    )
    db.backups = [{ setup, name: 'Backup', id: '1', created: '2026-01-01' }]
    draw()
    expect(main.querySelector('.hero [data-action=allSaves]'), 'Restore must be discoverable without worlds')
    actions.new()
    $('envName').value = 'Example'
    actions.draftMods()
    $('choiceSearch').value = 'Samp'
    $('choiceSearch').dispatchEvent(new Event('input'))
    actions.choiceInfo('sample')
    expect(dlg.dataset.scene === 'detail', 'Open MOD details')
    actions.choiceToggle()
    actions.chooserTab('community')
    actions.chooserTab('local')
    expect($('choiceSearch').value === 'Samp' && $('chooseMod0').checked, 'Preserve picker filter and selection')
    actions.useMatch()
    expect(mode(draft.setup) === 3 && $('envName').value === 'Example', 'Dual Mod and draft name')
    await actions.switchEdition('server')
    expect(dlg.textContent.includes('同时停用 1 个 MOD'), 'Disabling a side needs consent')
    actions.stopAffected()
    expect(mode(draft.setup) === 1 && !draft.setup.mods[0].enabled, 'Keep the other loader and disabled slot')
    await actions.switchEdition('client')
    expect(mode(draft.setup) === 0, 'Both sides return to pure')
    $('keepPure').click()
    await actions.switchEdition('server')
    expect(dlg.textContent.includes('已锁定') && mode(draft.setup) === 0, 'Protect server')
    actions.draftBack()
    $('keepPure').click()
    actions.draftMods()
    $('chooseMod0').click()
    actions.useMatch()
    expect(mode(draft.setup) === 0, 'Removing the Mod must release inferred components')
    const ok = { setup, name: 'Playable', id: '2', created: '2026-01-01', cover: 0 }
    model.controls = {
      1: { status: 'fault', primary: 'diagnose' },
      2: { status: 'idle', primary: 'start' },
    }
    db.worlds = [{ ...ok, id: '1', pinned: true, problem: 'Files changed' }, ok]
    draw()
    expect(main.querySelector('.hero .hot').dataset.value === ok.id, 'Prefer playable to broken pinned world')
    expect(main.querySelector('.hero [data-action=confirmHost]') && main.querySelector('.hero [data-action=joinLan]') && main.querySelector('.hero [data-action=confirmHost]'),
      'Home provides both LAN actions after setup')
    const extra = { ...ok, id:'3', name:'Second', lastRun:'2026-05-01' }
    model.controls[3] = { status:'idle', primary:'start' }
    db.worlds.push(extra)
    actions.confirmHost(ok.id)
    expect($('lanGame').value === ok.id && $('lanGame').options.length === 2 &&
      !dlg.querySelector('[data-action=prepareLan]'), 'Prefer current playable save and exclude broken worlds')
    $('lanGame').value = extra.id
    $('lanGame').onchange()
    expect(dlg.querySelector('[data-action=hostLan]').dataset.value === extra.id, 'Share only the selected save')
    dlg.close()
    extra.setup = { ...setup, serverId:'enhanced' }
    actions.confirmHost(extra.id)
    expect($('lanGame').value === ok.id && $('lanGame').options.length === 1, 'Enhanced selection reuses another vanilla save')
    dlg.close()
    ok.archived = true
    actions.confirmHost(extra.id)
    expect(dlg.querySelector('[data-action=prepareLan]') && !dlg.querySelector('[data-action=hostLan]') &&
      extra.setup.serverId === 'enhanced' && db.worlds.length === 3, 'Offer separate save without modifying enhanced or archived games')
    dlg.close()
    ok.archived = false
    live.busy = true
    actions.confirmHost(ok.id)
    expect(!dlg.querySelector('[data-action=hostLan]') && !dlg.querySelector('[data-action=prepareLan]'), 'Busy host cannot switch or create')
    dlg.close()
    live.busy = false
    db.worlds.pop()
    db.community = [{id:'sample',name:'Sample',version:'1',repo:'https://github.com/example/mod',
      sides:['client'],apiVersion:model.ofcm.api,author:'Example',description:'Example'}]
    showListing('sample')
    expect(dlg.querySelector('[data-action=installListing]'), 'Community MOD can target the current game')
    dlg.close()
    db.community = []
    Object.assign(game,{source:'X:/Game', build:'qa'})
    ui.pick = {}
    scanResult(scan)
    expect(dlg.querySelectorAll('[data-action=chooseWorld]').length===2 &&
      !dlg.querySelector('#envName'), 'Rescan lists separate games on the exact base')
    dlg.close()
    db.worlds[0].archived = true
    scanResult(scan)
    expect(dlg.querySelector('[data-action=start]')?.dataset.value===ok.id &&
      dlg.querySelector('[data-action=viewArchive]'), 'One live choice opens the right game and preserves archived saves')
    dlg.close()
    db.worlds[0].archived = false
    db.worlds[0].problem = ''
    ok.lastRun = '2026-02-03'
    expect(latest()===ok, 'Most recently played wins over a pin')
    db.worlds[0].problem = 'Files changed'
    actions.guide(ok.id)
    expect(main.querySelector('[data-action=confirmHost]')?.dataset.value === ok.id, 'Host a clean environment')
    actions.confirmHost(ok.id)
    expect(dlg.open && dlg.textContent.includes('9341') &&
      dlg.querySelector('[data-action=hostLan]')?.dataset.value === ok.id, 'Confirm LAN listeners before hosting')
    dlg.close()
    go('home', ok.id)
    const portraitPkg = {id: 'portrait-test', digest: '0'.repeat(64), bytes: 1234, kind: 'mod',
      mod: { ...mod, id: portraitId, server: false, settings: {portrait: ''}, entryFiles: [], capabilities: [] }}
    db.packages.push(portraitPkg)
    ok.setup.mods.push({packageId: portraitPkg.id, enabled: true})
    go('world', ok.id, 'mods')
    actions.modInfo(portraitPkg.id)
    expect($('portraitImage')?.hidden && dlg.querySelector('[data-action=pickPortrait]') &&
      dlg.querySelector('[data-action=modSettings]'), 'Portrait editor in environment MOD details')
    displayPortrait({url: 'data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII='})
    expect(!$('portraitImage').hidden, 'Show the chosen portrait')
    actions.clearPortrait()
    expect($('portraitImage').hidden && $('setting0').value === '', 'Restore original avatar')
    dlg.close()
    db.packages.pop()
    ok.setup.mods.pop()
    go('home', ok.id)
    const classic = db.preferences
    db.preferences = { ...classic, layout: 'deck' }
    draw()
    expect(main.querySelector('.homeLayout .hero .hot').dataset.value === ok.id, 'Layout preserves target')
    const fallback = currentLayout().home
    try {
      currentLayout().home = [
        { component: 'home.storage', span: 4 },
        { component: 'home.currentEnvironment', span: 8, variant: 'compact' },
        { component: 'home.shortcuts', span: 12 },
      ]
      draw()
      expect(main.querySelector('.homeLayout .homeSlot:first-child .homeStorage')?.dataset.value === 'space' &&
        main.querySelector('[data-variant=compact] .hero .hot')?.dataset.value === ok.id, 'Custom order preserves actions')
      currentLayout().home = [{ component: 'home.missing', span: 12 }]
      draw()
      expect(main.querySelector('.hero .hot').dataset.value === ok.id, 'Incomplete layout falls back to usable home')
    } finally {
      currentLayout().home = fallback
    }
    draw()
    const next = main.querySelector('.carousel button:last-child')
    let selected
    post = async (action,args) => {
      if(action!=='selectWorld')throw Error('Unexpected request '+action)
      selected = args.id
      return true
    }
    await actions.showWorld('1', next)
    post = original.post
    go('worlds')
    go('home')
    expect(selected==='1' && latest().id==='1' && themeState('home','').selected==='1',
      'Selection survives navigation and reaches theme data')
    expect(main.querySelector('.hero .hot').dataset.action === 'diagnose', 'Carousel respects broken worlds')
    model.controls[2] = { status: 'ready', primary: 'login', current: true }
    live = { ...live, worldId: ok.id, ready: true, busy: true, status: 'service' }
    draw()
    expect(!main.querySelector('.carousel') && main.querySelector('.hero [data-action=stop]').dataset.value === ok.id,
      'The live environment keeps its stop action')
    expect(!main.querySelector('[data-action=invitations]'), 'No invitation for local play')
    live = { ...live, lan: true }
    draw()
    expect(main.querySelector('[data-action=invitations]')?.dataset.value === ok.id, 'Ready host can invite guests')
    db.preferences = classic
    model.controls[2] = { status: 'idle', primary: 'start' }
    live = original.live
    db.community = [{ id: 'demo.id', name: 'Example', author: 'Example Team' }]
    model.diagnostics = {}
    go('world', ok.id, 'diagnose')
    receive({ data: { type: 'diagnostic', update: { worldId: ok.id, notify: true, runs: [{
      started: '2026-01-01', game: version, server: 'v0.1.13', client: '0.8.0',
      mods: [{ id: 'demo.id', version: '1.2.3' }],
      findings: [
        { source: 'LogOutput.log', code: 'mod', modId: 'demo.id', severity: 'error', count: 3, exceptionType: 'MissingMethodException' },
        { source: 'Player.log', code: 'overlay-il', severity: 'error', count: 1 },
      ],
    }] } } })
    expect(main.textContent.includes('Example Team') && main.textContent.includes('OFCM 客户端维护者'), 'Issue routing')
    actions.feedback('0:0')
    expect(dlg.textContent.includes('demo.id@1.2.3') && dlg.textContent.includes('MissingMethodException') &&
      !dlg.textContent.includes('Player.log'), 'Focused feedback uses original versions')
    dlg.close()
    db.preferences = { ...db.preferences, keepBackups: 3 }
    const point = { ...ok, worldId: ok.id, bytes: 1024, digest: 'matched' }
    db.backups = Array.from({ length: 4 }, (_, i) => ({ ...point, id: String(i) }))
    db.snapshots = Array.from({ length: 30 }, (_, i) => ({ ...point, id: String(i), reason: 'edit' }))
    const report = historyUsage()
    expect(report.total === 4096 && report.warnings.some(x => x.includes('超过 3 份')) &&
      report.warnings.some(x => x.includes('30 条')), 'History thresholds')
    db.packages.push({ ...mod, kind: 'mod', id: 'archivedMod', label: 'Archived Example' })
    db.snapshots[0].setup = { ...setup, mods: [{ packageId: 'archivedMod', enabled: true }] }
    const measured = historyPanel({ history: { historyPackages: 300, backups: {}, snapshots: {}, progress: {}, nextBackup: {} } })
    expect(measured.includes('Archived Example') && measured.includes('data-action="refs"'), 'Explain components retained by history')
    live = { busy: false }
    go('saves', ok.id)
    actions.saveScope('transfer')
    expect($('transferBackup')?.options.length === 4 && $('transferTarget')?.value === '1' &&
      transferRequest().mode === 'sql' && !$('transferName'), 'Migration defaults to SQL and excludes its source')
    main.querySelector('.storageChoices input[value=copy]').click()
    expect(transferRequest().mode === 'copy' && !!$('transferName'), 'New environment is opt-in')
    main.querySelector('.storageChoices input[value=replace]').click()
    expect(transferRequest().mode === 'replace' && !$('transferName'), 'Replacement must be explicitly requested')
    ui.lib = 'space'
    go('library')
    expect(main.textContent.includes('较早备份 1 份') && main.textContent.includes('4 份备份的进度'), 'Storage summary')
    actions.spaceBackups(ok.id)
    expect(main.textContent.includes('进度相同') && main.querySelectorAll('[data-action=deleteSave]').length === 4, 'All restore points retained')
    actions.spaceSnapshots(ok.id)
    expect(!!$('snapshotHistory'), 'Jump to snapshot history')
    return 'ok'
  } catch (e) {
    return String(e.stack||e)
  } finally {
    post = original.post
    model = original.model
    dlg.close()
    clearTimeout(messageTimer)
    $('toast').textContent = ''
    model.ofcm = original.ofcm
    model.controls = original.controls
    model.diagnostics = original.diagnostics
    db = original.db
    live = original.live
    draft = original.draft
    Object.assign(ui, original.ui)
    draw()
  }
})()
