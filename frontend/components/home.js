'use strict'

function welcomeTiles() {
  return (
    '<div class="grid">' +
    [
      ['scan', 'folder', tr('添加游戏文件'), tr('选择包含 rf4_x64.exe 的目录。'), 'camp'],
      ['existing', 'library', tr('导入已有环境'), tr('先登记目录，再选择是否迁移进度。'), 'journal'],
      ['readPlan', 'copy', tr('从方案创建'), tr('查看搭配并补齐所需版本。'), 'bridge'],
      ['guide', 'info', tr('新手与联机指引'), tr('单机、局域网、账号和诊断从这里开始。'), 'beacon'],
    ]
      .map(
        ([a, i, h, p, s]) =>
          '<button class="tile art ' +
          s +
          '" data-action="' +
          a +
          '">' +
          icon(i) +
          '<h3>' +
          h +
          '</h3><small>' +
          p +
          '</small></button>'
      )
      .join('') +
    '</div>'
  )
}
function preparationCards(game) {
  const version = game?.version
  const installed = game ? servers(version) : []
  const client = game && clientComponent(version) !== '@client'
  const server = installed.some(p => model.ofcm.compatibleBuilds.includes(p.id))
  const fault = db.bases.some(b => standalone(b) && !b.healthy)
  function tile(lib, symbol, art, name, state, tone, description, action) {
    return (
      '<button class="tile prep art ' +
      art +
      '" data-action="' +
      (lib === 'framework' ? 'browseMods' : 'lib') +
      '" data-value="' +
      lib +
      '">' +
      '<span class="row">' +
      icon(symbol) +
      tag(state, tone) +
      '</span><h3>' +
      name +
      '</h3><small>' +
      esc(description) +
      '</small><span class="line">' +
      action +
      icon('arrow') +
      '</span></button>'
    )
  }
  return (
    (model.entry?.managesServices && model.entry?.managesLogin
      ? note(tr('RF4 Hub 是唯一入口。它会准备本地服务、在 Hub 内登录、管理 MOD 和保存进度，无需再运行启动 CMD。'), 'hubEntry')
      : '') +
    bar(tr('游玩准备'), plain(tr('管理资料库'), 'lib', 'base', 'library')) +
    '<div class="grid prepGrid">' +
    tile(
      'base',
      'folder',
      'camp',
      tr('游戏文件'),
      game ? tr('已就绪') : fault ? tr('检查未通过') : db.bases.length ? tr('仅供复用') : tr('待选择'),
      game ? 'good' : fault ? 'bad' : 'warm',
      game ? 'RF4 · ' + version : tr('选择你的游戏文件夹'),
      game ? tr('查看版本') : tr('查看要求')
    ) +
    tile(
      'servers',
      'server',
      'beacon',
      tr('本地服务'),
      installed.length
        ? tr('已安装')
        : matchingRelease(version)
          ? serverHint(matchingRelease(version))?.kind === 'candidate' ? tr('本地包待校验') : tr('已收录')
          : game
            ? tr('待匹配')
            : tr('等待游戏版本'),
      installed.length ? 'good' : game ? 'warm' : 'neutral',
      installed.length
        ? serverTitle(installed[0]) +
            (installed.length > 1 ? tr(' 等 ') + installed.length + tr(' 个版本') : '')
        : matchingRelease(version)
          ? tr('已匹配纯净版 ') + matchingRelease(version).tag
          : tr('负责运行游戏世界和保存进度'),
      installed.length ? tr('管理版本') : tr('查看版本')
    ) +
    tile(
      'framework',
      'mods',
      'lantern',
      tr('MOD 中心'),
      client || server ? tr('已准备') : tr('可选'),
      'neutral',
      client && server
        ? tr('客户端和服务端扩展均可用')
        : client
          ? tr('客户端扩展可用')
          : server
            ? tr('服务端扩展可用')
            : tr('标准游玩可以跳过这一步'),
      tr('探索社区 · ') + db.community.length
    ) +
    '</div>'
  )
}
function recentBackup() {
  if (!db.backups.length) return ''
  const b = db.backups.reduce((a, b) => (a.created > b.created ? a : b))
  return (
    bar(tr('最近备份'), plain(tr('全部 ') + db.backups.length + tr(' 份'), 'allSaves', '', 'arrow')) +
    panel(
      esc(b.name),
      time(b.created) + '　·　' + backupRoute(b),
      button(tr('查看并恢复'), 'saveInfo', b.id, '', 'history'),
      'journal'
    )
  )
}
function gettingStarted(game) {
  const backups = db.backups.length
  const restore = backups ? button(tr('从备份恢复 · ') + backups, 'allSaves', '', '', 'history') : ''
  if (db.worlds.length)
    return [
      tr('已归档　·　') + db.worlds.length + tr(' 个环境'),
      tr('上次的湖畔还在'),
      tr('取消归档即可找回原来的存档和设置，也可以另开新档。'),
      hot(tr('查看归档'), 'viewArchive', '', 'saves') + button(tr('开始新存档'), 'new', '', '', 'plus'),
    ]
  if (backups || model.entry?.canStartFresh === false)
    return [
      tr('存档与备份'),
      tr('上次的湖畔还在'),
      tr('请先查看已有进度。也可以保留原件，另开新档。'),
      (restore || hot(tr('查看已有进度'), 'lib', 'external', 'history')) +
        button(tr('开始新存档'), 'new', '', '', 'plus'),
    ]
  if (!game) {
    const bad = db.bases.find(standalone)
    if (bad)
      return [
        tr('需要处理　/　游戏文件'),
        tr('游戏文件有变化'),
        tr('游戏文件检查未通过。请重新核验，或导入同版本的原始文件。'),
        hot(tr('重新校验'), 'verifyBase', bad.id, 'refresh') + button(tr('重新选择目录'), 'scan'),
      ]
    if (db.bases.length)
      return [
        tr('需要重新识别'),
        tr('已找到旧版游戏记录'),
        tr('请重新选择原游戏目录。Hub 将核对本地游玩需要的文件。'),
        hot(tr('重新选择游戏目录'), 'scan', '', 'folder'),
      ]
    return [
      tr('纯净单机'),
      tr('先找到你的游戏'),
      tr('选择含 rf4_x64.exe 的文件夹或它的上级目录。Hub 会先检查本机文件。'),
      (ui.pick?.quick && ui.pick.path
        ? hot(tr('继续检查'), 'quickResume', '', 'refresh') + button(tr('重新选择'), 'quickPick')
        : hot(tr('选择 RF4 目录'), 'quickPick', '', 'folder')),
    ]
  }
  return [
    tr('纯净单机') + ' · RF4 ' + game.version,
    tr('游戏文件已就绪'),
    tr('确认本地服务后即可开始。可以稍后再改名、添加 MOD。'),
    hot(tr('准备单机'), 'quickReview', game.id, 'play') +
      button(tr('重新选择'), 'quickPick', '', '', 'folder') + button(tr('高级设置'), 'fromBase', game.id),
  ]
}
function homeWorld() {
  return latest()
}

async function rememberWorld(id) {
  if (job || savingPreferences || live.worldId || !world(id) || world(id).archived) return false
  if (db.selectedWorldId === id) return true
  const source = db
  try {
    savingPreferences = post('selectWorld', { id })
    await savingPreferences
    if (db !== source) return false
    db.selectedWorldId = id
    return true
  } finally { savingPreferences = null }
}

function gameRows(rows) {
  return rows.map(w => panel(esc(w.name) + '　' + status(w),
    kinds[mode(w.setup)] + ' · ' + esc(serviceVersion(pkg(w.setup.serverId))) + ' · ' +
    (w.lastRun ? time(w.lastRun) : tr('独立新档')),
    button(tr('选中此游戏'), 'chooseWorld', w.id) + play(w))).join('')
}
actions.chooseWorld = async id => {
  if (live.worldId) return actions.blocked(id)
  if (await rememberWorld(id)) go('home', id)
}
actions.pickWorld = () => popup(tr('选择要继续的游戏'), gameRows(active()), cancel() +
  plain(tr('开始新存档'), 'new', '', 'plus'), true)

function carousel(w) {
  const items = active()
  if (items.length < 2 || live.worldId) return ''
  const index = items.findIndex(x => x.id === w.id)
  const step = (n, label, ic) =>
    '<button data-action="showWorld" aria-label="' +
    label +
    '" title="' +
    label +
    '" data-value="' +
    esc(items[(index + n + items.length) % items.length].id) +
    '">' +
    icon(ic) +
    '</button>'
  return (
    '<div class="carousel">' +
    step(-1, tr('上一个环境'), 'back') +
    '<button data-action="pickWorld" aria-label="' + tr('选择要继续的游戏') + '">' +
    (index + 1) +
    ' / ' +
    items.length +
    '</button>' +
    step(1, tr('下一个环境'), 'arrow') +
    '</div>'
  )
}
actions.showWorld = async (id, el) => {
  if (!await rememberWorld(id)) return
  draw()
  main
    .querySelector('.carousel [aria-label="' + el.getAttribute('aria-label') + '"]')
    ?.focus({ preventScroll: true })
}
actions.worldConfig = id => go('world', id, 'config')

function frequentActions() {
  const rows = [
    ['guide', 'pack', tr('新手与联机指引'), tr('作为房主') + ' · ' + tr('加入朋友')],
    ['browseMods', 'case', tr('探索 MOD'), tr('浏览社区与本地储备')],
    [
      'allSaves',
      'book',
      tr('存档与备份'),
      db.backups.length ? tr('查看 ') + db.backups.length + tr(' 份历史备份') : tr('管理独立存档'),
    ],
  ]
  return (
    (typeof selectedDesign === 'function' && selectedDesign()?.surface ? '' : bar(tr('常用操作'))) +
    '<div class="shortcuts">' +
    rows
      .map(
        ([action, img, title, desc]) =>
          `<button data-action="${action}">${typeof selectedDesign === 'function' && (selectedDesign()?.surface || selectedDesign()?.api===4) ? icon(({pack:'plus',case:'mods',book:'saves'})[img]) : '<img alt="" src="' + (typeof shortcutArt==='function' ? shortcutArt(img) : 'scenes/'+img+'.svg') + '" />'}
      <span><strong>${title}</strong><small>${desc}</small></span>${icon('arrow')}</button>`
      )
      .join('') +
    '</div>'
  )
}

function recentActivity() {
  const events = db.events.slice(0, 2)
  if (!events.length) return recentBackup()
  return (
    bar(tr('最近动态'), plain(tr('全部记录'), 'nav', 'history', 'arrow')) +
    '<div class="group activity">' +
    events
      .map(e => {
        const detail = [world(e.worldId)?.name, e.detail && nativeText(e.detail)].filter(Boolean).join(' · ')
        const state =
          e.state === 'ok' ? '' : tag(e.state === 'cancelled' ? tr('已停止') : tr('未完成'), 'warm')
        return (
          '<div><span class="glyph">' +
          icon(e.task === 'backup' || String(e.task).includes('备份') ? 'saves' : 'history') +
          '</span><strong>' +
          esc(tasks[e.task] || nativeText(e.task)) +
          '</strong>' +
          state +
          '<small title="' +
          esc(detail) +
          '">' +
          esc(detail) +
          '</small><small>' +
          time(e.when) +
          '</small></div>'
        )
      })
      .join('') +
    '</div>'
  )
}
function launchPanel(coverClass, state, title, description, actions, pager = '') {
  const elements = {
    'launch.status': '<div class="eyebrow line">' + state + '</div>',
    'launch.title': '<h1 aria-live="polite">' + esc(title) + '</h1>',
    'launch.description': '<p>' + description + '</p>',
    'launch.actions': '<div class="actions">' + actions + '</div>',
    'launch.pager': pager
  }
  const custom = typeof freeLayout === 'function' && freeLayout('launch', elements)
  return custom || '<section class="hero ' + coverClass + '">' + Object.values(elements).join('') + '</section>'
}
function lanShortcuts(id = '') {
  return button(tr('开房或只开服'), 'confirmHost', id, '', 'server') +
    button(tr('加入朋友'), 'joinLan', '', '', 'play')
}
const homeServices = labels([['gameserver','游戏服务'],['gateway','登录服务'],['admin','管理后台']])
function currentEnvironment(w, game) {
  if (!w) {
    const [state, title, sub, action] = gettingStarted(game)
    return launchPanel('intro lake0', icon(game && serverChoices(game.version).length ? 'check' : 'info') +
      esc(state), title, esc(sub), action + button(tr('找回以前的进度'), 'recoverProgress', '', '', 'history') +
        lanShortcuts())
  }
  const s = w.setup
  const { current, status } = controlsFor(w)
  const fault = status === 'fault'
  const retained = status === 'legacy'
  const missingLogin = !live.busy && !fault && !retained && model.entry?.loginReady === false
  return launchPanel(cover(w.cover),
    icon(fault || retained ? 'info' : current ? 'power' : w.pinned ? 'pin' : 'history') +
    (fault
      ? tr('需要检查　/　游戏文件')
      : retained
        ? tr('Steam 旧环境　/　仅保留')
        : current
          ? (live.lan ? tr('正在开服 · 退出自己的游戏不会停服') : tr('当前运行'))
          : w.pinned
            ? tr('已固定')
            : w.lastRun
              ? tr('最近游玩　 /　') + time(w.lastRun)
              : tr('最近创建')),
    w.name,
    (current && !fault ? homeServices
      .map(([name,label]) => label + ' · ' + (live.active?.includes(name) ? tr('运行中') : tr('待确认'))).join('　') + '<br>' : '') +
    (fault
      ? esc(nativeText(w.problem) || tr('游戏文件校验未通过，请先检查资料库中的文件。'))
      : retained
        ? tr('原进度已保留。请创建本地副本，再从 Hub 启动。')
        : missingLogin ? tr('缺少登录组件。请核对安装包，原档已保留。')
        : kinds[mode(s)] +
          ' · ' + esc(serviceVersion(pkg(s.serverId))) +
          '　·　' +
          counts(s) +
          tr(' 个 MOD　·　') +
          (model.saveIds.includes(w.id) ? tr('独立存档') : tr('独立新档'))),
    (current && live.lan && controlsFor(w).primary === 'login' ? '' : play(w)) +
    runningActions(w) +
    (!fault && !retained && (!live.busy || (current && !live.lan)) ?
      button(tr('单机账号'), 'soloAccount', w.id) : '') +
    (!live.busy ? lanShortcuts(w.id) :
      current && live.ready && live.lan ? hot(tr('我的房间 · 邀请朋友'), 'invitations', w.id, 'copy') : '') +
    (fault || retained ? openWorld(w.id) : button(tr('版本与修复'), 'diagnose', w.id, '', 'refresh') + button(tr('环境配置'), 'worldConfig', w.id, '', 'prefs')),
    carousel(w))
}

const homeComponents = {
  'home.storage': () =>
    '<button class="homeStorage" data-action="lib" data-value="space">' + icon('disk') +
    '<span>' + tr('可用 ') + bytes(model.available) + '<small>' + tr('存储空间') +
    '</small></span>' + icon('arrow') + '</button>',
  'home.currentEnvironment': ({ w, game }) => currentEnvironment(w, game),
  'home.shortcuts': ({ w, game }) => w ? frequentActions() : preparationCards(game),
  'home.recentActivity': ({ w }) => w ? recentActivity() :
        (recentBackup() ||
        '<div class="note importHint">' +
          icon('info') +
          ('<span>' + tr('已有游戏环境或好友分享的搭配方案？') + '</span>') +
          plain(tr('更多导入方式'), 'welcome', '', 'arrow') +
          '</div>') + plain(tr('新手与联机指引'), 'guide', '', 'info'),
}
pages.home = () => renderHome(homeComponents, { w: homeWorld(), game: preferredBase() })
