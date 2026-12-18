'use strict'
const brand =
  '<div class="brand"><svg viewBox="0 0 40 40" fill="none" stroke="currentColor" stroke-width="2.5" stroke-linecap="round"><path d="M3 23 16 7l7 9 5-6 9 13M6 27q6-4 14 0t14 0M10 33q5-3 10 0t10 0"/><circle cx="28" cy="5" r="2" fill="currentColor"/></svg><span>RF4 <em>Hub</em></span></div>'
function draw() {
  if (!db) return
  const p = ui.page === 'world' ? 'worlds' : ui.page
  const nav = keys =>
    '<nav>' +
    keys
      .map(
        k =>
          '<button type="button" data-action="nav" data-value="' +
          k +
          '" title="' +
          titles[k] +
          '" aria-label="' +
          titles[k] +
          '" ' +
          (k === p ? 'class="active" aria-current="page"' : '') +
          '>' +
          icon(k) +
          '<span>' +
          titles[k] +
          '</span>' +
          (k === 'prefs' ? '<b class="badge" id="hubBadge" hidden>↑</b>' : '') +
          (k === 'history' && db.pending.length ? '<b class="badge">' + db.pending.length + '</b>' : '') +
          '</button>'
      )
      .join('') +
    '</nav>'
  document.documentElement.lang = locale()
  $('sidebar').setAttribute('aria-label', tr('主菜单'))
  applyAppearance()
  $('sidebar').innerHTML =
    brand +
    nav(['home', 'worlds', 'mods', 'saves', 'library']) +
    '<footer>' +
    nav(['history', 'prefs']) +
    '<div class="capacity" title="' +
    esc(model.root) +
    '"><div class="line">' +
    icon('disk') +
    tr('可用 ') +
    bytes(model.available) +
    ('</div><small>' + tr('本地单机 · v')) +
    esc(model.version) +
    '</small></div></footer>'
  const sample = typeof studio !== 'undefined' && studio && freeSample(studio.route)
  if (!sample && ui.page === 'world' && !world()) ui.page = 'worlds'
  const scene = typeof studio !== 'undefined' && studio?.node
  const title = scene ? tr(flowNodes[scene].title) :
    sample ? titles[ui.page] : ui.page === 'world'
      ? plain(tr('我的环境'), 'nav', 'worlds', 'back') + ' / ' + esc(world()?.name)
      : titles[ui.page]
  const above =
    ui.page === 'home'
      ? plain(tr('使用帮助'), 'welcome', '', 'info')
      : ui.page === 'world'
        ? plain(tr('打开目录'), 'folder', ui.id, 'folder')
        : ui.page === 'mods'
          ? button(tr('导入本地包'), 'pickMod', '', '', 'plus')
          : plain(tr('新建环境'), 'new', '', 'plus')
  const state = tag(
      live.status === 'occupied'
        ? tr('本机服务占用')
        : live.status === 'game'
          ? live.launching
            ? tr('游戏启动中')
            : tr('游戏运行中')
          : live.busy
            ? live.ready
              ? tr('服务运行中')
              : tr('服务未就绪')
            : tr('本地单机'),
      live.busy && !live.ready ? 'warm' : 'good'
    )
  const header = {
    'header.title':'<h2>' + title + '</h2>',
    'header.status':state,
    'header.action':ui.page === 'prefs' ? '' : above,
    'header.appearance':paletteBar(),
    'header.language':languagePicker()
  }
  const custom = typeof freeLayout === 'function' && freeLayout('header',header)
  if (typeof beginScene === 'function')
    beginScene(main,selectedDesign(),ui.page === 'home' ? 'home' : [ui.page,ui.tab,ui.lib,ui.saveScope,ui.mods,scene].join(':'))
  main.innerHTML = (custom ? '<header class="ffHead">' + custom + '</header>' :
    '<header>' + header['header.title'] + '<div class="actions">' + state + header['header.action'] +
      header['header.appearance'] + header['header.language'] + '</div></header>') +
    (scene ? renderFlowSample(scene) : sample || pages[ui.page]())
  if(typeof ThemeHost!=='undefined') ThemeHost.sync()
  refreshUpdateStatus()
}

// Keep update traffic independent of game tasks and author frames.
let hubRelease = null, checkingHub = false, stagingHub = false, stagedHub = '', stageFailed = false
function updateStatus() {
  if (db.preferences.localResourcesOnly) return tr('仅使用本地资源')
  if (checkingHub) return tr('正在检查 Hub 更新…')
  if (!hubRelease) return tr('可在线更新，或选择本地便携包和同名 .sha256 文件。')
  if (stagingHub) return tr('正在后台准备更新…')
  if (stagedHub && db.preferences.installUpdates && stagedHub===hubRelease.latest)
    return 'v'+stagedHub+' · '+tr('已准备好，退出时安装。')
  const { status, latest, checkedAt } = hubRelease
  const labels = {
    available: stageFailed ? tr('后台下载未完成，可以手动重试。') : tr('可更新至'),
    current: tr('已是最新正式版'),
    ahead: tr('当前版本高于公开版'),
    changed: tr('更新包已变化，已取消待安装的更新。请重新检查。'),
    pending: tr('便携包尚未就绪'),
    unavailable: tr('未找到公开正式版。仓库可能为私有，请登录 GitHub 查看。'),
    limited: tr('GitHub 暂时限制请求，请稍后重试。'),
    failed: tr('暂时无法检查更新，请稍后重试。')
  }
  return (labels[status] || labels.failed) + (latest ? ' v' + latest : '') +
    (checkedAt ? ' · ' + tr('上次检查：') + time(checkedAt) : '')
}
function updatePanel() {
  const toggle=(action,on,title,detail)=>'<button class="switchRow" role="switch" data-action="'+action+'" aria-checked="'+
    !!on+'"><span class="glyph">'+icon('refresh')+'</span><span><strong>'+title+'</strong><small>'+
    detail+'</small></span><i></i></button>'
  return bar(tr('Hub 更新'),link(tr('发布说明'),'hubReleases')) +
    group('<div class="row"><div><h3>RF4 Hub · v'+esc(model.version)+
      '</h3><p id="hubStatus" role="status">'+esc(updateStatus())+'</p></div>'+
      '<div class="actions">'+plain(tr('从本地更新'),'localUpdate')+
      button(tr('检查更新'),'checkHub','','','refresh')+'<span id="installSlot"></span></div></div>'+
      toggle('localResourcesOnly',db.preferences.localResourcesOnly,tr('仅使用本地资源'),
        tr('关闭在线更新、查询、下载和联网构建。保留本机与可信局域网连接。游戏和第三方 MOD 另计。'))+
      toggle('autoHub',db.preferences.checkUpdates,tr('启动时检查 Hub 更新'),tr('每 24 小时最多一次，仅向 GitHub 查询版本。'))+
      toggle('autoInstall',db.preferences.installUpdates,tr('退出时自动更新'),
        tr('自动检查并下载正式版。正常退出且环境已停止时安装，下次打开生效。')))
}
function refreshUpdateStatus() {
  const status = $('hubStatus')
  if (status) status.textContent = updateStatus()
  const button = main.querySelector('[data-action="checkHub"]')
  if (button) button.disabled = checkingHub || stagingHub || !!db.preferences.localResourcesOnly
  for (const item of main.querySelectorAll('[data-action=autoHub],[data-action=autoInstall]'))
    item.disabled = !!db.preferences.localResourcesOnly
  const available = hubRelease?.status === 'available'
  const slot=$('installSlot')
  if (slot) slot.innerHTML=available && !checkingHub && !stagingHub ? hot(tr('立即更新'),'installHub','','download') : ''
  const badge = $('hubBadge')
  if (badge) {
    badge.hidden = !available
    badge.title = available ? tr('可更新至') + ' v' + hubRelease.latest : ''
  }
  const help = main.querySelector('[data-action="prefsTab"][data-value="help"]')
  if (help) help.classList.toggle('updateReady', available)
  const label = $('guestUpdate')
  if (label) label.textContent = available ? ' · ' + tr('可更新至') + ' v' + hubRelease.latest : ''
}
async function checkHub(manual) {
  if (db.preferences.localResourcesOnly || checkingHub || stagingHub || (!manual && !db.preferences.checkUpdates)) return
  stageFailed=false
  checkingHub = true
  refreshUpdateStatus()
  try {
    hubRelease = await post('hubUpdates', { manual })
  } catch {
    hubRelease = { status:'failed' }
  } finally {
    if (hubRelease?.status!=='available' || stagedHub!==hubRelease.latest) stagedHub=''
    checkingHub = false
    refreshUpdateStatus()
  }
  if (hubRelease?.status==='available' && db.preferences.installUpdates && db.preferences.checkUpdates && stagedHub!==hubRelease.latest) {
    stagingHub=true
    refreshUpdateStatus()
    try {
      if (await post('hubBackground',{version:hubRelease.latest})) stagedHub=hubRelease.latest
      else stageFailed=true
    } catch { stageFailed=true }
    finally { stagingHub=false; refreshUpdateStatus() }
  }
}
actions.localResourcesOnly = async () => {
  if (checkingHub || stagingHub) return toast(tr('请先等待当前任务完成。'))
  const enabled = !db.preferences.localResourcesOnly
  if (enabled && live.busy) return toast(tr('请先关闭当前环境、游戏或登录窗口。'))
  if (await changeAppearance({ localResourcesOnly:enabled, checkUpdates:false, installUpdates:false })) {
    hubRelease = null
    stagedHub = ''
    refreshUpdateStatus()
  }
}
actions.checkHub = () => checkHub(true)
actions.autoHub = async () => {
  if (db.preferences.localResourcesOnly) return
  const enabled=!db.preferences.checkUpdates
  if (!await changeAppearance(enabled ? {checkUpdates:true} : {checkUpdates:false,installUpdates:false})) return
  if (enabled) await checkHub(false)
  else stagedHub=''
}
actions.autoInstall = async () => {
  if (db.preferences.localResourcesOnly) return
  const enabled=!db.preferences.installUpdates
  if (!await changeAppearance(enabled ? {installUpdates:true,checkUpdates:true} : {installUpdates:false})) return
  if (enabled) await checkHub(false)
  else stagedHub=''
}
function confirmHubUpdate(selection) {
  if (live?.busy) return popup(tr('更新 Hub'),hint(tr('请先关闭游戏和本地服务，再更新 Hub。')),cancel())
  const source=selection.path ? note(tr('仅安装可信来源的便携包。校验文件应与 ZIP 放在一起。'),'warning') +
    hint(esc(selection.path)) : hint('GitHub · OpenFisherCommunity/RF4_HUB'+(selection.bytes?' · '+bytes(selection.bytes):''))
  ask(tr('更新 Hub'),group(line('RF4 Hub','v'+esc(model.version)+' → v'+esc(selection.version)))+
    source+hint(tr('校验通过后会关闭并重启 Hub。保留资料库、设置和个人主题。')),
    tr('更新并重启'),()=>run('installHub',selection))
}
actions.installHub=()=>confirmHubUpdate({version:hubRelease.latest,bytes:hubRelease.bytes})
actions.localUpdate=async()=>{
  const info=await post('hubFile')
  if (info) confirmHubUpdate(info)
}
