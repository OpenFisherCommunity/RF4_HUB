'use strict'

// A draft overlays the normal renderer. The page remains inert until save or cancel.
const workshop = $('workshop')
let studio = null
const newThemeId = () => 'local-' + crypto.randomUUID()
const designById = id => localDesigns().find(d => d.source.id === id)
function myThemes() {
  const rows = localDesigns().map(({ source, theme, layout }) => {
    const active = !globalThis.RF4_SAFE_THEME && source.id === db.preferences.localTheme
    const art = theme.landscape ? 'url(scenes/' + theme.landscape + '.svg)' : 'linear-gradient(130deg,' +
      theme.colors.base + ',' + theme.colors.accent + ')'
    return `<div class="designRow">
      <button class="designPick" data-action="useDesign" data-value="${source.id}" aria-pressed="${active}">
        <i style="background-image:${art};--mark:${theme.colors.accent}"></i>
        <span><strong>${esc(source.name)}</strong><small>${tr(theme.mode === 'light' ? '浅色' : '深色')} · ${layout || source.flow || source.pages ? tr('自定义布局') : tr('仅外观')}</small></span>
        ${active ? icon('check') : ''}
      </button>
      <div class="actions">${button(tr('编辑'), 'studio', source.id, '', 'palette')}
        ${plain(tr('导出'), 'exportTheme', source.id)}${plain(tr('删除'), 'removeTheme', source.id)}</div>
    </div>`
  })
  return '<section class="group themeBox"><div class="row"><h2>' + tr('我的主题') +
    '</h2>' + button(tr('导入主题') + ' · JSON', 'importTheme', 'json', '', 'download') + '</div>' +
    hint(tr('这里只保存由内置主题微调而来的作品。自由主题由作者维护，请在「自由主题」区预览和应用。')) +
    rows.join('') + '</section>'
}
actions.useDesign = id => {
  const item = designById(id)
  return changeAppearance({ freeTheme: '', localTheme: id, theme: item.source.extends, themeLayout: !!item.layout })
}
actions.exportTheme = async id => {
  if (await post('exportTheme', { id })) toast(tr('主题已导出'))
}
actions.removeTheme = id => {
  const { source } = designById(id)
  ask(tr('删除主题'), hint(esc(source.name)) + hint(tr('只删除这份本地主题。正在使用时将切回内置配色。')), tr('删除'), async () => {
    const localThemes = db.preferences.localThemes.filter(x => x.id !== id)
    const reset = db.preferences.localTheme === id ? { localTheme: '', themeLayout: false } : {}
    if (await changeAppearance({ localThemes, ...reset })) dlg.close()
  }, true)
}
actions.importTheme = async kind => {
  const source = await post('importTheme', { kind })
  if (!source) return
  if (kind === 'bundle' && source.bundle) return previewBundle(source.bundle, true)
  try { HubComposition.compile(source, model.appearance) }
  catch (error) { return errorBox(Error(tr('无法导入主题') + ' · ' + nativeText(error.message))) }
  const copy = db.preferences.localThemes?.some(t => t.id === source.id)
  if (copy) {
    source.id = newThemeId()
    source.name = source.name.slice(0, 35) + ' · ' + tr('副本')
  }
  openStudio(source, false)
}
actions.studioNew = () => actions.studio('', true)
actions.studio = (id, standard) => {
  if (!id && standard !== true && activeFree()) return previewBundle(activeFree().files)
  if (id) return openStudio(structuredClone(designById(id).source), true)
  const template = (!selectedDesign()?.free && selectedDesign()?.source) || { format: 1, extends: palette().id }
  openStudio({ ...structuredClone(template), id: newThemeId(), version: '1.0.0',
    name: (activeFree() ? tr(palettes().find(t => t.id === palette().id).name) : displayThemeName()).slice(0, 35) + ' · ' + tr('副本') }, false)
}
function openStudio(source, editing) {
  if (studio || job) return
  studio = { source, editing, name: source.name, undo: [], prev: { ...ui }, scroll: scrollY }
  workshop.hidden = false
  main.inert = $('sidebar').inert = true
  Object.assign(ui, { page: 'home', filter: 'all', side: 'all', search: '', mods: 'community' })
  window.scrollTo(0, 0)
  paintStudio()
  $('themeName').focus()
  $('themeName').select()
}
function exitStudio() {
  const { prev, scroll, origin } = studio
  studio = appearancePreview = null
  workshop.hidden = true
  workshop.className = ''
  workshop.replaceChildren()
  main.inert = $('sidebar').inert = false
  Object.assign(ui, prev)
  draw()
  window.scrollTo(0, scroll)
  const target = origin ? '[data-action=previewFree][data-value="' + origin + '"]' : '[data-action=studio]'
  main.querySelector(target)?.focus({ preventScroll: true })
}
actions.studioCancel = exitStudio
actions.studioFold = () => {
  workshop.classList.toggle('folded')
  workshop.querySelector(workshop.classList.contains('folded') ? '.foldedOnly' : '.studioHead button').focus()
}
actions.studioUndo = () => {
  if (!studio.undo.length) return
  const source = studio.undo.pop()
  source.name = studio.source.name
  studio.source = source
  paintStudio()
}
actions.studioSave = async copy => {
  const source = structuredClone(studio.source)
  source.name = $('themeName').value.trim()
  if (!source.name) return $('themeName').focus()
  if (copy) {
    source.id = newThemeId()
    if (source.name === designById(studio.source.id).source.name)
      source.name = source.name.slice(0, 35) + ' · ' + tr('副本')
  }
  const { layout } = HubComposition.compile(source, model.appearance)
  const localThemes = [...(db.preferences.localThemes || [])]
  const index = localThemes.findIndex(x => x.id === source.id)
  if (index < 0) localThemes.unshift(source)
  else localThemes[index] = source
  workshop.inert = true
  try {
    if (await changeAppearance({ localThemes, freeTheme: '', localTheme: source.id, theme: source.extends, themeLayout: !!layout })) {
      exitStudio()
      main.querySelector('.designPick[aria-pressed=true]')?.scrollIntoView({ block: 'center' })
      toast(tr('主题已保存并应用'))
    }
  } finally { workshop.inert = false }
}
function editTheme(change) {
  const next = structuredClone(studio.source)
  change(next)
  HubComposition.compile(next, model.appearance)
  studio.undo.push(studio.source)
  if (studio.undo.length > 40) studio.undo.shift()
  studio.source = next
  paintStudio()
}
actions.studioMods = value => {
  ui.mods = value
  paintStudio()
}
function previewStudio() {
  appearancePreview = { ...HubComposition.compile(studio.source, model.appearance), source: studio.source }
  draw()
}
const flowNodes = {
  editor: { title: '创建游戏环境', keys: [] },
  config: { title: '环境配置', keys: ['config', 'installed'] },
  chooser: { title: '选择 MOD', keys: ['chooser', 'collection'] },
  detail: { title: 'MOD 详情', keys: ['detail'] },
  review: { title: '确认变更', keys: ['review'] },
}
function renderFlowSample(node) {
  const packs = ['Lake Notes', 'Weather Glass', 'Fish Atlas', 'Quiet Shore', 'Compass', 'Field Journal']
    .map((name, i) => ({
      id: 'demo-' + i, bytes: 325120 + i * 40960, digest: '—',
      mod: { name, id: 'demo.' + i, version: '1.0.' + i, author: 'RF4 Hub', gameVersion: '4.0.25034',
        description: tr('预览使用示例数据，不会更改环境。'), apiVersion: '1', client: true, server: false },
    }))
  const setup = { frameworkId: 'demo', serverId: 'demo-server', region: 'CN', logLevel: 'Info',
    mods: packs.slice(0, 4).map((p, i) => ({ packageId: p.id, enabled: i !== 2 })) }
  const name = tr('我的湖畔')
  if (node === 'config') return configPanel({ name, setup, id: 'demo' },
    { channel: 'standalone-win64', proof: 'package', version: '4.0.25034' },
    id => packs.find(p => p.id === id) || { kind: 'server', version: 'v0.1.13' })
  const sample = (title, content, action) =>
    '<div class="sampleStage"><div class="sampleDialog" data-scene="' + node + '">' +
    dialogMarkup(title, content, plain(tr('返回修改'), 'close') + hot(action, 'close', '', 'check'))
      .replace('id="dialog-title"', '') + '</div></div>'
  if (node === 'editor') return sample(tr('创建游戏环境'), freeSections('editor', {
    identity: input('envName',tr('环境名称'),name),
    editions: editionRows(setup),
    setup: panel('RF4 4.0.25034',tr('预览使用示例数据，不会更改环境。'),button(tr('选择 MOD'),'close')),
    cover: artPicker(0) + hint(tr('使用独立新档。存档和配置不会与其他环境共用。')),
    options: detailBox(tr('高级设置 · 运行参数'),hint('RF4 4.0.25034'))
  }),tr('检查并预览'))
  if (node === 'chooser') return sample(tr('选择 MOD · ') + name, chooserBody('local', packs.length, 0, '',
    packs.map((p, i) => choiceCard(p, i, setup.mods[i])).join(''), tag(tr('搭配检查通过'))), tr('检查并预览'))
  if (node === 'detail') return sample(packs[0].mod.name, choiceDetails(packs[0]), tr('选择'))
  return sample(tr('确认变更'), previewBody({ proposed: setup, blocks: [], client: ['+ Lake Notes', '+ Weather Glass'],
    server: [], additional: 325120, temporary: 524288, notices: [] }), tr('应用变更'))
}
actions.studioNode = value => selectPreviewPage(value)
function readability(colors) {
  const pairs = [['ink','panel','正文'], ['ink','base','背景'], ['soft','panel','面板'], ['accent','panel','强调色']]
  const weak = pairs.filter(([a,b]) => contrast(colors[a], colors[b]) < 4.5)
  return weak.length ? tr('对比度偏低，请检查：') + weak.map(([, ,label]) => tr(label)).join(' / ') : ''
}
function paintStudio() {
  if (studio.free) return paintFree()
  const scroll = $('studioBody')?.scrollTop || 0
  previewStudio()
  const { theme, source } = appearancePreview
  const styles = labels({ default: '简洁', paper: '暖纸', pill: '胶囊', rounded: '圆润' })
  const choices = list => list.map(t => [t.id, tr(t.name)])
  const scene = theme.mode === 'light'
    ? select('themeScene', tr('湖景插画'), daylight().filter(t=>t.landscape).map(t=>[t.landscape,tr(t.name)]), theme.landscape) : ''
  const color = (key, name) => `<label class="studioColor">${tr(name)}
    <input type="color" data-color="${key}" value="${theme.colors[key]}"></label>`
  workshop.innerHTML = `
    <button class="foldedOnly hot" data-action="studioFold">${icon('palette')}${tr('返回编辑')}</button>
    <div class="studioHead">
      <div class="row"><h2>${tr('主题工坊')}</h2>${plain(tr('全屏预览'), 'studioFold', '', 'layout')}</div>
      ${previewSelector()}
    </div>
    <div id="studioBody">
      <div class="studioSplit">${select('themeBase', tr('配色基础'), choices(palettes()), source.extends)}
      ${select('themeStyle', tr('控件风格'), Object.entries(styles), theme.style)}</div>
      ${scene}
      <div class="studioColors">${color('accent','强调色')}${color('base','背景')}${color('panel','面板')}${color('ink','正文')}</div>
      <output id="contrastWarning" aria-live="polite">${readability(theme.colors)}</output>
    </div>
    <div class="studioFoot">
      ${input('themeName', tr('主题名称'), studio.name)}
      <div class="actions">${plain(tr('取消'), 'studioCancel')}
      <button class="plain" data-action="studioUndo" ${studio.undo.length ? '' : 'disabled'}>${tr('撤销')}</button>
      ${studio.editing ? button(tr('另存为'), 'studioSave', 'copy') : ''}</div>
      ${hot(tr('保存并应用'), 'studioSave', '', 'check')}
    </div>`
  $('studioBody').scrollTop = scroll
  $('themeName').maxLength = 48
  $('themeName').required = true
  for (const button of workshop.querySelectorAll('[data-action=studioSave]')) button.disabled = !studio.name.trim()
}
workshop.addEventListener('input', ({ target }) => {
  if (target.id === 'themeName') {
    studio.name = target.value
    if (target.value.trim() && studio.source.name !== target.value.trim()) {
      studio.source.name = target.value.trim()
      $('paletteName').textContent = studio.source.name
    }
    for (const b of workshop.querySelectorAll('[data-action=studioSave]')) b.disabled = !target.value.trim()
  }
  if (target.dataset.color) {
    const colors = { ...appearancePreview.theme.colors, [target.dataset.color]: target.value }
    document.body.style.setProperty('--' + target.dataset.color, target.value)
    document.body.style.setProperty('--accent-ink', accentInk(colors.accent))
    $('contrastWarning').textContent = readability(colors)
  }
})
workshop.addEventListener('change', ({ target }) => {
  const { value, dataset, id } = target
  if (id === 'themePage') return actions.studioNode(value)
  if (dataset.color) return editTheme(d => { d.colors = { ...d.colors, [dataset.color]: value } })
  if (id === 'themeBase') return editTheme(d => {
    d.extends = value
    delete d.colors
    delete d.style
    delete d.scene
  })
  if (id === 'themeStyle') return editTheme(d => { d.style = value })
  if (id === 'themeScene') return editTheme(d => { d.scene = value })
})
