'use strict'

// Native controls stay in the light DOM: routing, keyboard and focus are owned by Hub.
const stockViews = new WeakMap()
function pageDisabled(d, name) { return stockViews.get(d)?.has(name) }
function revertView(d, name) {
  if (!d || pageDisabled(d,name)) return
  if (!stockViews.has(d)) stockViews.set(d,new Set())
  stockViews.get(d).add(name)
  queueMicrotask(() => {
    if (selectedDesign() === d) {
      for (const view of document.querySelectorAll('rf4-view[data-template="' + name + '"]')) {
        if (!view.shadowRoot) continue
        view.shadowRoot.replaceChildren(...Array.from(view.children, child => {
          const slot = document.createElement('slot')
          slot.name = child.slot
          return slot
        }))
      }
      toast(tr('以下页面已回退：') + name)
    }
  })
}
function worldFields(w,index) {
  const s = w.setup
  return { index, number:'L-' + String(index+1).padStart(2,'0'), name:w.name, count:String(counts(w.setup)),
    edition:kinds[mode(s)], status:environmentLabels[controlsFor(w).status][0],
    get gameVersion() { return base(s.baseId)?.version || '—' },
    get serverVersion() { return pkg(s.serverId)?.version?.split('+')[0] || '—' },
    get lastRun() { return time(w.lastRun) },
    get backupCount() { return db.backups.filter(b=>b.worldId === w.id).length },
    get lastBackup() { return time(db.backups.findLast(b=>b.worldId === w.id)?.created) },
    get modNames() { return s.mods.filter(x=>x.enabled).map(x=>pkg(x.packageId)?.mod?.name).filter(Boolean).join(' · ') || tr('还没有添加 MOD') },
    get saveState() { return model.saveIds.includes(w.id) ? tr('独立存档') : tr('独立新档') },
    region:s.region
  }
}
// Many catalog cards share one immutable sheet; never parse a large common style for each row.
const sheets = new WeakMap()
function sheetFor(tree) {
  const key = db.preferences.reducedMotion ? 'still' : 'normal'
  if (!sheets.has(tree)) sheets.set(tree,{})
  const cached = sheets.get(tree)
  if (cached[key]) return cached[key]
  const style = new CSSStyleSheet()
  const stop = '*,*::before,*::after{animation:none!important;transition:none!important;scroll-behavior:auto!important}'
  style.replaceSync('*,*::before,*::after{box-sizing:border-box;min-width:0}button{cursor:pointer;font:inherit;color:inherit}' +
    'img,svg{display:block;max-width:100%}button:focus-visible{outline:3px solid var(--accent)}' +
    tree.styles + '\n@media(prefers-reduced-motion:reduce){' + stop + '}' + (db.preferences.reducedMotion ? stop : ''))
  return cached[key] = style
}
function statistic(field) {
  switch (field) {
    case 'clientLabel': return tr('客户端')
    case 'serverLabel': return tr('服务端')
    case 'lastRunLabel': return tr('最近启动')
    case 'lastBackupLabel': return tr('最近备份')
    case 'saveLabel': return tr('存档')
    case 'regionLabel': return tr('登录与启动')
    case 'statusLabel': return tr('本机运行状态')
    case 'worldsLabel': return tr('我的环境')
    case 'backupsLabel': return tr('全部备份')
    case 'modsLabel': return tr('探索社区')
    case 'packagesLabel': return tr('本地储备')
    case 'availableLabel': return tr('可用空间')
    case 'pendingLabel': return tr('查看排队任务')
    case 'themesLabel': return tr('自由主题')
    case 'worlds': return active().length
    case 'mods': return db.community.length
    case 'packages': return findPack('mod').length
    case 'backups': return db.backups.length
    case 'available': return bytes(model.available)
    case 'events': return db.events.length
    case 'pending': return db.pending.length
    case 'themes': return freeCatalog().size
    case 'version': return model.version
    default: return ''
  }
}
// Expose direction and relative index, never library paths, to the author's keyframes.
const sceneMotion = new WeakMap()
function beginScene(main, design, route) {
  const old = sceneMotion.get(main)
  const items = route === 'home' ? active() : []
  const index = Math.max(0,items.indexOf(items.length ? homeWorld() : null))
  const progress = items.length > 1 ? index / (items.length - 1) : 0
  const change = !old || old.design !== design || old.route !== route ? 'enter' :
    index < old.index ? 'previous' : index > old.index ? 'next' : 'rest'
  const list = route === 'home' && old?.design === design
    ? main.querySelector('rf4-view[data-template=home]')?.shadowRoot?.querySelector('[data-each=worlds]') : null
  const frame = { change,index,progress,prior:old?.progress || 0,design,route,
    top:list?.scrollTop || 0, left:list?.scrollLeft || 0 }
  sceneMotion.set(main,frame)
  return frame
}
function mountView(host, design, page, tree) {
  const root = host.attachShadow({mode:'open'})
  root.adoptedStyleSheets = [sheetFor(tree)]
  const environment = ['home','launch'].includes(page) && homeWorld()
  const items = environment ? active() : []
  const selected = environment ? worldFields(environment,items.indexOf(environment)) : {}
  const build = (parent, node, data, item) => {
    if (typeof node === 'string') return parent.append(parent.localName === 'button' ? tr(node) : node)
    const {tag,a,children} = node
    const slot = a['data-slot'], art = a['data-art'], action = a['data-action']
    const el = document.createElement(art ? 'div' : tag)
    for (const key of ['data-slot','data-action','data-each','data-text','data-art','data-variant'])
      if (a[key]) el.setAttribute(key,a[key])
    if (a.class) el.className = a.class
    if (a['aria-label']) el.setAttribute('aria-label',a['aria-label'])
    if (art) {
      el.setAttribute('aria-hidden','true')
      el.innerHTML = design.assets[art]
      const img = el.querySelector('img')
      if (img) {
        img.decoding = 'sync'
        img.addEventListener('error', () => revertView(design,page), {once:true})
      }
    } else if (slot) {
      const outlet = document.createElement('slot')
      outlet.name = slot
      el.append(outlet)
      if (!Array.from(host.children).some(child => child.slot === slot))
        el.setAttribute('data-empty','')
    } else if (a['data-row']) {
      const outlet = document.createElement('slot')
      outlet.name = 'row-' + data.index + '-' + a['data-row']
      el.dataset.row = a['data-row']
      el.append(outlet)
    } else if (a['data-text']) {
      const key = a['data-text']
      el.textContent = data[key] ?? statistic(key)
    } else if (a['data-each']) {
      if (!items.length) return
      items.slice(0,100).forEach((w,i) => {
        const row = worldFields(w,i)
        for (const child of children) build(el,child,row,w)
      })
    } else {
      for (const child of children) build(el,child,data,item)
    }
    if (item && item.id === environment?.id) el.setAttribute('aria-current','true')
    if (action) {
      el.type='button'
      el.disabled = action === 'select' ? !!live.worldId : action === 'configure' && !environment
      el.addEventListener('click', () => {
        if (studio || job || dlg.open || main.inert || !host.isConnected) return
        if (action === 'select') {
          actions.showWorld(item.id,el).then(() => main.querySelector('rf4-view[data-template=home]')?.shadowRoot
            ?.querySelector('button[aria-current=true]')?.focus({preventScroll:true})).catch(errorBox)
          return
        }
        if (action === 'configure') return actions.worldConfig(environment.id)
        return actions.nav(action)
      })
    }
    parent.append(el)
  }
  tree.roots.forEach(node => build(root,node,selected))
  const frame = sceneMotion.get(main)
  if (frame) for (const el of root.children) {
    el.dataset.transition = frame.change
    el.style.setProperty('--world-progress',frame.progress)
    el.style.setProperty('--last-progress',frame.prior)
    el.style.setProperty('--world-index',frame.index)
    el.style.setProperty('--direction',frame.change === 'previous' ? -1 : 1)
  }
  // Defer layout reads until after the native dialog or preview has opened.
  requestAnimationFrame(() => {
    if (!host.isConnected || !host.getClientRects().length || pageDisabled(design,page)) return
    const list = page === 'home' && root.querySelector('[data-each=worlds]')
    if (list && frame) {
      list.scrollTop = frame.top
      list.scrollLeft = frame.left
      // Retain scroll across redraws. A carousel step reveals only the selected row, never scrolls the page.
      const row = list.querySelector(':scope > [aria-current=true]')
      if (row && frame.change !== 'rest') {
        const box = list.getBoundingClientRect(), item = row.getBoundingClientRect()
        if (item.top < box.top) list.scrollTop -= box.top - item.top
        else if (item.bottom > box.bottom) list.scrollTop += item.bottom - box.bottom
        if (item.left < box.left) list.scrollLeft -= box.left - item.left
        else if (item.right > box.right) list.scrollLeft += item.right - box.right
      }
    }
    for (const block of host.children) {
      if (!block.querySelector('button,input,select,textarea')) continue
      const rect = block.getBoundingClientRect()
      if (!rect.width || !rect.height || !block.checkVisibility({visibilityProperty:true})) {
        revertView(design,page)
        break
      }
    }
  })
}
customElements.define('rf4-view',class extends HTMLElement {
  connectedCallback() {
    const design = selectedDesign(), page = this.dataset.template
    if (this.shadowRoot) return
    try { mountView(this,design,page,design.trees[page]) }
    catch { revertView(design,page) }
  }
})
actions.resetAppearance = () => actions.palette(palettes()[0].id)
