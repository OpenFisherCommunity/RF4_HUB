'use strict'

// Environment cover IDs are persisted separately; reordering themes must not renumber them.
const coverNames = () => labels(['晨曦', '冰湖', '春雾', '湖畔晨光', '暖纸山居', '晴空蓝湾', '花汀春晓'])
const palettes = () => model.appearance.themes
const daylight = () => palettes().filter(t => t.mode === 'light')
const nightfall = () => palettes().filter(t => t.mode === 'dark')
let appearancePreview = null
function localDesigns() {
  return (db.preferences.localThemes || []).flatMap(source => {
    try { return [{ source, ...HubComposition.compile(source, model.appearance) }] }
    catch { return [] }
  })
}
const selectedDesign = () => appearancePreview || (globalThis.RF4_SAFE_THEME ? null : (typeof activeFree === 'function' && activeFree()) || (db.preferences.localTheme &&
  localDesigns().find(d => d.source.id === db.preferences.localTheme)) || null)
// Native dialogs, recovery and previews never inherit arbitrary app palettes.
const palette = () => {
  const design=selectedDesign()
  if (design && design.api!==4) return design.theme
  return palettes().find(t=>t.id===(design?.source.extends || db.preferences.theme)) || palettes()[0]
}
const displayThemeName = () => selectedDesign()?.theme?.name || tr(palette().name)
const tokens = ['base', 'ink', 'soft', 'accent', 'wash', 'line', 'nav', 'sun', 'panel', 'deep', 'btn', 'inset', 'green', 'warn']

function contrast(a, b) {
  const luminance = hex => hex.slice(1).match(/../g).reduce((sum, pair, i) => {
    const v = parseInt(pair, 16) / 255
    return sum + [0.2126, 0.7152, 0.0722][i] * (v <= .04045 ? v / 12.92 : ((v + .055) / 1.055) ** 2.4)
  }, 0)
  const x = luminance(a), y = luminance(b)
  return (Math.max(x, y) + .05) / (Math.min(x, y) + .05)
}
function accentInk(accent) {
  return contrast(accent, '#ffffff') >= 4.5 ? '#ffffff' : '#10181c'
}
function applyAppearance() {
  const p = db.preferences
  const theme = palette()
  const layout = currentLayout()
  const body = document.body
  const design = selectedDesign()
  const skin = design?.surface
  let parts = $('controlParts')
  if (design?.parts && !parts) {
    parts = document.createElement('style')
    parts.id = 'controlParts'
    document.head.append(parts)
  }
  if (parts && parts.textContent !== (design?.parts || '')) parts.textContent = design?.parts || ''
  body.dataset.surface = skin?.texture || ''
  for (const key of ['edge','density','type']) body.dataset[key] = skin?.[key] || ''
  for (const key of ['radius','button']) body.style.setProperty('--ui-' + key,skin ? skin[key] + 'px' : '')
  body.dataset.effect = design?.effect || 'none'
  // All stock palettes share one flow. An app may own a frame while its
  // native fallback uses these colors; don't drop the frame on live updates.
  body.className = [
    body.classList.contains('guestActive') ? 'guestActive' : '',
    design?.free && design.api!==4 ? 'freeTheme' : '', skin ? 'authored' : '',
    theme.id, theme.mode, 'style-' + theme.style, 'nav-' + layout.navigation,
    p.reducedMotion ? 'reduced' : '', p.compact ? 'compact' : '',
  ].join(' ')
  for (const [key, value] of Object.entries(HubComposition.flow(theme.flow))) body.dataset[key] = value
  for (const token of tokens) body.style.setProperty('--' + token, theme.colors[token] || '')
  body.style.setProperty('--accent-ink', accentInk(theme.colors.accent))
  body.style.setProperty('--landscape', theme.landscape ? (typeof sceneThumb==='function' ? sceneThumb(theme.landscape) : 'url("scenes/' + theme.landscape + '.svg")') : '')
  if ($('paletteName')) $('paletteName').textContent = displayThemeName()
  for (const el of main.querySelectorAll('[data-action="palette"],[data-action="layout"]'))
    el.setAttribute('aria-pressed', el.dataset.value === (el.dataset.action === 'palette' ? (selectedDesign() ? '' : theme.id) : layout.id))
  for (const el of main.querySelectorAll('[data-action="preference"]'))
    el.setAttribute('aria-checked', !!p[el.dataset.value])
}

function colorButton(theme, css, content = '') {
  const name = esc(tr(theme.name))
  const style = ['sky', 'water', 'swatch'].filter(k => theme.chips[k]).map(k => '--' + k + ':' + theme.chips[k]).join(';')
  return `<button type="button" data-action="palette" data-value="${theme.id}" class="${css}" style="${style}"
    title="${name}" aria-label="${name}" aria-pressed="${!selectedDesign() && theme.id === palette().id}">${content}</button>`
}
function paletteBar() {
  return (
    '<div class="paletteBar" role="group" aria-label="' +
    tr('快速换色') +
    '">' +
    ('<button data-action="nav" data-value="prefs" class="paletteName" aria-label="' +
      tr('主题与外观') +
      '" title="' +
      tr('主题与外观') +
      '">') +
    icon('palette') +
    '<span id="paletteName">' +
    esc(displayThemeName()) +
    '</span></button>' +
    palettes().map(t => colorButton(t, 'dot')).join('') +
    '</div>'
  )
}

// Preview immediately; keep the bridge single-flight and roll back a failed save.
let savingPreferences = null
async function savePreference(key, value) {
  if (job || db.preferences[key] === value) return
  const before = db.preferences
  db.preferences = { ...before, [key]: value }
  applyAppearance()
  try {
    savingPreferences = post('settings', { prefs: db.preferences })
    await savingPreferences
  } catch (err) {
    db.preferences = before
    applyAppearance()
    if (key === 'keepBackups' && $('keep')) $('keep').value = String(before.keepBackups || 10)
    errorBox(err)
  } finally {
    savingPreferences = null
  }
}
async function changeAppearance(changes) {
  if (job || savingPreferences) return false
  const prefs = { ...db.preferences, ...changes }
  try {
    savingPreferences = post('settings', { prefs })
    await savingPreferences
    db.preferences = prefs
    if (Object.hasOwn(changes,'freeTheme')) window.RF4_SAFE_THEME=false
    if (!appearancePreview) draw()
    else applyAppearance()
    return true
  } finally { savingPreferences = null }
}
actions.palette = theme => ThemeHost.switchStock(theme)
actions.preference = key => key === 'reducedMotion' && selectedDesign()?.api === 3
  ? changeAppearance({ reducedMotion: !db.preferences.reducedMotion })
  : savePreference(key, !db.preferences[key])
actions.prefsTab = key => go('prefs', ui.id, key)
document.addEventListener('change', async e => {
  if (ui.page !== 'prefs' || e.target.id !== 'keep' || !main.contains(e.target)) return
  const limit = Number(e.target.value)
  while (savingPreferences) await savingPreferences.catch(() => {})
  await savePreference('keepBackups', limit)
})

function themeCover(t) {
  if (t.landscape) return 'url(scenes/' + t.landscape + '.svg)'
  const image = t.cover ?? 0
  return 'linear-gradient(0deg,' + t.colors.base + 'bc,' + t.colors.accent + '18),url(lake' + image + '.webp)'
}
function appearancePage() {
  const cards = palettes()
    .map(t =>
      colorButton(
        t,
        'themeCard',
        `<span class="themeArt" style="background-image:${themeCover(t)}"><span class="selectedMark">${icon('check')}</span></span>
    <span class="themeCaption"><span><strong>${esc(tr(t.name))}</strong><small>${esc(tr(t.caption))}</small></span>
    <span class="chips"><i></i><i></i><i></i></span></span>`
      )
    )
    .join('')
  const switches = [
    ['compact', 'layout', tr('紧凑侧栏'), tr('仅显示图标，为内容留出更多空间')],
    ['reducedMotion', 'spark', tr('减少动效'), tr('关闭切换和悬停动画')],
    ['advanced', 'code', tr('显示技术信息'), tr('在 MOD 详情中显示标识和版本信息')],
  ]
    .map(
      ([key, ic, title, desc]) =>
        `<button class="switchRow" role="switch" data-action="preference" data-value="${key}"
       aria-checked="${!!db.preferences[key]}"><span class="glyph">${icon(ic)}</span>
       <span><strong>${title}</strong><small>${desc}</small></span><i></i></button>`
    )
    .join('')
  const recovery = globalThis.RF4_SAFE_THEME && !appearancePreview
    ? note(tr('本次临时使用内置界面。选择主题即可保存为下次启动的外观。')) : ''
  return recovery + freeSections('appearance', {
    stock: '<section class="group themeBox"><div class="row"><h2>' +
    tr('内置主题') +
    '</h2><div class="actions">' +
    hot(tr('主题工坊'), 'studioNew', '', 'palette') + '</div></div>' +
    '<div class="themeGrid">' +
    cards +
    '</div></section>',
    gallery: freeGallery(),
    personal: myThemes(),
    options: ('<section class="group themeBox"><h2>' + tr('显示偏好') + '</h2>') +
    switches +
    '</section>'
  })
}

pages.prefs = () => {
  if (ui.tab === 'free-library') return freeLibrary()
  const pane = ['storage', 'help'].includes(ui.tab) ? ui.tab : 'appearance'
  const menu = [
    ['appearance', 'palette', tr('主题与外观')],
    ['storage', 'disk', tr('存储与备份')],
    ['help', 'info', tr('帮助与关于')],
  ]
  const nav =
    '<div class="prefsNav">' +
    menu
      .map(([key, ic, label]) => button(label, 'prefsTab', key, key === pane ? 'active' : 'plain', ic))
      .join('') +
    '</div>'
  if (pane === 'appearance') return nav + appearancePage()
  if (pane === 'storage')
    return nav + freeSections('storage', {
      location: bar(tr('资料位置')) + locationPanel(),
      backups: bar(tr('备份提醒')) + group(backupPreference() + button(tr('查看存储空间'), 'lib', 'space', '', 'disk'))
    })
  const w = lanGames(ui.id || homeWorld()?.id)[0]
  return nav + freeSections('help', {
    project: bar(tr('新手与联机指引'), link(tr('打开完整指引'), 'compatibility')) +
    panel(tr('单机游玩'), tr('选择游戏目录，安装匹配的服务包，创建环境后点击「启动游戏」。'),
      plain(tr('返回首页'), 'nav', 'home', 'home'), 'camp') +
    panel(tr('加入朋友'), tr('无需创建环境或开服。粘贴邀请，选择 rf4_x64.exe，再用玩家账号登录。'),
      hot(tr('加入朋友'), 'joinLan', '', 'play'), 'beacon') +
    panel(tr('作为房主'), tr('先选择纯净环境。开服后在管理后台创建玩家账号，管理员账号不能进入游戏。') +
      (w ? ' · ' + esc(w.name) : ''),
      w ? button(tr('开启局域网服务'), 'confirmHost', w.id, '', 'server') : plain(tr('返回首页'), 'nav', 'home', 'home'), 'boat') +
    updatePanel() +
    bar(tr('社区项目'), plain(tr('使用帮助'), 'welcome', '', 'info')) +
    panel(
      'OpenFisherCommunity',
      tr('仅用于单机和可信局域网。游戏客户端由玩家自行提供。'),
      link(tr('模拟器'), 'ss') + link('OFCM', 'ofcm'),
      'boat'
    ),
    notice: note(
      tr(
        'RF4 Hub 统一负责登录与本地服务。首次启动可能请求配置本机证书和 Hosts。切换环境前，请先在游戏内保存并退出，再点击「关闭环境」。'
      )
    )
  })
}
