'use strict'
const ui = {
  page: 'home',
  id: '',
  tab: 'overview',
  filter: 'all',
  mods: 'community',
  search: '',
  side: 'all',
  lib: 'base',
  pick: null,
  quick: null,
}
let model,
  db,
  live,
  job,
  seq = 0,
  retry,
  draft,
  chosenBackup,
  lastFocus,
  messageTimer
const $ = id => document.getElementById(id)
const dlg = $('dialog'),
  wait = $('working'),
  main = $('main')
const actions = {},
  pending = new Map(),
  pages = {}
const esc = value =>
  String(value ?? '').replace(
    /[&<>"']/g,
    c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' })[c]
  )
const pkg = id => db.packages.find(p => p.id === id) || plannedPack(id),
  base = id => db.bases.find(b => b.id === id)
const world = (id = ui.id) => db.worlds.find(w => w.id === id)
const active = () =>
  db.worlds
    .filter(x => !x.archived)
    .sort(
      (a, b) =>
        Number(b.pinned) - Number(a.pinned) || (b.lastRun || b.created).localeCompare(a.lastRun || a.created)
    )
const standalone = b => b?.channel === 'standalone-win64' && b.proof === 'package'
const channelName = b => (standalone(b) ? tr('本地游戏') : tr('旧版资源'))
const usableBase = b => b?.healthy && standalone(b)
const localBase = version => db.bases.find(b => usableBase(b) && (!version || b.version === version))
const supportedOfcmApis = () => model.ofcm.supportedApis || [model.ofcm.api]
const findPack = (kind, version) =>
  db.packages.filter(p => p.kind === kind && (!version || p.gameVersion === version))
function clientComponent(version) {
  return findPack('framework', version).filter(p => supportedOfcmApis().includes(p.version))
    .sort((a, b) => b.version.localeCompare(a.version, 'en', { numeric:true }))[0]?.id || '@client'
}
const previewServer = tag => tag?.startsWith('preview-')
const servers = version =>
  [...findPack('server', version), ...findPack('enhanced', version)].sort(
    (a, b) =>
      Number(previewServer(a.version)) - Number(previewServer(b.version)) ||
      Number(a.kind === 'enhanced') - Number(b.kind === 'enhanced') ||
      b.version.localeCompare(a.version, 'en', { numeric: true })
  )
const preferredBase = () =>
  db.bases.find(b => usableBase(b) && findPack('server', b.version).length) ||
  db.bases.find(b => usableBase(b) && servers(b.version).length) ||
  localBase()
const serverTitle = p => (p.kind === 'server' ? tr('纯净版 ') : tr('MOD 增强版 ')) + p.version.split('+')[0]
const serverHint = r => model.serverSources?.find(p => p.tag === r?.tag)
const orderedReleases = version => db.releases.filter(r => r.gameVersion === version)
  .sort((a,b) => Number(serverHint(b)?.kind === 'candidate') - Number(serverHint(a)?.kind === 'candidate'))
const matchingRelease = version => orderedReleases(version).find(r => !previewServer(r.tag))
const canPlayLocal = w => standalone(base(w.setup.baseId))
const latest = () => {
  // Pins order the list. They must not hijack a deliberate selection or hide a fault.
  const rows = db.worlds.filter(w => !w.archived).sort((a,b) =>
    (b.lastRun || '').localeCompare(a.lastRun || '') || b.created.localeCompare(a.created))
  return (
    (live.worldId && world(live.worldId)) ||
    rows.find(w => w.id === db.selectedWorldId) ||
    rows.find(w => !w.problem && usableBase(base(w.setup.baseId))) ||
    rows.find(canPlayLocal) ||
    rows[0]
  )
}
const mode = s => (s.frameworkId ? 1 : 0) + (pkg(s.serverId)?.kind === 'enhanced' ? 2 : 0)
const kinds = labels(['双端纯净版', '客户端 MOD 增强版', '服务端 MOD 增强版', '双端 MOD 增强版'])
const sketches = ['camp', 'lantern', 'beacon', 'bridge']
const titles = labels({
  home: '首页',
  worlds: '我的环境',
  mods: 'MOD 中心',
  saves: '存档与备份',
  library: '资料库',
  history: '任务与记录',
  prefs: '设置与帮助',
  world: '环境详情',
})
const counts = s => s.mods.filter(m => m.enabled).length
const time = (value, seconds = false) =>
  value
    ? new Date(value).toLocaleString(locale(), {
        month: 'short',
        day: 'numeric',
        hour: '2-digit',
        minute: '2-digit',
        second: seconds ? '2-digit' : undefined,
        hourCycle: 'h23',
      })
    : tr('暂无记录')
function bytes(n) {
  if (!Number.isFinite(n)) return tr('待估算')
  if (!n) return '0 B'
  let units = ['B', 'KiB', 'MiB', 'GiB', 'TiB'],
    k = Math.max(0, Math.min(4, Math.floor(Math.log(Math.abs(n)) / Math.log(1024))))
  return (n / 1024 ** k).toLocaleString(locale(), { maximumFractionDigits: k > 2 ? 2 : 1 }) + ' ' + units[k]
}

const icons = {
  search: 'M17 10a7 7 0 1 1-14 0 7 7 0 1 1 14 0M15 15l6 6',
  palette: 'M12 3a9 9 0 0 0 0 18c3 0 1-4 4-4h1a5 5 0 0 0 5-5c0-5-5-9-10-9M7 12v.5M10 8v.5M15 8v.5M18 12v.5',
  layout: 'M3 4h18v16H3zM10 4v16',
  spark: 'M10 3Q10 12 2 12 10 12 10 21 10 12 18 12 10 12 10 3M19 2v6M16 5h6',
  code: 'M7 7l-5 5 5 5m10-10 5 5-5 5M14 3l-4 18',
  power: 'M12 2v10M7 5a9 9 0 1 0 10 0',
  home: 'M3 10 12 3l9 7v11h-7v-7h-4v7H3Z',
  worlds: 'M3 4h7v7H3zM14 4h7v7h-7zM3 15h7v6H3zM14 15h7v6h-7z',
  mods: 'M12 2 2 7l10 5 10-5zM2 12l10 5 10-5M2 17l10 5 10-5',
  saves: 'M3 4h18v5H3zM5 9v12h14V9M10 13h4',
  library: 'M3 4v16M8 4v16M13 4v16M17 5l4 14',
  history: 'M4 12a8 8 0 1 0 2-5L3 10m0-6v6h6m3-3v5l3 2',
  download: 'M12 3v12m-5-5 5 5 5-5M4 16v5h16v-5',
  prefs:
    'M10 2h4l.7 3 2 .9 3-1 2 3.4-2.3 2V14l2.3 2-2 3.2-3-.9-2 .9L14 22h-4l-.7-2.8-2-.9-3 .9-2-3.2 2.3-2v-3.7l-2.3-2 2-3.4 3 1 2-.9zM15.5 12a3.5 3.5 0 1 1-7 0 3.5 3.5 0 1 1 7 0',
  plus: 'M5 12h14M12 5v14',
  arrow: 'M5 12h14m-6-6 6 6-6 6',
  play: 'M6 4 20 12 6 20Z',
  close: 'M6 6l12 12M6 18 18 6',
  back: 'M5 12h14m-8-6-6 6 6 6',
  folder: 'M3 6h7l2 3h9v11H3ZM4 13h16',
  check: 'M4 13l5 5L20 6',
  refresh: 'M4 11a8 8 0 0 1 14-5l2 3M20 4v5h-5M20 13a8 8 0 0 1-14 5l-2-3M4 20v-5h5',
  more: 'M5 12h.5M12 12h.5M19 12h.5',
  pin: 'm6 4 13 0-3 4v5l3 3H5l3-3V8ZM12 16v6',
  copy: 'M9 8h12v13H9zM15 5V3H3v13h3',
  export: 'M12 3v12M7 8l5-5 5 5M4 14v7h16v-7',
  external: 'M10 4H4v16h16v-6M12 12l8-8M14 4h6v6',
  server: 'M3 4h18v6H3zM3 14h18v6H3zM6 7h2M6 17h2',
  disk: 'M3 13l3-9h12l3 9v7H3zM3 13h18M16 16h2',
  info: 'M12 21a9 9 0 1 0 0-18 9 9 0 0 0 0 18ZM12 11v5M12 7v.5',
}
const icon = k =>
  '<svg class="icon" aria-hidden="true" viewBox="0 0 24 24" fill="' +
  (k === 'play' ? 'currentColor' : 'none') +
  '" stroke="currentColor" stroke-width="' +
  (k === 'more' ? 3.5 : 1.75) +
  '" stroke-linecap="round" stroke-linejoin="round"><path d="' +
  icons[k] +
  '"/></svg>'
const button = (text, action, value = '', style = '', ic = '') =>
  '<button type="button" class="' +
  style +
  '" data-action="' +
  action +
  '" data-value="' +
  esc(value) +
  '">' +
  (ic ? icon(ic) : '') +
  esc(text) +
  '</button>'
const hot = (t, a, v, i) => button(t, a, v, 'hot', i)
const plain = (t, a, v, i) => button(t, a, v, 'plain', i)
const link = (t, kind, id) => plain(t, 'open', kind + '|' + (id || ''), 'external')
const tag = (label, tone = 'good') => '<span class="tag ' + tone + '">' + esc(label) + '</span>'
const bar = (title, content = '') =>
  '<div class="row bar"><h2>' + esc(title) + '</h2><div class="actions">' + content + '</div></div>'
const panel = (title, sub = '', actions = '', art = '', extra = '') =>
  '<section class="panel row ' +
  (art ? 'art ' + art : '') +
  '"><div class="body"><h3>' +
  title +
  '</h3>' +
  (sub ? '<p>' + sub + '</p>' : '') +
  extra +
  '</div><div class="actions">' +
  actions +
  '</div></section>'
const note = (s, tone = '') => '<div class="note ' + tone + '">' + icon('info') + '<div>' + s + '</div></div>'
const hint = t => '<p class="hint">' + esc(t) + '</p>'
const line = (label, v) => '<div class="pair"><span>' + esc(label) + '</span><span>' + v + '</span></div>'
const group = html => '<div class="group">' + html + '</div>'
const empty = (title, sub, extra = '', art = 'boat') =>
  '<div class="empty art ' +
  art +
  '"><h3>' +
  esc(title) +
  '</h3>' +
  hint(sub) +
  '<div class="actions">' +
  extra +
  '</div></div>'
const input = (id, title, value = '', placeholder = '') =>
  '<label class="field">' +
  esc(title) +
  '<input id="' +
  id +
  '" maxlength="80" placeholder="' +
  esc(placeholder) +
  '" value="' +
  esc(value) +
  '"></label>'
const select = (id, title, list, selected) =>
  '<label class="field">' +
  esc(title) +
  '<select id="' +
  id +
  '">' +
  list
    .map(
      ([k, x]) =>
        '<option value="' + esc(k) + '" ' + (k === selected ? 'selected' : '') + '>' + esc(x) + '</option>'
    )
    .join('') +
  '</select></label>'
const tick = (id, title, checked = false) =>
  '<label class="check"><input id="' +
  id +
  '" type="checkbox" ' +
  (checked ? 'checked' : '') +
  '>' +
  esc(title) +
  '</label>'
const tabs = (action, items, key) =>
  '<div class="tabs">' +
  items.map(([id, label]) => button(label, action, id, id === key ? 'active' : 'plain')).join('') +
  '</div>'
const detailBox = (label, html) => '<details><summary>' + esc(label) + '</summary>' + html + '</details>'
const cancel = () => plain(tr('取消'), 'close')
const openWorld = id => button(tr('管理环境'), 'world', id)
const removeBtn = (t, a, v) => button(t, a, v, 'danger')

function dialogMarkup(title, body, buttons, closeAction = 'close') {
  return (
    '<header><h2 id="dialog-title">' +
    esc(title) +
    ('</h2><button type="button" class="plain" aria-label="' + tr('关闭') + '" data-action="' + closeAction + '">') +
    icon('close') +
    '</button></header><div class="dialogBody">' +
    body +
    '</div>' +
    (buttons ? '<footer class="actions">' + buttons + '</footer>' : '')
  )
}
function popup(title, body, buttons = '', wide = false, scene = '', back = null) {
  if (!dlg.open) lastFocus = document.activeElement
  dlg.className = wide ? 'wide' : ''
  dlg.dataset.scene = scene
  dlg.oncancel = back ? event => { event.preventDefault(); back() } : null
  actions.dialogBack = back || actions.close
  dlg.innerHTML = dialogMarkup(title, body, buttons, back ? 'dialogBack' : 'close')
  if (scene) dlg.querySelector('header h2').insertAdjacentHTML('afterend', flowPalette())
  if (!dlg.open) dlg.showModal()
  dlg.querySelector('.dialogBody').scrollTop = 0
  ;(dlg.querySelector('.dialogBody input:not([type="checkbox"]),.dialogBody select') || dlg.querySelector('button')).focus()
}
function toast(text) {
  clearTimeout(messageTimer)
  $('toast').textContent = text
  messageTimer = setTimeout(() => ($('toast').textContent = ''), 3300)
}
function progress({ stage, done, total, item }) {
  $('phase').textContent = nativeText(stage)
  const meter = $('meter')
  if (total) {
    meter.max = total
    meter.value = done
  } else meter.removeAttribute('value')
  $('meterLabel').textContent = total
    ? bytes(done) + ' / ' + bytes(total) + '　' + Math.floor((100 * done) / total) + '%'
    : ''
  $('item').textContent = item || ''
}
function go(page, id = ui.id, tab = 'overview') {
  dlg.close()
  if (page !== 'saves') ui.transfer = null
  Object.assign(ui, { page, id, tab, search: '' })
  ThemeHost.follow(page,id,tab)
  draw()
  window.scrollTo(0, 0)
  main.focus({ preventScroll: true })
}

function spaceWarning(required) {
  const missing = required + model.reserve - model.available + 1
  return missing > 0
    ? note(
        tr('还需释放 ') +
          bytes(missing) +
          tr('，已计入 ') +
          bytes(model.reserve) +
          tr(' 预留空间。') +
          plain(tr('存储空间'), 'lib', 'space', 'arrow'),
        'warning'
      )
    : ''
}
const tasks = labels({
  controller: '核对本机服务状态',
  compactAssets: '整理共享资源',
  measure: '核算资料库空间',
  plan: '正在匹配组件与发布包',
  enqueue: '加入等待队列',
  dequeue: '取消等待',
  scan: '检查游戏文件',
  firstPlayPlan: '检查单机所需文件',
  firstPlay: '准备单机游戏',
  relinkScan: '重新定位原游戏',
  inspectServer: '检查本地服务包',
  rescan: '重新检查目录',
  base: '导入游戏文件',
  relink: '验证原游戏目录',
  register: '登记外部目录',
  verifyBase: '校验游戏文件',
  changeStorage: '更改存放方式',
  optimize: '优化资源复用',
  refresh: '检查服务端更新',
  community: '更新社区名录',
  modAssets: '查找发布包',
  acquireMod: '下载并校验 MOD',
  server: '导入社区完整包',
  framework: '准备客户端 MOD 增强版',
  mod: '导入 MOD',
  build: '准备服务端 MOD 增强版',
  download: '下载并核对完整包',
  create: '准备游戏环境',
  edit: '保存环境资料',
  apply: '应用搭配',
  undo: '恢复历史搭配',
  start: '准备启动',
  stop: '关闭环境',
  login: '打开 RF4 Hub 登录窗口',
  verify: '完整检查环境',
  backup: '备份进度',
  transferPlayers: '读取角色',
  previewTransfer: '检查迁移兼容性',
  applyTransfer: '迁移存档',
  checkBackup: '校验存档',
  removeWorld: '保留备份并移除环境',
  removeBackup: '移除备份',
  release: '移除闲置组件',
  forget: '移除外部登记',
  settings: '保存偏好',
  installHub: '更新 Hub',
  revisions: '检查增强版本',
  buildClient: '构建客户端',
  buildServer: '构建服务端',
  clear: '清理下载缓存',
  removeSnapshot: '移除配置快照',
  repair: '修复受管文件',
})
async function run(action, args = {}, after = null) {
  if (job) return
  const start = performance.now()
  const title =
    action === 'acquireMod' && args.asset?.bundledCommit
      ? tr('提取并校验随附示例')
      : tasks[action] || tr('正在处理')
  const id = String(seq + 1)
  job = { action, id }
  wait.innerHTML =
    '<h2 id="job-title">' +
    esc(title) +
    ('</h2><p id="phase" aria-live="polite">' +
      tr('准备中…') +
      '</p><progress id="meter"></progress><div class="row"><small id="meterLabel"></small><small id="elapsed"></small></div><p id="item"></p><footer class="actions">') +
    plain(
      action === 'build' ? tr('本步骤后停止') : action === 'download' ? tr('暂停下载') : tr('取消任务'),
      'cancel'
    ) +
    '</footer>'
  wait.showModal()
  const timer = setInterval(
    () => ($('elapsed').textContent = Math.floor((performance.now() - start) / 1000) + tr(' 秒')),
    1000
  )
  try {
    const result = await post(action, args)
    await reload()
    dlg.close()
    wait.close()
    // A completed import can immediately start the next local check. Do not
    // leave its predecessor holding the job slot or writing to the new timer.
    clearInterval(timer)
    job = null
    draw()
    if (after) await after(result)
    else toast(title + tr(' · 已完成'))
  } catch (error) {
    wait.close()
    try {
      await reload()
      draw()
    } catch {}
    if (action === 'firstPlay' || action === 'firstPlayPlan' ||
        (action === 'server' && after === actions.quickRetry) || (action === 'scan' && args.quick)) {
      return quickFailure(action, args, error)
    }
    if (action === 'download' && error.message.includes('任务已停止')) {
      go('history')
      toast(tr('已停止下载。再次安装同一版本时会优先续传。'))
      return
    }
    if (draft && ['plan', 'create', 'apply', 'enqueue'].includes(action)) {
      retry = previewSetup
      popup(
        title + tr('未完成'),
        note(esc(nativeText(error.message)), 'warning') +
          hint(tr('已保留本次选择。重试时会重新检查已准备好的组件。')),
        plain(tr('关闭'), 'close') + button(tr('返回修改'), 'draftBack') + hot(tr('重新检查'), 'retry')
      )
      return
    }
    retry = () => run(action, args, after)
    popup(
      title + tr('未完成'),
      note(esc(nativeText(error.message)), 'warning') +
        hint(
          action === 'download'
            ? tr('重新下载会优先接着上次的进度。也可以在资料库选择原始 ZIP。')
            : tr('你可以返回检查选择的环境和来源。')
        ),
      plain(tr('关闭'), 'close') +
        (error.message.includes('存储空间不足') ? button(tr('存储空间'), 'lib', 'space') : '') +
        (!args.asset?.bundledCommit && ['modAssets', 'acquireMod'].includes(action)
          ? link(tr('作者仓库'), 'community', args.id) + button(tr('导入本地包'), 'importListing')
          : '') +
        (['build','buildClient','buildServer'].includes(action) ? link(tr('查看构建日志'), 'reports') : '') +
        ([
          'download',
          'installHub',
          'refresh',
          'community',
          'modAssets',
          'acquireMod',
          'verify',
          'checkBackup',
          'verifyBase',
          'changeStorage',
          'base',
          'build', 'buildClient', 'buildServer', 'revisions',
          'scan',
        ].includes(action)
          ? hot(tr('重试'), 'retry')
          : '')
    )
  } finally {
    clearInterval(timer)
    if (job?.id === id) {
      wait.close()
      job = null
    }
  }
}
function ask(title, body, yes, callback, destructive = false, back) {
  actions.askBack = back || actions.close
  actions.accept = callback
  popup(
    title,
    body,
    (typeof back === 'function' ? plain(tr('返回'), 'askBack') : cancel()) +
      (destructive ? removeBtn(yes, 'accept') : hot(yes, 'accept'))
  )
}
function errorBox(error) {
  if (wait.open) wait.close()
  popup(tr('需要处理'), note(esc(nativeText(error.message)), 'warning'), button(tr('知道了'), 'close'))
}
function lanGames(preferred = homeWorld()?.id) {
  if (live.busy) return []
  return db.worlds.filter(w => !w.archived && !w.problem && usableBase(base(w.setup.baseId)) &&
    controlsFor(w)?.status === 'idle' && !needsModReview(w) && !w.setup.frameworkId &&
    pkg(w.setup.serverId)?.kind === 'server' && !w.setup.mods.some(m => m.enabled))
    .sort((a,b) => Number(b.id === preferred) - Number(a.id === preferred) ||
      (b.lastRun || '').localeCompare(a.lastRun || '') || b.created.localeCompare(a.created))
}

function confirmLan(preferred) {
  if (live.busy) return popup(tr('作为房主'), hint(tr('请先关闭当前环境、游戏或登录窗口。')), cancel())
  const games = lanGames(preferred || homeWorld()?.id)
  if (!games.length) return popup(tr('作为房主'),
    hint(tr('没有可开房的纯净档。可以另建纯净档，现有存档和 MOD 会保留。')) +
    hint(tr('建好后回到首页，再确认开启局域网。')),
    cancel() + hot(tr('准备纯净版'), 'prepareLan', '', 'plus'))
  const selected = games[0]
  popup(tr('作为房主'),
    select('lanGame', tr('本次共享的存档'), games.map(w => [w.id, w.name + ' · ' + pkg(w.setup.serverId).version]), selected.id) +
    hint(tr('仅在可信局域网使用。本次将监听所有 IPv4 网卡的 443 和 9341 端口，停用默认玩家密码和自助注册。关闭环境即可停止共享。')) +
    hint(tr('请在管理后台为每位玩家单独建号。')),
    cancel() + hot(tr('开启局域网服务'), 'hostLan', selected.id, 'server'))
  $('lanGame').onchange = () => { dlg.querySelector('[data-action=hostLan]').dataset.value = $('lanGame').value }
}

Object.assign(actions, {
  guide: id => go('prefs', id || homeWorld()?.id || '', 'help'),
  joinLan: () => live.busy ? popup(tr('加入朋友'), hint(tr('请先关闭当前环境、游戏或登录窗口。')), cancel()) : popup(tr('加入朋友'),
    hint(tr('无需创建环境或开服。粘贴邀请，选择 rf4_x64.exe，再用玩家账号登录。')) +
    hint(tr('只接受可信房主的邀请。留空可在登录窗口手动输入地址。')) +
    input('lanInvite', tr('局域网邀请'), '', '192.168.1.20:443|…'),
    cancel() + hot(tr('打开登录窗口'), 'openGuest', '', 'play')),
  openGuest: () => run('joinLan', { invitation: $('lanInvite').value.trim() }, () => toast(tr('请在登录窗口使用玩家账号登录。'))),
  invitations: async id => {
    const invites = await post('lanInvitations', { id })
    popup(tr('局域网邀请'),
      hint(tr('在管理后台为每位玩家建号。点击与朋友同一网络的地址复制邀请，房主也用玩家账号登录。')) +
      (invites.length ? invites.map(value => button(value.split('|')[0], 'copyInvite', value, '', 'copy')).join('') :
        note(tr('未找到局域网地址，请检查网络连接。'), 'warning')),
      plain(tr('返回首页'), 'close') + hot(tr('服务状态'), 'controller', id, 'server'))
  },
  copyInvite: async value => {
    await post('copyFeedback', { feedback: value })
    toast(tr('已复制局域网邀请'))
  },
  confirmHost: confirmLan,
  prepareLan: () => {
    if (live.busy || lanGames().length) return confirmLan()
    const game = preferredBase()
    if (!game) return actions.scan()
    const stock = serverChoices(game.version).find(p => p.kind === 'server' && !previewServer(p.version))
    return compose({ setup: { ...suggest(game), serverId: stock?.id || '' } })
  },
  hostLan: id => {
    if ($('lanGame')?.value !== id || !lanGames().some(w => w.id === id)) return confirmLan()
    return run('hostLan', { id }, () => {
      go('home', id)
      return actions.invitations(id)
    })
  },
  close: () => dlg.close(),
  nav: p => {
    ui.tab = 'overview'
    if (p === 'mods') return actions.browseMods()
    if (p === 'library' && ui.lib === 'space') return library('space')
    if (p === 'worlds') ui.filter = 'all'
    go(p)
  },
  world: id => go('world', id),
  retry: () => retry?.(),
  cancel: async () => {
    await post('cancel')
    $('phase').textContent = tr('正在等待安全停止…')
  },
  open: v => {
    const [kind, id] = v.split('|')
    return post('open', { kind, id })
  },
  folder: id => post('open', { kind: 'world', id }),
})
const pick = kind => post('pick', { kind })
wait.addEventListener('cancel', e => {
  e.preventDefault()
  actions.cancel()
})
document.addEventListener('click', async event => {
  const el = event.target.closest('button[data-action]')
  if (!el || el.disabled) return
  const fn = actions[el.dataset.action]
  if (!fn) {
    errorBox(new Error(tr('未找到操作入口。')))
    return
  }
  try {
    while (savingPreferences) await savingPreferences.catch(() => {})
    if (!el.isConnected || (dlg.open && !dlg.contains(el))) return
    await fn(el.dataset.value || '', el)
  } catch (e) {
    errorBox(e)
  }
})
