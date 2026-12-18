'use strict'

Object.assign(actions, {
  allSaves: () => {
    ui.saveScope = 'all'
    go('saves')
  },
  welcome: () =>
    popup(
      tr('使用帮助'),
      welcomeTiles() + note(tr('本地资料库：') + esc(model.root)),
      plain(tr('选择资料库'), 'switchRoot'),
      true
    ),
  returnGame: id => post('returnGame', { id }),
  stop: id => {
    const w = world(id)
    if (live.worldId !== id) return toast(tr('此环境已关闭'))
    const game = live.active.includes('rf4_x64')
    ask(
      tr('关闭环境 · ') + w.name,
      (game
        ? note(tr('请先在游戏内保存进度。Hub 会请求游戏正常退出，等待退出确认后才会停止服务。'), 'warning')
        : '') + hint(tr('关闭此环境的登录窗口、Hub 服务和本地资源，释放共享资源。Hub 将保持打开。')),
      tr('关闭环境'),
      () => run('stop', { id }, () => toast(w.name + tr(' 已关闭'))),
      true
    )
  },
  admin: id => post('admin', { id }),
  modAdmin: id => post('modAdmin', { id }),
  focus: id => post('focus', { id }),
  controller: id =>
    run('controller', { id }, info => {
      const w = world(id)
      const labels = { gameserver: tr('游戏服务'), gateway: tr('登录网关'), admin: tr('管理后台') }
      const states = {
        running: tr('运行中'),
        starting: tr('启动中'),
        failed: tr('启动失败'),
        backoff: tr('等待重启'),
        stopped: tr('已停止'),
        unknown: tr('待确认'),
      }
      const details = info.services
        .map(p =>
          panel(
            labels[p.name] +
              '　' +
              tag(states[p.state], p.state === 'running' ? 'good' : p.state === 'failed' ? 'bad' : 'warm'),
            (p.pid > 0 ? 'PID ' + p.pid + '　·　' : '') +
              tr('运行 ') +
              (p.seconds >= 60 ? Math.floor(p.seconds / 60) + tr(' 分钟') : p.seconds + tr(' 秒')) +
              tr('　·　重启 ') +
              p.restarts +
              tr(' 次'),
            '',
            p.name === 'gateway' ? 'bridge' : p.name === 'admin' ? 'journal' : 'beacon'
          )
        )
        .join('')
      popup(
        tr('服务状态 · ') + w.name,
        '<div class="row"><strong>' +
          tr('本机服务 · ') +
          info.services.filter(p => p.state === 'running').length +
          '/3</strong>' +
          plain(tr('刷新状态'), 'controller', id, 'refresh') +
          '</div>' +
          (details || hint(tr('控制中心正在读取服务列表。'))) +
          (info.mods ? panel(tr('服务端 MOD') + '　' + tag(info.mods.enabled + ' / ' + info.mods.total,'neutral'),
            (info.mods.restartRequired ? tr('重启服务后生效') : tr('已启用') + ' ' + info.mods.enabled) +
            (info.mods.warnings ? ' · ' + tr('警告') + ' ' + info.mods.warnings : ''),
            button(tr('MOD 后台'),'modAdmin',id,'','external')) : '') +
          detailBox(
            tr('连接信息'),
            group(
              line(
                tr('客户端'),
                channelName(base(w.setup.baseId)) + ' · ' + esc(base(w.setup.baseId).version)
              ) +
                line(
                  tr('启动路径'),
                  info.pathMatches ? tag(tr('与当前环境一致')) : tag(tr('指向其他目录'), 'bad')
                ) +
                line(tr('区域'), info.regionMatches ? esc(w.setup.region) : tag(tr('区域不符'), 'bad'))
            )
          ) +
          (info.hasError ? note(tr('控制中心报告了异常，请查看服务端日志。'), 'warning') : ''),
        stopButton(w) +
          button(tr('控制中心'), 'focus', id, '', 'external') +
          (info.adminReady && info.pathMatches && info.regionMatches
            ? hot(tr('打开管理后台'), 'admin', id, 'server')
            : info.pathMatches && info.regionMatches
              ? hot(tr('启动服务'), 'start', id, 'play')
              : '')
      )
    }),
  focusLogin: id => post('focusLogin', { id }),
  login: id => run('login', { id }, () => go('home', id)),
  start: id =>
    run('start', { id }, state => {
      go('home', id)
      if (state.status !== 'joining' && state.status !== 'game')
        popup(
          tr('服务仍在准备中'),
          hint(tr('Hub 会继续在后台准备服务。就绪后，首页会显示启动游戏的按钮。')),
          cancel() + button(tr('查看 Hub 状态'), 'focus', id)
        )
      else toast(tr('Hub 已打开登录窗口，请在其中继续。'))
    }),
  blocked: id =>
    popup(
      tr('请先释放当前服务'),
      (live.worldId
        ? hint('“' + world(live.worldId)?.name + tr('”仍在运行。请先关闭该环境再切换。'))
        : hint(tr('其他游戏或本机服务仍在运行。请先保存并退出原环境，Hub 会自动重新检查。'))) +
        (live.conflicts.length ? detailBox(tr('查看占用的本机端口'), esc(live.conflicts.join(' · '))) : ''),
      cancel() + (live.worldId ? stopButton(world(live.worldId)) : '') + hot(tr('重新检查'), 'recheck', id)
    ),
  recheck: async id => {
    await reload()
    dlg.close()
    draw()
    if (live.busy) actions.blocked(id)
    else toast(tr('占用已解除，可以启动。'))
  },
  switchRoot: async mode => {
    const beside = mode === 'beside'
    const existingOnly = mode === 'existing'
    const path = beside ? model.beside : await pick('folder')
    if (!path) return
    ask(
      existingOnly ? tr('打开已有资料库') : tr('切换资料库'),
      hint(path) +
        note(
          (beside
            ? tr('打开或创建 Hub 旁的 Library。')
            : existingOnly ? tr('请选择包含 .hub 和 library.json 的原资料库文件夹。')
            : tr('选择已有资料库，或在此位置新建 RF4 Hub Library。')) +
            tr('切换只改变当前 Hub 的位置设置，原文件和存档留在原处。')
        ),
      tr('切换'),
      async () => {
        const next = await post('switchRoot', { path, beside, existingOnly })
        model = next
        db = model.db
        live = model.current
        draft = null
        ui.pick = null
        ui.quick = null
        ui.plan = null
        ui.transfer = null
        ui.filter = 'all'
        chosenBackup = null
        spaceSnapshot = null
        retry = null
        ThemeHost.resetLibrary()
        go('home', latest()?.id || '')
      }
    )
  },
})
