// SPDX-License-Identifier: GPL-3.0-only
let resourceState = {loading:true}, bulletin = null, pendingNotice = false, choosingRoot = false;
function resourceCard(first = false) {
  return '<section class="supply'+(first?' first':'')+'" data-supply>'+resourceContents(first)+'</section>';
}
function resourceContents(first) {
  const r = resourceState;
  return '<div>'+ (first?'<h2>还没下载 OpenWT？</h2><p>下载并解压后，点击上方「选择已有目录」。</p>':'') +
    '<b>OpenWT 全资源</b> <small>夸克网盘</small>'+(r.available?'<small class="short-url">'+esc(r.display||'')+'</small>':'')+'</div>' +
    (r.available ? btn('打开网盘','resources-open','btn red') + btn('复制链接','resources-copy','btn')
     : r.loading ? '<small>获取链接中…</small>' : btn('重新获取链接','resources-refresh','btn')) +
    (bulletin ? btn('查看公告','notice-show','btn') : '');
}
function displayNotice() {
  if (!bulletin || busy || choosingRoot || dlg.open || !data.crew || document.hidden) return;
  const id = String(bulletin.id);
  pendingNotice = false;
  pop('地勤站公告','<article class="bulletin"><h3></h3><div></div></article>',btn('知道了','close','btn red'));
  const box = dlg.querySelector('.bulletin');
  box.firstChild.textContent = bulletin.title;
  box.lastChild.textContent = bulletin.body;
  requestAnimationFrame(()=>requestAnimationFrame(()=>{
    if(dlg.open && box.isConnected && box.getClientRects().length && !document.hidden)
      post('notice-read',{id});
  }));
}
function maybeNotice(){
  if(pendingNotice) setTimeout(()=>{if(pendingNotice) displayNotice()},120);
}
dlg.addEventListener('close',maybeNotice);
document.addEventListener('visibilitychange',maybeNotice);
function receiveDiscovery(d){
  if(d.type==='crew-toast'){
    const msg=dlg.open && dlg.querySelector('[data-update-message]');
    if(msg) msg.textContent=d.message; else show(d.message);
    return true;
  }
  if(d.type==='crew-notice'){bulletin=d.notice;pendingNotice=!!(bulletin && d.unread);maybeNotice()}
  else if(d.type==='crew-resources')resourceState=d;
  else return false;
  document.querySelectorAll('[data-supply]').forEach(el=>el.innerHTML=resourceContents(el.classList.contains('first')));
  return true;
}
const riskCopy = '<p>测试版不稳定，可能闪退或出现功能异常。请先备份存档。回退仅恢复启动器，不恢复游戏、模组或存档。</p><p>页面打不开？按住 Shift 启动测试版，可回退到已备份的稳定版。</p>'+
  '<div>反馈 QQ 群　535533067　'+btn('复制群号','gc-qq','btn')+'</div>';
function betaCard(s,locked){
  const offer=s.betaOffer, rollback=s.runningBeta && s.rollbackVersion && s.rollbackKey;
  const held=['ready','paused','retry'].includes(s.phase);
  return '<div class="pilot"><div><b>测试版</b><span>'+
    (offer ? 'v'+esc(offer.version) : esc(s.betaStatus||'手动检查可查看测试版'))+'</span>'+
    (offer && s.betaKey ? btn('查看测试版','gc-beta-view','btn',off(locked||held)) : '') +
    (rollback ? btn('回退稳定版 v'+esc(s.rollbackVersion),'gc-rollback','btn',off(locked)) : '')+
    '</div>'+(s.runningBeta ? riskCopy : '')+
    (s.available?.channel==='beta' && s.stableOffer ? '<small>稳定版 v'+esc(s.stableOffer.version)+' 可用</small>':'')+
    '<small data-update-message role="status"></small></div>';
}
function pilotClick(k){
  const s=data.crew;
  if(k==='notice-show'){displayNotice();return true}
  if(k.startsWith('resources-')||k==='gc-qq'){post(k);return true}
  if(k==='gc-beta-view'||k==='gc-rollback'){
    const rollback=k==='gc-rollback';
    if(!dlg.open || !dlg.querySelector('.crew') || !(rollback?s.rollbackKey:s.betaKey))return true;
    leaveMirror();
    pop(rollback?'回退到稳定版':'试用地勤站测试版',
      '<div class="pilot confirm"><strong>当前 '+(s.runningBeta?'测试版':'稳定版')+' v'+esc(s.current)+' → '+
      (rollback?'稳定版 v'+esc(s.rollbackVersion):'测试版 v'+esc(s.betaOffer.version))+'</strong>'+
      (rollback?(usingR5()?'<p>建议先到下载中心撤回陆战 AI 2.3.0，旧版可能无法管理它。</p>':'')+'<p>只恢复启动器，游戏、模组和存档保持原样。地勤站将退出并自动重启。</p>':'<p class="pilot-notes">'+esc(cleanReport(s.betaOffer.notes))+'</p>'+riskCopy)+'<small role="status" data-update-message></small></div>',
      (rollback?btn('确认回退并重启','gc-rollback-confirm','btn red'):btn('我已了解，下载测试版','gc-beta-accept','btn red'))+btn('返回','crew'));
    dlg.querySelector('.pilot').dataset.key=rollback?s.rollbackKey:s.betaKey;
    return true;
  }
  if(k==='gc-beta-accept'||k==='gc-rollback-confirm'){
    const box=dlg.querySelector('.pilot.confirm');
    if(!dlg.open||!box||busy)return true;
    const id=box.dataset.key;
    if(!id || id!==(k==='gc-beta-accept'?s.betaKey:s.rollbackKey)){
      box.querySelector('small').textContent='状态已变化，请返回重新确认。';return true
    }
    box.dataset.key='';post(k,{id,on:true});crewOpen();return true;
  }
  return false;
}
