'use strict'
document.addEventListener('change', event => {
  const el = event.target
  if (el.id === 'target') {
    ui.id = el.value
    draw()
  }
  if (el.id === 'side') {
    ui[el.id] = el.value
    $('modList').innerHTML = modRows()
  }
})
document.addEventListener('input', event => {
  if (event.target.id === 'search') {
    ui.search = event.target.value
    $('modList').innerHTML = modRows()
  }
})
window.addEventListener('unhandledrejection', event => errorBox(event.reason))
async function openLibrary() {
  main.innerHTML = '<div class="initial">' + tr('正在打开本机资料库…') + '</div>'
  try {
    await reload()
    draw()
    if (window.chrome?.webview) void post('hubResult').then(status=>{
      if (status) toast(status==='installed'?tr('Hub 已更新')+' · v'+model.version:
        status==='withdrawn'?tr('无法确认更新包仍然有效，已保留当前版本。'):tr('更新失败，已恢复旧版。'))
    }).catch(()=>{})
    if (!db.preferences.localResourcesOnly) {
      startHubSelfCheck()
      void checkHub(false)
    }
  } catch (e) {
    main.innerHTML = empty(tr('无法打开资料库'), nativeText(e.message), hot(tr('重试'), 'openLibrary', '', 'refresh'))
  }
}
actions.openLibrary = openLibrary
openLibrary()
