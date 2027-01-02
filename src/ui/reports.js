// SPDX-License-Identifier: GPL-3.0-only
function cleanReport(value) {
  return String(value??'')
    .replace(/-----BEGIN [^\n]*PRIVATE KEY-----[\s\S]*?(?:-----END [^\n]*PRIVATE KEY-----|$)/gi,'[密钥已隐藏]')
    .replace(/(https?:\/\/)[^\s/@]+@/gi,'$1')
    .replace(/(https?:\/\/[^\s?#]+)[?#][^\s]*/gi,'$1')
    .replace(/(?:\b(?:authorization|cookie|(?:access|refresh|auth|id)[-_ ]?token|token|password|passwd|secret|sessionid|api[-_ ]?key|pwd)|密码|提取码|令牌)["']?\s*[:=][^\r\n]*|\b(?:bearer|basic)\s+[^\r\n]+|(?:github[-_]pat[-_]|gh[pousr]_|sk-)[a-z0-9_-]{8,}|eyJ[a-z0-9_-]+\.[a-z0-9_-]+\.[a-z0-9_-]+/gi,'[凭证已隐藏]');
}
const reportTexts=new WeakMap();
let nextReport='';
function bindReport(parent){
  const box=parent.querySelector('.advanced');
  if(box && nextReport){
    reportTexts.set(box,nextReport);
    box.querySelector('.report').textContent=nextReport;
  }
  nextReport='';
}
function advanced(d) {
  nextReport=cleanReport(d.details??d.message)||'没有收到更多技术信息。';
  const id=/^[a-f0-9]{32}$/.test(d.reportId)?d.reportId:'';
  return '<details class="advanced" data-rid="'+id+'"><summary>高级信息</summary>'+
    '<div class="copy-row"><span role="status" aria-live="polite">可选中文字，按 Ctrl+C 或右键复制</span>'+
    btn('复制详情','detail-copy','btn')+'</div><div tabindex="0" class="report" aria-label="完整技术信息">'+
    esc(nextReport)+'</div></details>';
}
const reportBlock=(text,d)=>'<div class="install-review"><div class="ir-important">'+esc(cleanReport(text))+'</div>'+advanced(d)+'</div>';
const traceRow=/^(?:at\s+\S+\(|File\s+".+", line|Traceback|---|\.\.\.)|Exception(?:\b|:)|\[0x[0-9a-f]+\]|\bSystem\.\w+\./i;
const cautions=/未保存|不可|不能|覆盖|风险|警告|提示|移除|删除|替换|备份|存档|依赖|等待|缺少|不兼容|冲突|重启|恢复|撤销|停用|禁用|需要|必须|禁止|信任|失败|中断|只读|丢失|无法|签名|校验|不支持|损坏|注意|取消|阻止|暂未|回退/;
function compactLine(value,limit=112) {
  let line=cleanReport(value).trim();
  if(!line)return '';
  line=line.replace(/(?:\s+at\s+\w+\.|\s+Traceback|\s+File ".+", line).*$/i,'')
    .replace(/[a-z]:[\\/][^\r\n，。]*[\\/]([^\\/\s，。]+)/ig,'…/$1')
    .replace(/\S{74,}/gu,word=>word.slice(0,24)+'…'+word.slice(-20));
  return line.length>limit?line.slice(0,limit-1)+'…':line;
}
const technical=line=>traceRow.test(line)||/<[a-z/]|[a-z]:[\\/].*\.(?:blk|json|dll|py|log)|(?:content|pkg_dev|work)\/|\bmissing_\w+|\S{90,}|\w+Error:/i.test(line);
function riskLabels(text){
  return ['未保存','不可撤销','无法撤销','覆盖','删除','丢失','存档','依赖','冲突','禁止','签名','失败','中断','不兼容','缺少','备份','恢复','停用','警告'].filter(k=>text.includes(k)).join('、');
}
function shortReport(text,fallback){
  if(!text.trim())return fallback;
  if(text.length<=215)return text.trim();
  return compactLine(text.split('\n')[0],84)+'\n'+(riskLabels(text)?'请核对：'+riskLabels(text)+'。':'')+'完整内容见高级信息。';
}
function briefLines(raw,context=false){
  const lines=cleanReport(raw).split(/\r?\n/).map(l=>l.trim()).filter(Boolean);
  const risks=[],info=[];
  for(const line of lines){
    if(technical(line)){
      const labels=riskLabels(line);
      if(labels)risks.push('请核对：'+labels+'。');
      if(line.includes('missing_texture_pack'))risks.push('存在纹理相关提示，部分贴图可能显示异常。');
      continue;
    }
    if(traceRow.test(line)||/^(?:SHA-?256\s*[:：\s]|[a-f0-9]{64}\b)/i.test(line))continue;
    const plain=compactLine(line);
    if(cautions.test(line))risks.push(plain);
    else if(context && info.length<3 && (line===lines[0] && /[一-龥]|^https?:|^\w+:|\.(zip|rar|7z)$/.test(line)||/版本|安装到|新增|受影响|→|来源|已|适用/.test(line)))info.push(plain);
  }
  const unique=[...new Set(risks)];
  if(unique.length>6) {
    const categories=['未保存','不可撤销','覆盖','删除','丢失','存档','依赖','冲突','禁止','签名','失败','中断','不兼容','缺少','备份','恢复','停用','警告'];
    const labels=categories.filter(k=>unique.some(l=>l.includes(k)));
    return [...info.slice(0,1),...unique.slice(0,1),'共 '+unique.length+' 条注意事项'+(labels.length?'，涉及'+labels.join('、'):'')+'。请先展开高级信息逐项核对。'].join('\n');
  }
  return shortReport([...new Set([...info,...unique])].join('\n'),'');
}
function reportIntro(raw,failed=false) {
  const text=cleanReport(raw).trim();
  const first=text.split(/\r?\n/).find(line=>/[\u4e00-\u9fff]/.test(line)&&!technical(line)&&!/^\s*[A-Z]:\\/i.test(line));
  if (/missing_grp_model|缺少载具或武器模型/.test(text))return '缺少载具或武器模型。请核对游戏资源和模组依赖后重试。';
  if (/UnauthorizedAccessException|Access is denied|PermissionError/i.test(text))return '文件访问受限，请检查文件夹权限和占用情况后重试。';
  if (/HttpRequestException|连接超时|网络异常|无法连接/.test(text))return '连接未完成，请检查网络或更换下载线路后重试。';
  if(first)return compactLine(first);
  return failed?'操作未完成，原因暂时无法确定。请刷新状态后重试，仍有问题可导出日志。':'请展开高级信息核对实际处理结果。';
}
function askReport(d){
  const title=d.title, raw=cleanReport(d.details), options=d.buttons.length;
  if(options && raw.length<110 && !technical(raw) && /[一-龥]/.test(raw) && !/预览|回退|安装|启用|下载|恢复|替换|冲突|升级|卸载|撤销|更新|整理|修复|生效/.test(title))
    return '<div class="report">'+esc(raw)+'</div>';
  if(title==='模组兼容提示')return '<section class="install-review"><div class="ir-important">以下模组可能影响本次游戏</div><div class="ir-resource" style="max-height:32vh;overflow:auto;overflow-wrap:anywhere;white-space:pre-wrap">'+esc(raw)+'</div><div class="ir-resource">取消后可调整模组。继续仍会执行游戏自身检查。</div></section>';
  if(title==='安装并启用资源'&&raw.includes('WTX 纯资源 · ')){
    const packages=raw.split('\n').filter(x=>x.startsWith('WTX 纯资源 · '));
    return reportBlock('含 '+packages.length+' 个 WTX 纯资源包。按 OpenWT 模组安装，不保留 WTX 加载顺序。\n'+briefLines(raw,true),d);
  }
  if(title==='环境修复预览'||title==='撤回上次环境修复')
    return reportBlock(raw.split('\n').slice(0,3).join('\n'),d);
  if(title==='完成卸载 · 陆战 AI'||title==='陆战 AI 卸载未完成')
    return reportBlock(raw.split('\n').slice(0,2).join('\n'),d);
  const info=briefLines(raw,true);
  let intro;
  if(title==='环境检查通过')intro='本次环境检查已通过，可以返回首页启动游戏。\n'+briefLines(raw);
  else if(/选择生效|冲突/.test(title))intro='多个模组修改了同一项内容。请选择要保留的效果，或取消操作。\n'+info;
  else if(/强制卸载/.test(title)||raw.includes('强制卸载不可'))intro='强制卸载无法撤销，请先备份存档。\n'+info;
  else if(options)intro=info||'确认前请先核对高级信息；不确定时请选择取消。';
  else if(/本次文件变更|更新日志/.test(title))intro='展开高级信息查看完整清单。关闭后返回预览。\n'+briefLines(raw);
  else intro=info||reportIntro(raw);
  if(options && /安装/.test(title)){
    const scopes=raw.split('\n').filter(l=>l.startsWith('瞄具范围：'));
    if(scopes.length)intro=scopes.slice(0,2).map(l=>compactLine(l,88)).join('\n')+(scopes.length>2?' 等 '+scopes.length+' 个包':'')+'\n'+intro;
  }
  return reportBlock(shortReport(intro,'请展开高级信息核对。'),d);
}
function environmentReport(d){
  pop(d.title,reportBlock(d.summary,d)+'<small data-diagnostic-result role="status">诊断日志仅保存在本机</small>',
    (d.recovery?btn('恢复中断事务','envRecover','btn red'):d.canUndo?btn('撤回上次修复','owUndoEnv','btn'):'')+
    btn('导出日志','diagnostic-export','btn')+btn('关闭','close','btn'));
}
function errorReport(d){
  const lines=cleanReport(d.message).split('\n');
  const heading=d.diagnostic?lines.shift():'';
  const title=d.diagnostic?(technical(heading)||!/[一-龥]/.test(heading)?'启动检查未完成':compactLine(heading,54)):'操作提示';
  const intro=d.diagnostic?lines.filter(l=>!/^日志位置/.test(l)&&!technical(l)&&/[一-龥]/.test(l)).slice(0,4).map(l=>compactLine(l)).join('\n'):
    [...new Set([reportIntro(d.message,true),...briefLines(d.message).split('\n')])].join('\n');
  const tips=d.diagnostic?'<small data-diagnostic-result role="status">日志仅保存到本机</small>':'';
  pop(title||'检查未完成',reportBlock(shortReport(intro,'原因尚未确定，请导出日志后反馈。'),d)+tips,
    (data.open&&d.diagnostic?btn('尝试修复环境','owRepairEnv','btn red'):'')+
    (d.diagnostic?btn(ic('down')+'导出日志','diagnostic-export','btn'):'')+
    btn('反馈问题','report-launcher','btn')+btn('关闭','close','btn'));
}
function resultReport(d){
  const msg=cleanReport(d.message);
  const title=d.operation?.startsWith('fix')?'综合补丁 · 操作结果':
    /owInstall|owUninstall|hubInstall/.test(d.operation)?'模组 · 操作结果':'操作结果';
  const intro=[...new Set([reportIntro(msg),...briefLines(msg).split('\n')])].join('\n');
  pop(title,reportBlock(shortReport(intro,'处理结果尚未确认，请刷新状态。'),d));
}
function copyResult(box,ok){
  if(!box?.isConnected || !dlg.open)return;
  clearTimeout(box.wait);
  const button=box.querySelector('button');
  button.disabled=false;
  box.querySelector('[role=status]').textContent=ok?'详情已复制':'复制失败，已选中详情，请按 Ctrl+C';
  if(!ok){
    const text=box.querySelector('.report');text.focus();
    const range=document.createRange();range.selectNodeContents(text);
    const sel=window.getSelection();sel.removeAllRanges();sel.addRange(range);
  }
}
async function copyDetail(box){
  const button=box.querySelector('button');
  if(button.disabled)return;
  button.disabled=true;
  const body=reportTexts.get(box)??box.querySelector('.report').textContent;
  try{await navigator.clipboard.writeText(body);copyResult(box,true)}
  catch{
    if(!box.isConnected||!dlg.open)return;
    if(box.dataset.rid){
      try{
        box.wait=setTimeout(()=>copyResult(box,false),2000);
        bridge.postMessage({action:'report-clipboard',id:box.dataset.rid});return;
      }catch{}
    }
    copyResult(box,false);
  }
}
dlg.addEventListener('contextmenu',e=>{
  const text=e.target.closest('.advanced .report');
  if(!text)return;
  e.preventDefault();
  const box=text.closest('details'),sel=window.getSelection();
  if(sel.isCollapsed||!text.contains(sel.anchorNode)||!text.contains(sel.focusNode))return;
  let ok=false;
  try{ok=document.execCommand('copy')}catch{}
  box.querySelector('[role=status]').textContent=ok?'已复制选中内容':'请按 Ctrl+C 复制所选内容';
});
dlg.addEventListener('close',()=>{
  const box=dlg.querySelector('.advanced');
  if(!dlg.open&&box?.dataset.rid)bridge.postMessage({action:'report-end',id:box.dataset.rid});
});
