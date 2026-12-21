// Only the read-only dependency query uses the bridge; all saves remain simulated.
;(async () => {
  const original = { post, model, ofcm:model.ofcm, controls: model.controls, db, live, draft, diagnostics: model.diagnostics, ui: { ...ui } }
  const expect = (ok, label) => {
    if (!ok) throw Error(label)
  }
  try {
    const paths = ['Assembly-CSharp.dll', 'Il2Cppmscorlib.dll', 'UnityEngine.CoreModule.dll']
      .map(file => 'BepInEx/interop/' + file).join(', ')
    for (const language of ['en', 'fr', 'ru', 'pt']) {
      db = { ...original.db, preferences: { ...original.db.preferences, language } }
      const message = nativeText('该 OFCM 包需要本地互操作组件。请补齐 ' + paths + ' 后选择完整的客户端目录。')
      expect(message.includes(paths) && !/[一-龥]/.test(message), 'Localized interop warning ' + language)
      expect(!/[一-龥]/.test(tr('Hub 会自动准备 BepInEx 和匹配的运行组件。') +
        nativeText('独立 interop 包不完整或已损坏，请重新下载。')), 'Localized runtime preparation ' + language)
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
      main.querySelector('.hero [data-action=recoverProgress]'), 'Guest and recovery on empty home')
    actions.recoverProgress()
    expect(dlg.querySelector('[data-action=switchRoot][data-value=existing]') && dlg.querySelector('[data-action=existing]'), 'Library and old saves remain reachable')
    dlg.close()
    actions.joinLan()
    expect($('lanInvite').maxLength >= 180, 'Room tickets fit in the invitation field')
    expect(dlg.querySelector('[data-action=favorites]'), 'Favorites reachable without local world')
    $('lanInvite').value = '192.168.2.10:1443|room-key|alice|never-store-token|123|4.0.25034'
    actions.addFavorite()
    expect($('favoriteHost').value==='192.168.2.10' && $('favoritePort').value==='1443' &&
      $('favoriteAccount').value==='alice' && $('favoritePassword').type==='password' &&
      !$('favoriteInvite').value && !dlg.innerHTML.includes('never-store-token'), 'Only durable invitation fields copied')
    try {
      const items = []
      post = async (kind,args) => {
        if (kind==='favoriteList') return items
        if (kind==='favoriteSave') {
          expect(args.password==='only-in-save' && !JSON.stringify(args).includes('never-store-token'), 'No ticket persisted')
          items.push({id:'test',name:args.name,server:args.server,account:args.account,hasPassword:true})
        }
        if (kind==='favoriteDelete') items.length=0
      }
      $('favoritePassword').value='only-in-save'
      await actions.saveLogin('')
      expect(!dlg.innerHTML.includes('only-in-save') && dlg.querySelector('[data-action=useFavorite]'), 'Join from favorite')
      await actions.editFavorite('test')
      expect(!$('favoritePassword').value && $('favoriteClear'), 'No password echo')
      actions.forgetLogin('test')
      await actions.accept()
      expect(!items.length && dlg.querySelector('[data-action=addFavorite]'), 'Remove saved login')
    } finally {post=initialPost}
    dlg.close()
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
    scanResult({ ...scan, verdict: 'removeSteamApi' })
    expect(dlg.textContent.includes('steam_api64.dll') && !dlg.querySelector('[data-action=importBase]'),
      'Installed Steam DLL blocks import with a removal instruction')
    const extraScan = { ...scan, verdict: 'extra', extras: ['BepInEx', 'version.dll'] }
    scanResult(extraScan)
    expect(!dlg.textContent.includes('steam_api64.dll'), 'No Steam DLL warning when absent')
    expect(!dlg.querySelector('[data-action=moveExtras]'), 'No backup without a session plan')
    const destination = 'X:/Game/_official_backup/Hub-Extras-test'
    scanResult({ ...extraScan, extraBackup: { token: 'test', items: ['BepInEx'], destination } })
    dlg.querySelector('[data-action=moveExtras]').click()
    expect(dlg.textContent.includes(destination) && dlg.textContent.includes('BepInEx') &&
      !dlg.textContent.includes('version.dll') && dlg.querySelector('[data-action=accept]'), 'Confirm the exact backup selection')
    actions.askBack()
    expect(dlg.querySelector('[data-action=moveExtras]'), 'Back preserves the read-only scan')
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
      const blocked = { ...scan, linkableBytes: 0, linkReason: 'rf4_x64_Data/test.assets (Windows 5)' }
      live = { ...live, busy: false }
      existingGames({ ...game, source: scan.directory, linked: true, healthy: true }, blocked)
      expect(dlg.textContent.includes('test.assets (Windows 5)') && dlg.querySelector('[data-action=scan]') &&
        !dlg.querySelector('[data-action=fromBase],[data-action=storage]'), 'Explain denied links without converting existing games')
      dlg.close()
      live = beforeQuick.live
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
        if (action === 'start' && args.id === 'solo') return {worldId:'solo', signIn:{token:'first', account:'', canRemember:true}}
        if (action === 'playerLogin') {
          expect(!('id' in args) && args.account === 'alice' && args.password === 'fixture' && !args.remember, 'Only player fields go to the bridge')
          return args.token === 'first' ? {worldId:'solo', signIn:{token:'again', account:'alice', reason:'denied', canRemember:true}} : {worldId:'solo', status:'game'}
        }
        if (action === 'joinLan' || action === 'favoriteUse') return {signIn:{token:'guest', server:'192.168.1.2:443', canRemember:false}}
        throw Error('Unexpected quick start command ' + action)
      }
      await actions.quickPick()
      expect(dlg.querySelector('[data-action=quickStart]') && !dlg.querySelector('#envName') &&
        $('linked').checked && dlg.textContent.includes('0 B') && dlg.textContent.includes(scan.directory), 'First confirmation includes folder, storage and transfer')
      $('managed').click()
      await Promise.all([actions.quickStart(),actions.quickStart()])
      expect(calls.join(',') === 'pick,scan,firstPlayPlan,firstPlay,start' && db.worlds.length === 1 &&
        db.worlds[0].name === '我的单机' && !job, 'Two actions prepare and start exactly one local game')
      expect(dlg.open && $('playerPassword').type === 'password' && !$('rememberPlayer').checked, 'Hub owns login and remembering is opt-in')
      $('playerAccount').value = 'alice'
      $('playerPassword').value = 'fixture'
      dlg.querySelector('[data-action=playerLogin]').click()
      for (let i=0; i<100 && job; ++i) await new Promise(resolve => setTimeout(resolve, 10))
      expect(dlg.open && !$('playerPassword').value && dlg.querySelector('[data-action=playerLogin]').dataset.value === 'again', 'Rejected login clears password and rotates token')
      $('playerPassword').value = 'fixture'
      await actions.playerLogin('again')
      expect(!dlg.open && !job, 'Successful login completes in Hub')
      actions.joinLan()
      $('lanInvite').value = '192.168.1.2:443|fixture'
      await actions.openGuest()
      expect(dlg.open && $('playerPassword') && !$('rememberPlayer'), 'Guest sign-in stays in Hub')
      dlg.close()
      await actions.useFavorite('test')
      expect(dlg.open && $('playerPassword') && !$('rememberPlayer'), 'Favorite uses guest sign-in')
      dlg.close()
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
    // Simulate a successful metadata check with a compatible precompiled release.
    const published = original.ofcm.builds.find(r => r.release)
    model.ofcm = {...model.ofcm,needsCatalog:false,compatibleBuilds:['enhanced'],builds:[
      {...published, clientAvailable:true, serverAvailable:true, resourceTags:[stock.version],
        release:{...published.release, server:{bytes:3456789}, interop:{bytes:13830318}}},
      ...original.ofcm.builds.filter(r => !r.release)
    ]}
    db.ofcmChecked = '2026-12-19T00:00:00Z'
    const installed = db.packages
    const autoStep = {key:'@client',label:'客户端 · MOD 增强版 0.9.0', action:'安装发布包',
      bytes:112037747,client:{publishedInterop:true,playerBytes:98207429,interopBytes:13830318}}
    const autoRows = installRows([autoStep])
    expect(autoRows.includes(bytes(autoStep.bytes)) && autoRows.includes('自动准备 BepInEx') &&
      !autoRows.includes('componentPath'), 'Published runtime shows total size without a required picker')
    const missingRows = installRows([{key:'@client',label:'client',bytes:0,action:'缺少本地组件'}])
    expect(missingRows.includes('componentPath') && !missingRows.includes('下载 0 B'),
      'Legacy runtime retains offline input choices')
    const beforeReview = {model, db, live, post}
    try {
      const calls = []
      model = {...model, localClient:false}
      post = async (action, args) => {
        if (action === 'state') return {...model, db, current:live}
        calls.push(action)
        if (action === 'reviewClient' && args.revision === published.commit && !args.path) return autoStep
        throw Error('Unexpected direct install command ' + action)
      }
      await actions.prepareRevision('client', published.commit)
      expect(calls.join(',') === 'reviewClient' && dlg.textContent.includes(bytes(autoStep.bytes)) &&
        dlg.querySelector('[data-action=installReviewedClient]') && !dlg.querySelector('[data-action=startRevision]'),
        'Library reviews the exact automatic transfer before asking for network permission')
      dlg.close()
      db = {...db,preferences:{...db.preferences,localResourcesOnly:true}}
      await actions.prepareRevision('client', published.commit)
      expect(!dlg.querySelector('[data-action=installReviewedClient]') && dlg.textContent.includes('仅使用本地资源'),
        'Local-only library never offers an unavailable network download')
      dlg.close()
    } finally {
      model = beforeReview.model; db = beforeReview.db; live = beforeReview.live; post = beforeReview.post
    }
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
    const compatible = {...model.ofcm.builds[0], resourceTags:[previewTag, stock.version]}
    model.ofcm.builds[0] = compatible
    const overlay = {...stock,id:'prebuilt',kind:'enhanced',source:compatible.commit,
      version:compatible.serverVersion, pair:{resourceTag:previewTag}}
    db.packages.push(overlay)
    const selectedPreview = {...suggest(game),serverId:'testpreview'}
    expect(changeEdition(selectedPreview,'server',true,compatible.commit) && selectedPreview.serverId===overlay.id &&
      changeEdition(selectedPreview,'server',false) && selectedPreview.serverId==='testpreview',
      'Switch back to the selected resource donor even when the compiled stock label differs')
    expect(!buildRows('server',version,stock.version).some(x=>x.id===overlay.id),
      'Do not reuse a different resource pair just because its OFCM revision matches')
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
    expect(!needsLocalClient(draft.setup) && !dlg.textContent.includes('此版本需要本地客户端组件'),
      'Automatic client setup does not ask players to prepare components')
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
    expect(main.querySelector('[data-action=soloAccount]')?.dataset.value === ok.id, 'Solo account tied to selected world')
    try {
      post = async () => []
      await actions.soloAccount(ok.id)
      expect($('favoritePassword').dataset.world === ok.id && !$('favoriteHost'), 'Solo login has no editable target')
      dlg.close()
    } finally {post=original.post}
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
    live = { ...live, lan: true, active:['gateway','admin','gameserver'] }
    draw()
    expect(main.querySelector('[data-action=invitations]')?.dataset.value === ok.id, 'Ready host can invite guests')
    const realRun = run
    try {
      const services = ['gameserver','gateway','admin'].map((name,i) => ({
        name, pid:120+i, restarts:0, seconds:90, state:'running', ready:true,
        version:'0.1.13', commit:'1234567890abcdef', overlayCommit:'fedcba0987654321', overlayApi:'0.9.0'
      }))
      const info = {services, running:services[0], ready:true, pathMatches:true, regionMatches:true,
        adminReady:true, installed:'v0.1.13+1234567', assistantVersion:'0.1.6', assistant:'7654321',
        installedOverlay:'fedcba0987654321', installedApi:'0.9.0'}
      model.controls[ok.id] = { status:'ready', primary:'login', current:true, panel:true }
      for (const w of db.worlds) model.controls[w.id] ??= { status:'ready', primary:'login', current:true, panel:true }
      run = (action, args, done) => {
        expect(action==='controller' && args.id===ok.id,'Status targets the live world')
        done(info)
      }
      actions.controller(ok.id)
      expect(dlg.textContent.includes('3/3') && dlg.textContent.includes('RF4SS 0.1.13') &&
        !dlg.textContent.includes('RF4SS 0.1.6') && dlg.textContent.includes('fedcba09') &&
        dlg.querySelector('[data-action=invitations]') && dlg.querySelector('[data-action=admin]'),
        'Ready room shows actual services and direct room controls')
      if (window.captureServiceCheck) {
        window.serviceCheckReady = true
        await new Promise(resolve => { window.continueServiceCheck = resolve })
      }
      dlg.close()
      Object.assign(info, {running:null, mixed:true, ready:false, adminReady:false})
      services[2].ready = false
      actions.controller(ok.id)
      expect(dlg.textContent.includes('2/3') && dlg.textContent.includes('组件版本不一致') &&
        !dlg.querySelector('[data-action=invitations],[data-action=admin],[data-action=retryAdmin]'),
        'Pending admin and mixed services do not advertise room or restart actions')
      dlg.close()
    } finally { run = realRun }
    const beforeRoom = post
    try {
      let signedIn = false
      const calls = []
      post = async (kind,fields) => {
        calls.push(kind)
        if (kind==='roomLogin') signedIn=true
        if (kind==='roomInvite') return {invitation:'private-ticket'}
        if (kind==='roomRevoke') return {revoked:true}
        if (kind==='copyFeedback') return true
        return signedIn ? {accounts:['friend'],routes:['192.168.1.20:443|key'],known:false} : {login:true}
      }
      await actions.invitations(ok.id)
      expect($('roomPassword')?.type==='password' && dlg.querySelector('[data-action=controller]'),
        'Room requires local administrator and can return to service status')
      await actions.roomSignIn(ok.id)
      expect(dlg.textContent.includes('人数暂时未知') && $('roomPlayer').value==='friend','Room never guesses zero')
      expect($('guestPassword').type==='password' && !$('guestPassword').value, 'Room password stays optional')
      await actions.roomCreate(ok.id)
      expect(calls.includes('roomCreate'), 'Room can create reusable accounts')
      await actions.roomInvite(ok.id)
      expect(!dlg.innerHTML.includes('private-ticket') && dlg.querySelector('[data-action=copyRoom]'),'No ticket in markup')
      await actions.copyRoom()
      await actions.invitations(ok.id)
      await actions.roomRevoke(ok.id)
      expect(calls.includes('roomRevoke') && dlg.querySelector('[data-action=roomPlay]'),'Revoke and play from room')
      dlg.close()
    } finally {post=beforeRoom}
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
