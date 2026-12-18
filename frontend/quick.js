'use strict'

// Only the native session holds the scan and installation authority. Reopening
// the review never reuses network consent from the previous attempt.
function quickFailure(action, args, error) {
  const created = action === 'firstPlay' && db.worlds.find(w => w.firstPlayRequest === args.token)
  if (created) {
    ui.quick = null
    go('home', created.id)
    return toast(tr('游戏已保存，可从首页继续。'))
  }
  const scan = action === 'scan'
  popup(tasks[action] + tr('未完成'),
    (scan ? hint(args.path) : '') + note(esc(nativeText(error.message)), 'warning') +
    hint(tr('已保留本次选择。重试时会重新检查已准备好的组件。')),
    cancel() + button(tr('重新选择'), 'quickPick', '', '', 'folder') +
      hot(tr('重新检查'), scan ? 'quickResume' : 'quickRetry', '', 'refresh'))
}

function showFirstPlay(plan) {
  const { server, scan, baseId } = plan
  ui.quick = plan
  const game = baseId && base(baseId)
  const title = tr('纯净单机') + ' · RF4 ' + plan.version
  const place = hint(scan?.directory || (game.linked ? game.source : model.root))
  const again = button(tr('重新选择'), 'quickPick', '', '', 'folder')
  if (!plan.loginReady) {
    return popup(title, place +
      note(tr('缺少登录组件 compatibility/bin/join.exe。请检查安全软件的隔离记录，并核对 RF4 Hub 安装包。'), 'warning') +
      hint(tr('游戏文件和进度已保留。补齐组件后可在这里重新检查。')),
      cancel() + hot(tr('重新检查'), 'quickRetry', '', 'refresh'))
  }
  const invalid = server?.kind === 'invalid'
  const sources = {
    installed: tr('已安装'), cache: tr('下载缓存'), complete: tr('完整缓存'),
    offline: tr('离线资源包'), bundled: tr('随附资源'), library: tr('资料库'), invalid: tr('校验失败'),
    partial: 'GitHub · OpenFisherCommunity', missing: 'GitHub · OpenFisherCommunity',
  }
  const info = server ? group(
    line(tr('本地服务'), tr('纯净版 ') + esc(server.tag) + ' · ' + esc(sources[server.kind])) +
    line(tr('下载'), server.local ? '0 B' : bytes(server.bytes)) +
    line(tr('新档预计占用'), bytes(plan.privateBytes + plan.serviceBytes))
  ) + (server.received && !server.local ? hint(tr('已接收 ') + bytes(server.received) + tr('，来源支持时可续传。')) : '') +
    (invalid ? note(tr('本地服务包校验失败。请选择匹配的原始 ZIP 或明确选择重新下载。'), 'warning') : '') :
    note(tr('缺少匹配的纯净版服务端，请刷新版本或导入完整包。'), 'warning')
  const local = !server?.local ? button(tr('使用本地 ZIP'), 'quickZip', '', '', 'folder') : ''
  const localOnly = db.preferences.localResourcesOnly && !server?.local
  const primary = localOnly || !server ? button(tr('查看版本'), 'lib', 'servers')
    : invalid ? button(tr('重新下载并安装'), 'quickDownload', server.tag)
    : server.local ? hot(tr('开始单机'), 'quickStart', '', 'play')
    : hot(tr('联网获取并启动') + ' · ' + bytes(server.bytes), 'quickOnline', '', 'download')
  popup(title, place + info +
      (localOnly ? note(tr('已启用仅使用本地资源。请导入本地包，或在设置中关闭此选项。'), 'warning') : '') +
      (scan ? storageOptions(scan) : hint(tr('已使用') + (game.linked ? tr('链接原目录') : tr('独立托管')))) +
      '<div id="quickSpace"></div>' +
      hint(tr('将创建「我的单机」并打开登录窗口。之后可在首页继续。')),
    again + plain(tr('高级设置'), baseId ? 'fromBase' : 'importBase', baseId || '') + local + primary, true)
  const update = () => {
    if (scan) plan.linked = !!$('linked')?.checked
    const baseBytes = scan ? (plan.linked ? scan.bytes - scan.linkableBytes : scan.bytes) : 0
    $('quickSpace').innerHTML = spaceWarning(baseBytes + plan.privateBytes + plan.serviceBytes)
  }
  if (scan) {
    if (plan.linked === false) $('managed').checked = true
    $('linked').onchange = $('managed').onchange = update
  }
  update()
}

function beginFirstPlay(network) {
  const plan = ui.quick
  if (job || !plan?.loginReady || !plan.server || plan.server.kind === 'invalid' ||
      network !== !plan.server.local) return
  return run('firstPlay', { token: plan.token, name: tr('我的单机'), linked: !!plan.linked, network }, w => {
    ui.quick = ui.pick = null
    return actions.start(w.id)
  })
}

Object.assign(actions, {
  quickPick: async () => {
    const path = await pick('folder')
    if (!path) return
    ui.pick = { path, quick: true }
    ui.quick = null
    return actions.quickResume()
  },
  quickResume: () => ui.pick?.quick && run('scan', ui.pick, scanResult),
  quickReview: id => {
    ui.quick = { baseId: id }
    return actions.quickRetry()
  },
  quickRetry: () => {
    const prior = ui.quick
    return run('firstPlayPlan', { id: prior?.baseId || '' }, plan => {
      if (plan.scan && prior?.scan?.directory === plan.scan.directory) plan.linked = prior.linked
      showFirstPlay(plan)
    })
  },
  quickZip: () => importLocalServer(actions.quickRetry),
  quickDownload: tag => actions.downloadAsk(tag, actions.quickRetry, actions.quickRetry),
  quickStart: () => beginFirstPlay(false),
  quickOnline: () => beginFirstPlay(true),
})
