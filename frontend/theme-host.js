'use strict'

// Privileged adapter. A document gets exactly one channel. No method is looked up
// by an author-supplied name on actions, post(), a WebView or the operating system.
const ThemeHost=(()=>{
  let current=null, suspended=null
  const offline=()=>typeof RF4_OFFLINE_GUEST==='string'
  const lab=()=>offline() && !!$('previewTools')
  const escapeKey=e=>e.ctrlKey && e.shiftKey && e.code==='F12'
  const blocked=()=>dlg.open || wait.open || job || savingPreferences
  const canChange=s=>current===s && s.ready && !s.preview && !blocked() && !document.hidden
  const validId=id=>typeof id==='string' && id.length<=160
  const worldPages=['world','overview','diagnose','config','editor','chooser','detail','review']
  const playerRoute=p=>FreeTheme.screens.includes(p)
  function review(args) {
    // Only registered package IDs and catalog keys can be proposed. Preserve settings/flags of existing packages, and never
    // accept a path, an arbitrary configuration or a client-supplied deployment plan.
    const {id,client,server,mods,name}=args
    if(!validId(id) || typeof client!=='boolean' || typeof server!=='boolean' ||
      !Array.isArray(mods) || mods.length>200 || mods.some(x=>!x || !validId(x.id) || typeof x.enabled!=='boolean') ||
      new Set(mods.map(x=>x.id)).size!==mods.length) return false
    const w=id && world(id)
    if(id && (!w || w.archived)) return false
    if(!id && (typeof name!=='string'||!name.trim()||name.length>40||/[\u0000-\u001f\u202a-\u202e\u2066-\u2069]/.test(name)))
      return false
    const setup=w ? structuredClone(w.setup) : suggest()
    const game=base(setup.baseId)
    const service=pkg(setup.serverId)
    if(!usableBase(game) || !service) {
      if(!w) return actions.new()
      return nativePage('config',id)
    }
    if(server && setup.keepPureServer) return false
    if(mods.some(x=>x.id.startsWith('@mod:') ? !x.enabled || !getListing(x.id.slice(5)) :
      !db.packages.some(p=>p.kind==='mod' && p.id===x.id && p.mod))) return false
    const prerequisites=new Set(mods.filter(x=>x.enabled).flatMap(x=>pkg(x.id).mod.dependencies).map(id=>id.toLowerCase()))
    setup.mods=mods.map(x=>{
      const existing=setup.mods.find(slot=>slot.packageId===x.id)
      const auto=x.automatic===true && prerequisites.has(pkg(x.id).mod.id.toLowerCase())
      return {...(existing||{packageId:x.id,settings:{}}),enabled:x.enabled,automatic:existing?.automatic ?? auto}
    })
    if(!id && args.stock) {
      const stock = serverChoices(game.version).find(p=>p.kind==='server' && p.version===args.stock)
      if(!stock) return false
      setup.serverId=stock.id
    }
    for(const [side,on] of [['client',client],['server',server]]) {
      const requested=args[side+'Revision']
      if(requested && !validId(requested)) return false
      const was = side==='client'?!!setup.frameworkId:pkg(setup.serverId)?.kind==='enhanced'
      if((was!==on || on && requested && requested!==buildChoice(setup,side)) &&
        !changeEdition(setup,side,on,requested)) return false
    }
    if(missingSupport(setup)) return false
    const {issues}=matchMods(setup)
    if(issues.length) {
      popup(tr('请调整选择'),note(issues.map(esc).join('<br>'),'warning'),cancel())
      return true
    }
    draft={name:w?w.name:name.trim(),cover:w?w.cover:3,setup,...(w?{id}: {})}
    return previewSetup()
  }
  function primary(w,c) {
    if(needsModReview(w)) return actions.reviewMods(w.id)
    const label=environmentButtons[c.primary]
    if(!label) return false
    const id=w.id
    switch (label[1]) {
      case 'diagnose': return nativePage('diagnose',id)
      case 'lib': return nativePage('library')
      case 'standaloneCopy': return actions.standaloneCopy(id)
      case 'blocked': return actions.blocked(id)
      case 'archive': return nativePage('world',id)
      case 'login': case 'returnGame': case 'focusLogin': case 'start':
        return confirm(tr(label[0]),w.name,()=>actions[label[1]](id))
      default: return false
    }
  }
  function confirm(verb,name,fn) {
    ask('RF4 Hub · '+verb,hint(name),verb,()=>{dlg.close();return fn()})
  }
  async function execute(method,a) {
    const {id,value}=a
    switch(method) {
      case 'new': return actions.new()
      case 'review': return review(a)
      case 'importMod': return actions.pickMod()
      case 'refreshBuilds': return confirm(tr('检查增强版本'),'OFCM · GitHub',()=>actions.refreshBuilds('1'))
      case 'prepareBuild':
        if(!['client','server'].includes(a.side) || !model.ofcm.builds?.some(r=>r.commit===a.revision)) return false
        return actions.prepareRevision(a.side,a.revision)
      case 'refreshMods': return confirm(tr('刷新名录'),tr('探索社区'),actions.refreshCommunity)
      case 'add': return model.entry?.canStartFresh && actions.quickPick ? actions.quickPick() : actions.scan()
      case 'existing': return actions.existing()
      case 'measure': return actions.measure()
      case 'previewTheme':
        if(!validId(id) || !freeCatalog().has(id)) return false
        return actions.previewFree(id)
      case 'transfer':
        if(!validId(a.source)||!validId(a.target)) return false
        if(!a.source && !a.target) return nativePage('transfer')
        if(!world(a.source)||!world(a.target)||a.source===a.target ||
          !(model.saveIds.includes(a.source)||db.backups.some(b=>b.worldId===a.source))) return false
        return nativePage('transfer',a.source,a.target)
      case 'language':
        if(typeof value!=='string' || !Object.hasOwn(languages,value)) return false
        return changeAppearance({language:value})
      case 'motion':
        if(typeof value!=='boolean') return false
        return changeAppearance({reducedMotion:value})
    }
    if(!validId(id) || !id) return false
    if(method==='getMod') return db.community.some(m=>m.id===id) ? actions.catalogInfo(id) : false
    if(['checkSave','restoreBackup','deleteSave'].includes(method)) {
      if(!db.backups.some(b=>b.id===id)) return false
      if(method==='checkSave') return actions.checkSave(id)
      if(method==='restoreBackup') return actions.restore(id)
      return actions.deleteSave(id)
    }
    const w=world(id)
    if(!w) return false
    const c=controlsFor(w)
    switch(method) {
      case 'start': return primary(w,c)
      case 'stop': return c.current?actions.stop(id):false
      case 'configure': return actions.config(id)
      case 'edit': return actions.edit(id)
      case 'clone': return actions.clone(id)
      case 'verify': return actions.verify(id)
      case 'remove': return actions.deleteWorld(id)
      case 'admin': return c.panel?actions.controller(id):false
      case 'reviewMods': return !c.current && mode(w.setup)>=2 ? actions.reviewMods(id) : false
      case 'backup': return model.saveIds.includes(id) && !c.current ?
        confirm(tr('创建备份'),w.name,()=>actions.backup(id)):false
      default: return false
    }
  }
  const valid=new WeakSet(), failed=new WeakSet()
  function nativePage(page,id,destination) {
    const design=selectedDesign()
    if(!playerRoute(page)||!design || studio) return false
    if(id && (!validId(id)||!world(id))) return false
    id=id || current?.selected || ui.id
    if(!world(id)) id=latest()?.id||''
    suspended={design,returnPage:current?.page || 'home',selected:id}
    return openNative(page,id,destination)
  }
  function openNative(page,id,destination) {
    if(page==='editor') {
      go('worlds')
      return actions.new()
    }
    if(page==='detail') return go('mods')
    if(worldPages.includes(page)) {
      if(!id) return go('worlds')
      const tab=page==='diagnose'?'diagnose':page==='world'||page==='overview'?'overview':'config'
      go('world',id,tab)
      if(page==='review') actions.config(id)
      if(page==='chooser') actions.selectMods(id)
    } else if (['appearance','gallery','storage','help'].includes(page)) {
      go('prefs',id,page==='gallery'?'free-library':page)
    } else if(['library','servers','framework','external','space'].includes(page)) {
      ui.lib=page==='library'?'base':page
      go('library',id)
    } else if(['archive','saves','transfer'].includes(page)) {
      ui.saveScope=page==='archive'?'all':page==='transfer'?'transfer':'world'
      ui.transfer=destination?{source:id,target:destination,mode:'sql'}:null
      go('saves',page==='archive'?'':id)
    } else go(page,id)
  }
  function navigate(page,id='') {
    const s=current
    if(!s || !playerRoute(page) || !validId(id)) return false
    if(id && !s.view.worlds.some(x=>x.id===id)) return false
    if(id) s.selected=id
    if(s.preview) {
      if($('themePage')) $('themePage').value=page
      selectPreviewPage(page,lab()?draw:paintFree)
    } else if(s.design.screens.includes(page)) {
      s.page=page
      publish(s)
    } else nativePage(page,id)
    return true
  }
  function follow(page,id,tab) {
    // A successful native operation may navigate, e.g. to the new world's overview.
    // Do not make the user re-open the app or leave them on a stale review screen.
    const s=current
    if(!s || s.preview || suspended) return
    if(page==='world') page=tab==='config'||tab==='diagnose'?tab:'world'
    if(page==='prefs') page=tab==='free-library'?'gallery':tab==='overview'?'appearance':tab
    if(page==='library' && ui.lib!=='base' && ui.lib) page=ui.lib
    if(page==='saves' && ui.saveScope==='all') page='archive'
    if(!playerRoute(page)) return
    if(!s.design.screens.includes(page)) {
      suspended={design:s.design,returnPage:s.page,selected:s.selected}
      return
    }
    s.page=page
    if(id && world(id)) s.selected=id
  }
  function publish(s,init=false) {
    const data=themeState(s.page,s.selected,s.preview && !offline())
    data.preview=s.preview || offline()
    data.section=ui.mods==='local'?'local':'community'
    s.selected=data.selected
    s.view=data
    const fingerprint=JSON.stringify(data)
    if(s.port && (init || s.previous!==fingerprint)) {
      s.previous=fingerprint
      const revision=++s.revision
      s.port.postMessage(init?{kind:'init',revision,state:data,files:s.design.files}:{kind:'state',revision,state:data})
    }
  }
  function dispose() {
    if(!current) return
    const old=current
    current=null
    clearInterval(old.timer)
    old.port?.close()
    old.observer?.disconnect()
    old.layer.remove()
    document.body.classList.remove('guestActive')
  }
  function saving() {
    const save=workshop.querySelector('[data-action=saveFree]')
    if(save && studio?.design?.api===4) save.disabled=!valid.has(studio.design)
  }
  function fail(s) {
    if(s!==current) return
    valid.delete(s.design)
    failed.add(s.design)
    dispose()
    saving()
    const reason=tr('主题未能正常显示，已切回内置界面。')
    toast(reason)
    if(lab()) $('authorStatus').textContent=reason
    else if(studio?.design===s.design) {
      const error=document.createElement('p')
      error.className='hint'
      error.setAttribute('role','alert')
      error.textContent=reason
      $('studioBody')?.prepend(error)
    }
    if(!studio) {
      suspended={design:s.design,returnPage:'home',selected:s.selected}
      access()
    }
  }
  async function receive(s,raw) {
    if(current!==s || typeof raw!=='string' || raw.length>32768) return
    const now=performance.now()
    if(now-s.start>1000) {s.start=now;s.count=0}
    if(++s.count>90) return fail(s)
    if(raw==='error') return fail(s)
    if(raw==='restore') return restore()
    if(raw==='connected' && !s.view) return publish(s,true)
    if(raw==='painted:'+s.revision) {
      s.rendered=s.page
      return
    }
    if(raw==='ready' || raw==='pulse') {
      s.last=now
      if(raw==='ready' && !s.ready) {
        s.ready=true
        s.layer.classList.add('visible')
        valid.add(s.design)
        saving()
      }
      return
    }
    if(raw==='gesture') {
      s.click=now
      return
    }
    let msg
    try {msg=JSON.parse(raw)} catch {return}
    if(!Number.isSafeInteger(msg?.id)) return
    if(!s.ready) {
      s.port.postMessage({kind:'reply',id:msg.id,value:{accepted:false}})
      return
    }
    const {method,args}=msg
    let accepted=false
    if(typeof method==='string' && args && typeof args==='object' && !Array.isArray(args)) {
      try {
        if(method==='navigate' && !blocked()) {
          if(!s.preview && !s.design.screens.includes(args.page) && now-s.click>1200) accepted=false
          else {
            const gesture = now-s.click<=1200 && !s.preview && !offline() && args.page==='home' &&
              validId(args.id) && !!args.id && s.design.screens.includes('home') &&
              s.view.worlds.some(w=>w.id===args.id && !w.archived)
            if (gesture) {
              s.click=-Infinity
              await rememberWorld(args.id)
            }
            accepted=navigate(args.page,args.id)
          }
        } else if(canChange(s) && now-s.click<=1200 && !s.busy) {
          s.click=-Infinity
          s.busy=true
          try {
            const result=method==='native' ? nativePage(args.page,args.id) :
              offline() ? await tourAction(method,args,execute) : await execute(method,args)
            accepted=result!==false
          } finally { s.busy=false }
        }
      } catch(error) { errorBox(error) }
    }
    if(current===s) s.port.postMessage({kind:'reply',id:msg.id,value:{accepted}})
  }
  function mount(design,preview,page,selected) {
    const layer=document.createElement('section')
    layer.id='appLayer'
    layer.setAttribute('aria-label',design.source.name)
    const frame=document.createElement('iframe')
    frame.setAttribute('sandbox','allow-scripts')
    frame.setAttribute('referrerpolicy','no-referrer')
    frame.title=design.source.name
    const s=current={design,page,selected,preview,layer,frame,last:performance.now(),
      start:0,count:0,ready:false,revision:0,click:-Infinity}
    const resize=()=>layer.style.top=($('previewTools')?.offsetHeight||0)+'px'
    if(lab()) {
      s.observer=new ResizeObserver(resize)
      s.observer.observe($('previewTools'))
      resize()
    }
    s.timer=setInterval(()=>{
      const now=performance.now()
      if(document.hidden || blocked() || now-(s.tick||now)>4000) s.last=now
      if(now-s.last>7000) fail(s)
      s.tick=now
    },1000)
    frame.onload=()=>{
      if(current!==s) return
      if(s.port) return fail(s)
      const {port1,port2}=new MessageChannel()
      s.port=port1
      port1.onmessage=e=>receive(s,e.data)
      port1.onmessageerror=()=>fail(s)
      // Opaque origin: target only this new child's WindowProxy, never broadcast.
      frame.contentWindow.postMessage('RF4:4','*',[port2])
    }
    if(offline()) {
      frame.srcdoc='<!doctype html><meta charset="utf-8"><meta http-equiv="Content-Security-Policy" '+
        'content="default-src \'none\';script-src \'unsafe-inline\';style-src \'unsafe-inline\';'+
        'img-src data: blob:;font-src data:;media-src data: blob:;form-action \'none\';base-uri \'none\'">'+
        '<body><script>'+RF4_OFFLINE_GUEST+'<\/script>'
    } else frame.src='https://rf4-theme.invalid/guest'
    layer.append(frame)
    document.body.append(layer)
    document.body.classList.add('guestActive')
  }
  function restore() {
    if(blocked()) return
    if(studio) {
      if(lab()) { dispose();return }
      return exitStudio()
    }
    if(selectedDesign()?.free) actions.resetAppearance().catch(errorBox)
  }
  // Outside the author's frame: the same picker works on every page and on fallback.
  function access() {
    $('guestAccess')?.remove()
    const design=selectedDesign()
    if(studio || !design?.free) return
    const box=document.createElement('div')
    box.id='guestAccess'
    const native=!!suspended
    const broken=failed.has(design)
    const trigger=document.createElement('button')
    trigger.type='button'
    trigger.title=tr('恢复内置主题')+' · Ctrl+Shift+F12'
    trigger.innerHTML=icon('palette')+esc(tr('内置主题'))
    trigger.setAttribute('aria-controls','guestThemes')
    const menu=document.createElement('section')
    menu.id='guestThemes'
    menu.tabIndex=-1
    menu.setAttribute('aria-label',tr('内置主题'))
    const toggle=open=>{
      menu.hidden=!open
      trigger.setAttribute('aria-expanded',String(open))
    }
    toggle(false)
    menu.innerHTML='<strong>'+esc(tr('内置主题'))+'</strong><div class="stockChoices">'+
      palettes().map(t=>colorButton(t,'stockChoice',
        '<span aria-hidden="true" style="background-image:'+esc(themeCover(t))+'"></span>'+esc(tr(t.name)))
      ).join('')+'</div>'
    const item=(title,key,action)=>{
      const b=document.createElement('button')
      b.type='button'
      b.innerHTML=icon(key)+esc(tr(title))
      b.onclick=()=>{ toggle(false);action() }
      menu.append(b)
      return b
    }
    let backButton
    if(design.api===4) {
      if(!native) item('临时打开内置界面','external',()=>nativePage(current?.page || 'home',current?.selected))
      else backButton=item(broken?'重新加载主题':'返回主题','back',()=>{
        const back=suspended
        if(!back) return
        failed.delete(back.design)
        suspended=null
        sync(back.returnPage,back.selected)
      })
      item('主题与外观','prefs',()=>nativePage('appearance'))
    } else item('主题与外观','prefs',()=>go('prefs','','appearance'))
    item('Hub 更新','refresh',()=>design.api===4 ? nativePage('help') : go('prefs','','help'))
    if(!offline()) {
      item('开启局域网','server',()=>actions.confirmHost())
      item('加入朋友','server',()=>actions.joinLan())
      item('打开已有资料库','library',()=>actions.switchRoot('existing').catch(errorBox))
    }
    const identity=document.createElement('span')
    identity.innerHTML='<b>RF4 Hub</b>'+esc(design.source.name)
    const update=document.createElement('strong')
    update.id='guestUpdate'
    identity.append(update)
    box.append(identity,trigger,menu)
    trigger.onclick=()=>toggle(menu.hidden)
    box.addEventListener('keydown',e=>{
      if(e.key==='Escape' && !menu.hidden){toggle(false);trigger.focus()}
    })
    box.addEventListener('focusout',e=>{
      if(!box.contains(e.relatedTarget)) toggle(false)
    })
    if(backButton) box.insertBefore(backButton,trigger)
    document.body.append(box)
    refreshUpdateStatus()
  }
  async function switchStock(theme) {
    const source=current && !current.preview ? current : null
    const saved=await changeAppearance({theme,freeTheme:'',localTheme:'',themeLayout:false})
    if(saved && source) {
      // Keep the destination, without opening an editor or submitting a draft.
      const page=source.page
      const target=page==='editor'?'worlds':page==='chooser'||page==='review'?'config':page
      openNative(target,world(source.selected)?source.selected:'')
    }
    return saved
  }
  function sync(route,id) {
    const d=selectedDesign()
    const preview=!!studio
    if(!preview && suspended?.design!==d) suspended=null
    if(d?.api!==4 || failed.has(d) || (!preview && suspended)) {
      dispose()
      return access()
    }
    if(current && (current.design!==d || current.preview!==preview)) dispose()
    const page=preview ? studio.route||'home' : route||current?.page||'home'
    if(!d.screens.includes(page)) {
      dispose()
      return access()
    }
    if(!current) {
      mount(d,preview,page,id||'')
      access()
    } else {
      current.page=page
      if(id) current.selected=id
      if(current.view) publish(current)
    }
  }
  function reset() {
    suspended=null
    const d=selectedDesign()
    if(d) failed.delete(d)
    sync('home')
  }
  function retry(design) {
    if(!studio || studio.design!==design) return
    failed.delete(design)
    valid.delete(design)
  }
  window.addEventListener('keydown',e=>{
    if(escapeKey(e) && selectedDesign()?.free) {e.preventDefault();restore()}
  })
  const refresh=()=>{if(current?.view && db) publish(current)}
  dlg.addEventListener('close',refresh)
  function resetLibrary() {
    suspended=null
    dispose()
  }
  return {sync,switchStock,navigate,follow,saving,reset,resetLibrary,retry,refresh,healthy:d=>valid.has(d),
    get page(){return current?.page},get rendered(){return current?.rendered},get ready(){return current?.ready===true}}
})()
