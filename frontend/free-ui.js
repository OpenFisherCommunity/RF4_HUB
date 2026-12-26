'use strict'

const bundledThemes = () => model.themeBundles || []
const freeRecords = () => db.preferences.freeThemes || []
const designCache = new WeakMap()
function freeCatalog() {
  const list = [...bundledThemes(), ...freeRecords().map(x => x.files).filter(Boolean)]
  const result = new Map()
  for (const files of list) {
    try {
      let item = designCache.get(files)
      if (!item) {
        item = FreeTheme.compile(files, model.appearance)
        designCache.set(files, item)
      }
      result.set(item.source.id, item)
    } catch { /* Corrupt packages cannot block stock settings. */ }
  }
  return result
}
function activeFree() {
  return db.preferences.freeTheme && freeCatalog().get(db.preferences.freeTheme)
}
function freeLayout(page, components) {
  const design = selectedDesign()
  const root = design?.trees?.[page]
  if (!root || pageDisabled(design,page)) return ''
  const drawNode = node => {
    if (node.kind === 'art') return design.values.artwork === false ? '' :
      '<div class="ffPicture" data-shape="' + node.variant + '" style="' + node.style + '">' + design.assets[node.name] + '</div>'
    if (node.kind !== 'slot') {
      const columns = node.columns?.map(n => 'minmax(0,' + n + 'fr)').join(' ') || 'minmax(0,1fr)'
      return '<div class="ffGroup ff-' + node.kind + '" data-collapse="' + node.collapse + '" style="--tracks:' + columns + ';' + node.style + '">' +
        node.children.map(drawNode).join('') + '</div>'
    }
    const variant = (node.name === 'mods.results' && design.values.catalog) ||
      (node.name === 'worlds.items' && design.values.worlds) || node.variant
    let content = components[node.name]
    if (typeof content !== 'string') throw Error(node.name)
    if (node.name === 'home.currentEnvironment' && design.art && design.values.artwork !== false)
      content = content.replace(/^<section class="hero [^"]+">/, tag => tag + design.art)
    if (!content) return ''
    if (variant === 'rail') content = railButtons('galleryRail') + content
    return '<div ' + (root.html ? 'slot="' + node.name + '" ' : '') + 'class="ffBlock ' + (page === 'home' ? 'homeSlot' : 'pageSlot') +
      '" data-component="' + node.name + '" data-variant="' + variant + '" style="' + node.style + '">' + content + '</div>'
  }
  if (root.html) {
    try {
      // Optional quick actions use the same state-aware controls as the environment cards.
      const rows = root.rows?.length ? active().slice(0,100).map((w,i) => root.rows.map(kind =>
        '<div slot="row-' + i + '-' + kind + '" class="rowAction" data-kind="' + kind + '">' +
          (kind === 'play' ? play(w) : button(tr('配置'),'worldConfig',w.id,'','prefs')) + '</div>'
      ).join('')).join('') : ''
      return '<rf4-view data-template="' + page + '">' +
        root.slots.map(slot => drawNode({kind:'slot',style:'',...slot})).join('') + rows + '</rf4-view>'
    } catch { return '' }
  }
  try { return '<div class="ffFrame" data-template="' + page + '">' + drawNode(root) + '</div>' }
  catch { return '' }
}

function freeSections(page, sections) {
  const parts = Object.entries(sections).map(([key,html]) => [page + '.' + key, html])
  return freeLayout(page, Object.fromEntries(parts)) || Object.values(sections).join('')
}

function previewBundle(files, importing = false) {
  if (studio || job) return
  let design
  try {
    design = (!importing && [...freeCatalog().values()].find(d => d.files === files)) ||
      FreeTheme.compile(files, model.appearance)
  } catch (e) {
    return errorBox(Error(tr('无法导入主题') + ' · ' + nativeText(e.message)))
  }
  const collection = themeCollection()
  const order = importing ? [] : ui.tab === 'free-library' ? visibleThemes(collection) : collection.groups.all
  studio = { free:true, design, order, importing, prev:{ ...ui }, scroll:scrollY, undo:[], origin:design.source.id }
  workshop.hidden = false
  main.inert = $('sidebar').inert = true
  Object.assign(ui, { page:'home', mods:'community', search:'', filter:'all', side:'all' })
  window.scrollTo(0,0)
  if (design.api===4) ThemeHost.retry(design)
  paintFree()
  $('themePage').focus()
}
function previewSelector() {
  const choices = [['home', titles.home], ['worlds',titles.worlds], ['mods',titles.mods],
    ['world',titles.world], ['overview',titles.world + ' · ' + tr('概览')],
    ['diagnose',titles.world + ' · ' + tr('历史与诊断')], ...Object.entries(flowNodes).map(([k,v]) => [k,tr(v.title)]),
    ['saves',titles.saves], ['archive',tr('全部备份')], ['transfer',tr('存档迁移')],
    ...libTabs.map(([k,label]) => [k === 'base' ? 'library' : k,titles.library + ' · ' + label]),
    ['history',titles.history], ['appearance',tr('主题与外观')], ['gallery',tr('自由主题')],
    ['storage',tr('存储与备份')], ['help',tr('帮助与关于')]]
  return select('themePage', tr('预览页面'), choices, studio.route || 'home')
}
function selectPreviewPage(key, render = paintStudio) {
  studio.route = key
  studio.node = flowNodes[key] ? key : null
  ui.page = studio.node ? 'worlds' : key
  if (libTabs.some(([k]) => k === key) || key === 'library') {
    ui.page = 'library'
    ui.lib = key === 'library' ? 'base' : key
  }
  if (['storage','appearance','gallery','help'].includes(key))
    Object.assign(ui,{ page:'prefs', tab:key === 'gallery' ? 'free-library' : key })
  if (key === 'archive') Object.assign(ui,{ page:'saves', saveScope:'all', id:'' })
  if (key === 'saves') Object.assign(ui,{ saveScope:'world', id:latest()?.id || '' })
  if (['world','overview','diagnose'].includes(key))
    Object.assign(ui,{ page:'world', tab:key === 'diagnose' ? key : 'overview', id:latest()?.id || '' })
  if (key === 'transfer') Object.assign(ui,{ page:'saves', saveScope:'transfer', transfer:null })
  window.scrollTo(0,0)
  if ($('studioBody')) $('studioBody').scrollTop = 0
  render()
}
function freeSample(key) {
  if (key === 'diagnose' && !world()) return diagnostics({id:'preview',setup:{mods:[]}})
  if (key === 'overview' && !world()) return freeSections('overview',{
    client:panel(tr('客户端'),tr('纯净版')), server:panel(tr('服务端'),tr('纯净版')),
    mods:panel('MOD',tr('还没有添加 MOD')), save:panel(tr('存档与备份'),tr('当前进度尚未备份')),
    usage:hint(tr('预览使用示例数据，不会更改环境。'))
  })
  if (key === 'world' && !world()) return freeSections('world',{
    status: panel(tr('我的湖畔'),tr('预览使用示例数据，不会更改环境。'),button(tr('启动游戏'),'close')),
    tabs: tabs('worldTab',detailTabs,'overview'), content:panel(tr('客户端'),tr('纯净版')) + panel(tr('服务端'),tr('纯净版'))
  })
  if (key === 'transfer') return bar(tr('存档迁移')) + hint(tr('预览使用示例数据，不会更改环境。')) +
    transferLayout(panel(tr('迁移来源'),tr('我的湖畔')),panel(tr('迁移目标'),tr('我的湖畔') + ' 2'))
  return ''
}
function previewPager(id) {
  const order = studio.order || []
  const pos = order.indexOf(id)
  if (pos < 0 || order.length < 2) return ''
  const arrow = (dir,label,glyph) => '<button class="plain" data-action="compareTheme" data-value="' + dir +
    '" title="' + tr(label) + '" aria-label="' + tr(label) + '">' + icon(glyph) + '</button>'
  return '<div class="compareLook">' + arrow(-1,'上一套主题','back') + '<small>' + (pos+1) + ' / ' +
    order.length + '</small>' + arrow(1,'下一套主题','arrow') + '</div>'
}
actions.compareTheme = step => {
  if (!studio?.free || studio.importing || !studio.order?.length || job || workshop.inert) return
  const { order, design } = studio
  const pos = order.indexOf(design.source.id)
  const next = order[(pos + Number(step) + order.length) % order.length]
  const entry = freeCatalog().get(next)
  if (!entry) return
  studio.design = entry
  if (entry.api===4) ThemeHost.retry(entry)
  paintFree()
  workshop.querySelector('[data-action=compareTheme][data-value="' + step + '"]')?.focus({preventScroll:true})
}
function paintFree() {
  const scroll = $('studioBody')?.scrollTop || 0
  const d = studio.design
  appearancePreview = d
  draw()
  const current = studio.route || ui.page
  const replace = studio.importing && freeCatalog().get(d.source.id)
  const custom = d.screens?.includes(current) || d.trees[current] || (current === 'review' && d.source.flow?.review)
  workshop.innerHTML = `
    <button class="foldedOnly hot" data-action="studioFold">${icon('palette')}${tr('返回预览')}</button>
    <div class="studioHead">
      <div class="row"><h2>${tr('自由主题')}</h2>${plain(tr('全屏预览'),'studioFold','','layout')}</div>
      ${previewSelector()}${previewPager(d.source.id)}
    </div>
    <div id="studioBody">
      <div class="scopeTitle row" aria-live="polite"><h3>${esc(d.source.name)}</h3>${tag(tr(custom ? '作者布局' : '沿用内置'), 'neutral')}</div>
      <small>${esc(d.author)} · v${d.source.version}</small>
      ${hint(d.description)}
      ${current === 'mods' && d.api!==4 ? '<div class="studioModes">' +
        button(tr('探索社区'),'studioMods','community',ui.mods === 'community'?'active':'') +
        button(tr('本地储备'),'studioMods','local',ui.mods === 'local'?'active':'') + '</div>' : ''}
      ${d.skipped.length ? note(tr('以下页面已回退：') + esc(d.skipped.join(' / ')),'warning') : ''}
      <hr>
      ${hint(tr('自由主题由作者设计，预览后可直接应用。'))}
    </div>
    <div class="studioFoot">
      ${replace ? hint(tr('应用后替换同一标识的主题：') + replace.source.name + ' v' + replace.source.version) : ''}
      <div class="actions">${plain(tr('取消'),'studioCancel')}</div>
      ${hot(tr(replace ? '替换并应用' : studio.importing ? '安装并应用' : '应用'),'saveFree','','check')}
    </div>`
  $('studioBody').scrollTop = scroll
  ThemeHost.saving()
}
async function applyFree(d, imported) {
  const id = d.source.id
  const previous = freeRecords().find(x => x.id === id)
  const freeThemes = freeRecords().filter(x => x.id !== id)
  freeThemes.push({ id, files: imported ? d.files : previous?.files || null, values:d.values,
    importedAt: imported ? Date.now() : previous?.importedAt || 0 })
  return changeAppearance({ freeThemes, freeTheme:id, localTheme:'', theme:d.source.extends, themeLayout:false })
}
actions.previewFree = id => previewBundle(freeCatalog().get(id).files)
actions.useFree = id => applyFree(freeCatalog().get(id),false)
actions.saveFree = async () => {
  if (appearancePreview?.api===4 && !ThemeHost.healthy(appearancePreview)) return
  workshop.inert = true
  try {
    if (await applyFree(appearancePreview, studio.importing)) {
      exitStudio()
      if (selectedDesign()?.api===4) ThemeHost.reset()
      toast(tr('主题已保存并应用'))
    }
  } finally { workshop.inert = false }
}
actions.removeFree = id => ask(tr('删除主题'),hint(freeCatalog().get(id).source.name) +
  hint(tr('只删除这份本地主题。正在使用时将切回内置配色。')),tr('删除'),async () => {
    const freeThemes = freeRecords().filter(x => x.id !== id)
    const freeFavorites = (db.preferences.freeFavorites || []).filter(key => key !== id)
    const reset = db.preferences.freeTheme === id ? {freeTheme:''} : {}
    if (await changeAppearance({ freeThemes, freeFavorites, ...reset }))
      dlg.close()
  },true)
actions.exportFree = async id => {
  const d = freeCatalog().get(id)
  if (await post('exportBundle',{ files:d.files })) toast(tr('主题已导出'))
}
