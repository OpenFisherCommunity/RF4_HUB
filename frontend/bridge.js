'use strict'

function post(action, args = {}) {
  return new Promise((resolve, reject) => {
    const id = String(++seq)
    if (!window.chrome?.webview) {
      reject(new Error(tr('请从 RF4Hub.exe 打开正式应用。')))
      return
    }
    pending.set(id, { resolve, reject })
    try {
      window.chrome.webview.postMessage({ id, action, args })
    } catch (error) {
      pending.delete(id)
      reject(error)
    }
  })
}
function receive({ data }) {
  if (data.type === 'restoreWarning') {
    const message = tr('连接还原未完成，请退出游戏后在设置中重试。')
    if (dlg.open || wait.open) toast(message)
    else popup(tr('还原连接设置'), note(esc(message), 'warning'), cancel() + hot(tr('还原连接设置'), 'restoreConnection'))
    return
  }
  if (data.type === 'diagnostic') {
    const { worldId, runs, notify } = data.update
    if (!model || !db || !world(worldId)) return
    model.diagnostics[worldId] = runs
    ThemeHost.refresh()
    if (notify) toast(world(worldId).name + tr(' 检测到异常，请查看「历史与诊断」'))
    if (
      !dlg.open &&
      !wait.open &&
      ui.page === 'world' &&
      ui.id === worldId &&
      (notify || ui.tab === 'diagnose')
    )
      draw()
    return
  }
  if (data.type === 'live') {
    live = data.current
    if (model) model.controls = data.controls
    if (data.lastRun && db && world(live.worldId)) world(live.worldId).lastRun = data.lastRun
    if (data.notice && db && world(data.notice.worldId)) {
      const n = data.notice
      if (!db.events.some(x => x.when === n.when)) db.events.unshift(n)
      if (!dlg.open && !wait.open && !appearancePreview)
        popup(
          tr('游戏提前退出 · ') + world(n.worldId).name,
          note(esc(nativeText(n.detail)), 'warning'),
          plain(tr('关闭'), 'close') + hot(tr('查看诊断'), 'diagnose', n.worldId)
        )
      else toast(nativeText(n.detail))
    }
    ThemeHost.refresh()
    if (db && !dlg.open && !wait.open && ['home', 'world', 'worlds', 'history'].includes(ui.page)) draw()
    return
  }
  if (data.type === 'progress') {
    if (job && data.id === job.id) progress(data.data)
    return
  }
  if (data.type === 'dropModImported') {
    reload().then(() => {
      ui.mods = 'local'
      ui.side = 'all'
      go('mods')
      const id = data.package?.id
      if (id) modInfo(id)
      toast(tr('已导入 MOD。选择「安装到当前游戏」即可启用。'))
    }).catch(error => toast(error.message))
    return
  }
  if (data.type === 'dropModFailed') {
    toast(data.message || tr('MOD 导入失败。'))
    return
  }
  const call = pending.get(data.id)
  if (!call) return
  pending.delete(data.id)
  if (data.type === 'result') call.resolve(data.result)
  else call.reject(new Error(data.error || tr('请求未完成。')))
}
if (window.chrome?.webview) window.chrome.webview.addEventListener('message', receive)

async function reload() {
  // Bundled artwork is immutable for the lifetime of this window.
  const catalog = model?.themeBundles
  model = await post('state', { themesLoaded:Array.isArray(catalog) })
  model.themeBundles ??= catalog || []
  // Keep the iframe and in-progress edits alive on a routine state refresh.
  // A replacement package is a new principal even when the author reuses an ID.
  const old = new Map((db?.preferences?.freeThemes||[]).filter(x=>x.files).map(x=>[x.id,x.files]))
  for (const entry of model.db.preferences.freeThemes||[]) {
    const prior = old.get(entry.id)
    if (prior && entry.files && Object.keys(prior).length===Object.keys(entry.files).length &&
        Object.keys(prior).every(k=>prior[k]===entry.files[k])) entry.files=prior
  }
  db = model.db
  live = model.current
  if (!world()) ui.id = latest()?.id || ''
}
