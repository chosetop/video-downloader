const $ = (s, root=document) => root.querySelector(s);
const $$ = (s, root=document) => Array.from(root.querySelectorAll(s));
const stage = $('#shell'), popup = $('#popup'), tip = $('#tip'), live = $('#live');
const native = window.webkit?.messageHandlers?.picode || window.chrome?.webview;
const send = (action, fields={}) => native.postMessage({action, ...fields});
const esc = s => String(s ?? '').replace(/[&<>"']/g,c=>({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;',"'":'&#39;'}[c]));
const L = (zh,en) => prefs.lang === 'en' ? en : zh;
const icon = (n,size=18,cls='') => `<svg class="icon ${cls}" aria-hidden="true" width="${size}" height="${size}" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.85" stroke-linecap="round" stroke-linejoin="round">${I[n]}</svg>`;
const button = (action,body,hint='',cl='',attrs='') => `<button type="button" data-act="${action}" class="${cl}" ${hint ? `aria-label="${esc(hint)}" title="${esc(hint)}"`:''} ${attrs}>${body}</button>`;
const toolbtn = (action,glyph,hint,cl='') => button(action,icon(glyph),hint,'iconbtn '+cl);
const prefs = {theme:'post',lang:'zh',scheme:'light',folder:'',windows:false,login:''};
// The host owns file paths and runs one transfer. Switching views only redraws that transfer.
let raw='', quality=0, status='ready', phase='reading', value=null, result=null, mediaTitle='', tipTimer, lastFocus;
let sequence=0, dropTimer;
const busy = () => ['active','paused','stopping'].includes(status);
const ready = () => status==='ready';
const done = () => status==='done';
const dark = () => prefs.scheme==='dark';
const glass = () => prefs.theme==='glass';
const folderName = () => prefs.folder.split(/[\\/]/).filter(Boolean).pop() || prefs.folder;
const qualities = () => [L('最高可用','Best available'),'1080p','720p'];
const qualityText = () => quality ? qualities()[quality] : L('最佳','Best');
const isGif = () => phase==='gif' || result?.gif === true;
const sizeText = () => result?.bytes ? (result.bytes>=1000000 ? (result.bytes/1000000).toFixed(2).replace(/\.?0+$/,'')+' MB' : Math.ceil(result.bytes/1000)+' KB') : '';
const phaseText = () => status==='stopping' ? L('正在取消','Cancelling') : status==='paused' ? L('已暂停','Paused') :
    ({reading:L('解析链接','Reading link'),fetch:L('下载中','Downloading'),merge:L('合并音视频','Merging tracks'),
      check:L('检查文件','Checking file'),convert:L('转换为 MP4','Converting to MP4'),gif:L('压缩动图','Compressing GIF'),
      auth:L('正在用浏览器登录状态重试','Retrying with browser sign-in'),resume:L('正在继续','Resuming')})[phase] || L('处理中','Processing');
const stageLabel = () => `${phaseText()}${value == null?'':' · '+value+'%'}`;
const actionTitle = () => busy() ? (status==='stopping'?phaseText():status==='paused'?L('继续','Resume'):L('暂停','Pause')) :
    done()?L('显示文件','Show file'):raw.trim()?L('开始下载','Download'):L('粘贴链接','Paste link');
const actionIcon = () => busy() ? (status==='paused'?'play':status==='stopping'?'square':'pause') :
    done()?'folder-open':raw.trim()?(glass()?'arrow-down':'download'):'clipboard';

function parseLink(text) {
    const match = text.replace(/\\:\/\//g,'://').match(/https?:\/\/[^\s<>"“”‘’，。；！、（）【】《》「」]+/i);
    if(!match) return null;
    let part=match[0].replace(/[.,;!]+$/,'');
    for(const [a,b] of [['(',')'],['[',']'],['{','}']]) {
        if(!part.endsWith(b))continue;
        let excess=0, n=part.length;
        for(const ch of part)excess+=(ch===b)-(ch===a);
        while(excess-- > 0 && part[n-1]===b)n--;
        part=part.slice(0,n);
    }
    try {
        const u=new URL(part);
        if(u.hostname && !u.username && !u.password && ['http:','https:'].includes(u.protocol)) return {url:u, text:part};
    } catch {}
    return null;
}
// Keep the original spelling for downloads and reuse the parsed URL for the current input.
let parsedText, parsed;
function link() {
    if(parsedText!==raw) { parsed=parseLink(raw);parsedText=raw }
    return parsed;
}
const extract=text=>parseLink(text)?.text || '';
const host=()=>link()?.url.hostname.replace(/^www\./,'') || '';
function platform() {
    const domain=host();
    for (const [pattern, label] of [
        [/^(?:.+\.)?(x|twitter)\.com$|^video\.twimg\.com$/i,'X'],
        [/^(?:.+\.)?(youtube\.com|youtu\.be)$/i,'YouTube'],
        [/^(?:.+\.)?(bilibili\.com|b23\.tv)$/i,L('哔哩哔哩','Bilibili')],
        [/^(?:.+\.)?douyin\.com$/i,L('抖音','Douyin')],
        [/^(?:.+\.)?(xiaohongshu\.com|xhslink\.com)$/i,L('小红书','RedNote')],
        [/^(?:.+\.)?instagram\.com$/i,'Instagram'],[/^(?:.+\.)?tiktok\.com$/i,'TikTok'],
        [/^(?:.+\.)?vimeo\.com$/i,'Vimeo']]) if(pattern.test(domain)) return label;
    return domain;
}
function sourceName() {
    const name=platform();
    if(name!=='X')return name;
    const post=link().url.pathname.match(/^\/([a-zA-Z0-9_]{1,15})\/status\/[0-9]+/);
    return post ? 'X · @'+post[1] : name;
}
const title = () => result?.file || mediaTitle || sourceName() || L('粘贴或拖入链接','Paste or drop a link');
const description = () => done() ? (result.gif?'GIF':'MP4')+' · '+sizeText() :
    isGif() ? L('GIF · 5 MB 以内','GIF · Under 5 MB') :
    !host() || platform()==='X' ? L('MP4 视频 · X 动图小于 5 MB','MP4 video · X GIFs under 5 MB') :
    L('MP4 视频','MP4 video')+' · '+qualityText();
const logo = () => `<img class="picode" alt="PiCode.ai" draggable="false" src="${ASSET[dark()?'light':'dark']}">`;
function tools() {
    return `<div class="aptools">${button('settings',icon('sliders-horizontal',16)+L('设置','Settings'),
        L('设置 · 主题、语言和外观','Settings · Theme, language and appearance'),'preferences',
        'aria-haspopup="dialog" aria-controls="popup"')}</div>`;
}
function sourceField() {
    const hint=L('粘贴视频链接或分享文字','Paste a video link or shared text');
    return `<div class="urlfield">${icon('link-2',19,'chain')}
        <input type="text" id="link" placeholder="${hint}" maxlength="32768" value="${esc(raw)}" aria-label="${L('视频链接','Video link')}"
        autocomplete="off" autocapitalize="off" spellcheck="false" enterkeyhint="go">
        ${toolbtn('clear','x',L('清空链接','Clear link'),'erase '+(raw?'':'invis'))}
        ${button('paste',icon('clipboard',16)+`<span>${L('粘贴','Paste')}</span>`,L('从剪贴板粘贴','Paste from clipboard'),'paste')}</div>`;
}
function photo() {
    if(result?.thumbnail) {
        const jpeg='data:image/jpeg;base64,'+result.thumbnail;
        return `<span class="framepic result-frame"><img class="soft-copy" src="${jpeg}" draggable="false" alt=""><img src="${jpeg}" draggable="false" alt=""></span>`;
    }
    return `<span class="mediafallback">${icon(glass()?(host()?'video':'link-2'):(host()?'file-video':'package'),glass()?32:24)}</span>`;
}
function meter() {
    return `<div class="meter" role="progressbar" aria-label="${L('下载进度','Progress')}" aria-valuemin="0" aria-valuemax="100"><b></b></div>`;
}
function goButton() {
    const disabled=status==='stopping'?'disabled':'';
    if(glass()) return button('go',`<span class="gel-orb">${icon(actionIcon(),29)}</span>`,
        ready()&&host()?L('点击或下拉下载','Click or pull down to download'):actionTitle(),'gel-btn',disabled);
    const label = !raw.trim()&&ready()?L('开始下载','Download'):actionTitle();
    return button('go',icon(!raw.trim()&&ready()?'download':actionIcon(),21)+`<span>${label}</span>`,label,'mailbutton',disabled);
}
const sitesButton=()=>button('sites',icon('globe',15)+L('支持平台','Supported sites'),'','sites');
const cancelButton=()=>button('cancel',icon('square',15)+L('取消下载','Cancel download'),'','cancel',status==='stopping'?'disabled':'');
const nextButton=()=>button('clear',icon('plus',17)+L('下一条','New download'),'','next');
const loginButton=()=>button('login',icon('user-round',15)+L('登录','Sign-in'),prefs.login,'login',busy()?'disabled':'');
const folderContents=()=>icon('folder',16)+`<span class="fpath">${esc(folderName())}</span>`+icon('chevron-down',13);
function glassView() {
    const heading = done()?L('下载完成','Download complete'):title();
    const sub = done()?`${folderName()} · ${description()}`:description();
    return `<div class="gloss" aria-hidden="true"><i></i></div>
        <header class="gl-head">${logo()}${tools()}</header>
        <div class="gl-stack">
        ${button('preview',`<span class="memory mem-a"></span><span class="memory mem-b"></span><span class="memory mem-c">${photo()}<i></i></span>`,
            host()?L('查看详情','View details'):L('粘贴链接','Paste link'),'prism')}
        ${done()?`<span class="gl-saved">${icon('check',25)}</span>`:''}</div>
        <div class="gl-spec"><h1 title="${esc(heading)}">${esc(heading)}</h1><p>${esc(sub)}</p></div>
        <div class="gl-entry">${ready()?sourceField():`<div class="gl-transfer">${done()?`<span title="${esc(result.file)}">${esc(result.file)}</span>`:
           `<div><span class="phase"></span><span class="pct"></span></div>${meter()}`}</div>`}${goButton()}</div>
        <div class="gl-shelf">${ready()?button('folder',folderContents(),L('保存到 ','Save to ')+prefs.folder,'gl-folder')+
            button('quality',icon('sliders-horizontal',16)+qualityText()+icon('chevron-down',13),L('视频画质','Video quality'),'gl-qual')+
            sitesButton()+(prefs.windows?loginButton():'') : done()?nextButton():cancelButton()}</div>`;
}
const postDescription = () => done()||isGif()?description():host()&&platform()!=='X'?
    L('视频 · ','Video · ')+qualityText():L('MP4 · X 动图 < 5 MB','MP4 · X GIF < 5 MB');
function postView() {
    const heading=done()?L('送到啦！','Delivered!'):status==='paused'?L('歇一会儿','Pit stop!'):
        status==='stopping'?L('取消中','Stopping'):busy()?L('派送中！','On the way!'):L('猫咪快递','Cat Express');
    const subtitle=done()?L('文件已存好，去看看吧。','Signed for. Your file is ready.'):
        busy()?'<span class="phase"></span><span class="pct"></span>':host()?L('把邮票拖给我，马上出发！','Drag the stamp to me!'):L('给我一个链接，视频送到家。','From a link to your folder.');
    const parcel = done()?`<div class="parcel-file">${icon('package-check',22)}<b title="${esc(result.file)}">${esc(result.file)}</b><span>${sizeText()}</span></div>`:
        busy()?`<div class="roadtrip"><div class="tripline">${meter()}<span class="parcel"><i>${icon('package',22)}</i></span></div><span>${icon('house',20)}</span></div>`:sourceField();
    const label=done()?(sourceName()||L('下载完成','Download complete')):host()?title():L('等待链接','Ready for a link');
    const stampTitle=ready()&&host()?L('点击查看链接，或把邮票拖给猫咪','View link or drag the stamp to the cat'):
        host()?L('查看详情','View details'):L('粘贴链接','Paste link');
    const locked=ready()?'':'disabled';
    return `<div class="post-world">${landscape()}
        <header class="ps-head">${logo()}${tools()}</header>
        <div class="ps-title"><div class="mail-id"><b></b> CAT POST <b></b></div><h1>${heading}</h1><p>${subtitle}</p></div>
        <div class="rider"><span></span><img draggable="false" src="${ASSET.cat}" alt=""></div>
        ${done()?`<div class="postseal">✓<br>${L('已签收','SIGNED')}</div>`:''}</div>
        <div class="airband"></div><div class="paper">${parcel}
        <div class="postal-grid"><div class="ps-mini">${button('preview',photo(),stampTitle,'stamp')}
            <div><h2 title="${esc(label)}">${esc(label)}</h2><p>${esc(postDescription())}</p></div></div>
            <div class="post-settings"><div><span>${L('送到','To')}</span>
            ${button('folder',folderContents(),L('保存到 ','Save to ')+prefs.folder,'destination',locked)}</div>
            <div><span>${L('画质','Quality')}</span>
            ${button('quality',(isGif()?L('自动压缩','Auto GIF'):qualityText())+icon('chevron-down',13),L('视频画质','Video quality'),'choose',locked)}</div></div>
            <div class="ps-submit">${goButton()}</div>
        </div>
        <footer class="ps-foot"><div class="post-actions">${busy()?cancelButton():done()?nextButton():sitesButton()+(prefs.windows?loginButton():'')}</div>
        <span class="tracking">${L('包裹编号','PARCEL NO.')} PC-${String(sequence+Number(ready())).padStart(3,'0')} <i></i></span></footer>
        </div>`;
}

function paintProgress() {
    const meterEl=$('.meter');
    if(meterEl) {
        const track=meterEl.parentElement;
        track.classList.toggle('unknown',value==null);
        meterEl.firstElementChild.style.transform='scaleX('+(value==null?1:value/100)+')';
        const parcel=$('.parcel',track);
        if(parcel) parcel.style.transform='translateX('+(value||0)+'%)';
        if(value==null) meterEl.removeAttribute('aria-valuenow');
        else meterEl.setAttribute('aria-valuenow',value);
        meterEl.setAttribute('aria-valuetext',stageLabel());
        $('.phase').textContent=phaseText();
        $('.pct').textContent=value==null?'':(glass()?'':' · ')+value+'%';
    }
}
function render(animate=false,keepInput=false) {
    const field=keepInput?$('#link'):null;
    const editing=field && document.activeElement===field;
    const start=field?.selectionStart,end=field?.selectionEnd;
    $('.stamp-ghost')?.remove();
    document.documentElement.lang=prefs.lang==='en'?'en':'zh-CN';
    document.documentElement.dataset.mode=prefs.theme;
    document.documentElement.dataset.scheme=prefs.scheme;
    document.documentElement.style.colorScheme=prefs.scheme;
    document.title=L('视频下载器','Video Downloader')+' · PiCode';
    const scene=document.createElement('div');
    scene.className=`scene ${prefs.theme} ${animate?'enter':''} state-${status} ${host()?'':'empty'}`;
    scene.innerHTML=`<article class="machine" aria-label="${L('视频下载器','Video Downloader')}">${glass()?glassView():postView()}</article>
      <div class="dropguide">${icon('link-2',30)}${L('松开以载入链接','Release to load link')}</div>`;
    const replacement=field && $('#link',scene);
    if(replacement) {
        field.placeholder=replacement.placeholder;
        field.setAttribute('aria-label',replacement.getAttribute('aria-label'));
        replacement.replaceWith(field);
    }
    stage.replaceChildren(scene);
    if(editing && field.isConnected){field.focus({preventScroll:true});field.setSelectionRange(start,end)}
    bindMechanics();
    paintProgress();
    if(popup.open && popup.classList.contains('preferences-panel')){lastFocus=$('.preferences');locateSettings()}
}
function toast(text) {
    clearTimeout(tipTimer);tip.textContent=text;tip.classList.add('show');
    tipTimer=setTimeout(()=>tip.classList.remove('show'),3000);
}
function modal(title,body,kind='') {
    if(!popup.open) lastFocus=document.activeElement;
    popup.className=kind;
    popup.style.cssText='';
    popup.innerHTML=`<div class="dialoghead"><h2 id="dialog-label">${esc(title)}</h2>${toolbtn('close','x',L('关闭','Close'))}</div><div class="dialogbody">${body}</div>`;
    if(!popup.open) popup.showModal();
    ($('[autofocus]',popup)||$('button',popup))?.focus({preventScroll:true});
}
function details() {
    if(!host()) return send('paste');
    modal(done()?L('文件详情','File details'):L('链接详情','Link details'),
        (result?.thumbnail?`<div class="previewer">${photo()}</div>`:'')+
        `<p class="detail-title">${esc(title())}</p><p>${esc(description())}</p>
        <p class="rawtext">${esc(link()?.text)}</p>
        <div class="filespec">${icon('folder',17)}${esc(prefs.folder)}</div>`+
        (busy()?'':button('go',icon(actionIcon())+actionTitle(),'','positive wide')));
}
function locateSettings() {
    if(!popup.open || !popup.classList.contains('preferences-panel'))return;
    const trigger=$('.preferences');
    const r=trigger.getBoundingClientRect();
    const x=Math.max(10,Math.min(window.innerWidth-popup.offsetWidth-10,r.right-popup.offsetWidth));
    const y=Math.max(10,Math.min(window.innerHeight-popup.offsetHeight-10,r.bottom+9));
    popup.style.left=x+'px';popup.style.top=y+'px';
}
window.addEventListener('resize',locateSettings);
function settings(focus) {
    const themes=[['post',L('猫咪快递','Cat Express')],['glass',L('液态玻璃','Liquid Glass')]];
    const cards=themes.map(([key,label])=>button('skin:'+key,
        `<span class="swatch art-${key}">${key==='post'?`<img alt="" src="${ASSET.cat}" draggable="false">`:''}</span><span>${label}</span>`+
        (prefs.theme===key?`<i>${icon('check',12)}</i>`:''),label,'theme-card',`aria-pressed="${prefs.theme===key}"`)).join('');
    const segment=(name,items)=>`<div class="seg" role="group" aria-label="${name}">${items.map(([action,label,selected])=>
        button(action,label,name+' · '+label,'',`aria-pressed="${selected}"`)).join('')}</div>`;
    const lang=L('语言','Language'),appearance=L('外观','Appearance');
    modal(L('设置','Settings'),`
        <div class="themes" role="group" aria-label="${L('主题','Theme')}">${cards}</div>
        <div class="prefrow"><label>${icon('globe',16)}${lang}</label>${segment(lang,[['lang:zh','中文',prefs.lang==='zh'],['lang:en','English',prefs.lang==='en']])}</div>
        <div class="prefrow"><label>${icon(dark()?'moon':'sun',16)}${appearance}</label>${segment(appearance,[['scheme:light',L('浅色','Light'),!dark()],['scheme:dark',L('深色','Dark'),dark()]])}</div>
        <div class="pref-bottom">${button('help',icon('keyboard',16)+L('操作与快捷键','How to use')+icon('chevron-right',15),'','menuline')}</div>`,'preferences-panel');
    lastFocus=$('.preferences');
    locateSettings();
    if(focus) $('[data-act="'+focus+'"]',popup)?.focus({preventScroll:true});
}
function options(key) {
    if(key==='quality') {
        modal(L('视频画质','Video quality'),`<div class="menuitems">
        ${qualities().map((q,i)=>button('q:'+i,icon('monitor')+q+icon(quality===i?'check':'chevron-right',16),'','menuline '+(quality===i?'choice':''))).join('')}</div>
        <p class="smallnote">${L('画质仅影响视频。X 动图自动压缩为小于 5 MB 的循环 GIF。','Quality applies to video. Animated GIFs from X are saved as loops under 5 MB.')}</p>`);
    } else if(key==='help') {
        const rows=[[prefs.windows?'Ctrl V':'⌘ V',L('粘贴链接或分享文字','Paste a link or shared text')],['↵',L('开始、暂停或继续','Start, pause or resume')],[prefs.windows?'Ctrl ⇧ T':'⌘ ⇧ T',L('切换主题','Switch theme')],['Esc',L('关闭弹窗','Dismiss a dialog')]];
        modal(L('操作与快捷键','How to use'),`<p>${glass()?L('可以把链接拖进窗口，点击或向下拉蓝色箭头开始下载。','Drop a link into the window, then tap or pull down the blue arrow.'):L('粘贴或拖入链接，点「开始下载」，也可以把邮票拖给猫咪。','Paste or drop a link. Click Download or drag the stamp to the cat.')}</p>
        <p class="smallnote">${L('视频保存为 MP4。X 动图自动保存为小于 5 MB 的 GIF。','Videos save as MP4. GIFs from X are saved under 5 MB.')}</p>
        ${rows.map(([keys,action])=>`<div class="shortcutrow"><span>${action}</span><kbd>${keys}</kbd></div>`).join('')}
        <p class="smallnote">${L('在右上角的「设置」里切换主题，下载会继续。','Switch themes in Settings without interrupting a download.')}</p>`);
    }
}
// Keep the live input (IME, selection and history) when the surrounding UI is unchanged.
function edit(text) {
    const previous=sourceName(), filled=!!raw.trim();
    raw=text;
    const current=sourceName();
    if(!!current!==!!previous || filled!==!!raw.trim())render(false,true);
    else if(current!==previous) {
        const heading=$('.ps-mini h2, .gl-spec h1');
        heading.title=heading.textContent=current;
        heading.nextElementSibling.textContent=glass()?description():postDescription();
    }
    $('.erase')?.classList.toggle('invis',!raw);
}
function resetTask(text='') {
    const field=$('#link');
    if(ready() && field) {
        field.value=text;
        return edit(text);
    }
    if(done())send('reset');
    raw=text;status='ready';phase='reading';value=null;result=null;mediaTitle='';
    render();
}
function loadLink(text) {
    if(busy()) return;
    const url=extract(String(text||'').slice(0,32768));
    if(!url){toast(L('没有找到有效链接，请粘贴 HTTP 或 HTTPS 网址。','Paste a valid HTTP or HTTPS link.'));$('#link')?.focus();return}
    resetTask(url);$('#link').focus({preventScroll:true});$('#link').select();
}
function go() {
    if(done()) return send('reveal');
    if(busy()) {if(status!=='stopping') send(status==='paused'?'resume':'pause');return}
    if(!raw.trim() && glass()) return send('paste');
    const url=link()?.text;
    if(!url){toast(L('请先粘贴有效的视频链接。','Paste a valid video link first.'));$('#link')?.focus();return}
    raw=url;status='active';phase='reading';value=null;mediaTitle='';result=null;sequence++;
    render();live.textContent=phaseText();
    send('start',{url,quality});
}
function handle(key) {
    if(!key) return;
    const [action,arg]=key.split(':');
    if(action==='settings') return settings();
    if(action==='lang'||action==='scheme') {
        if(prefs[action]!==arg){
            prefs[action]=arg;
            render(false,true);
            send('preference',{key:action,value:arg});
        }
        settings(key);
        return;
    }
    if(popup.open) popup.close();
    if(action==='close') return;
    if(action==='skin' && ['glass','post'].includes(arg)) {
        if(arg===prefs.theme)return;
        prefs.theme=arg;
        render(true,true);
        send('preference',{key:'theme',value:arg});
        lastFocus=$('.preferences');
        return;
    }
    if(action==='preview') return details();
    if(action==='go') return go();
    if(action==='cancel' && busy() && status!=='stopping') {
        status='stopping';value=null;render();send('cancel');return;
    }
    if(action==='help') return options(action);
    if(action==='sites') return send(action);
    if(busy()) return;
    if(action==='clear') {resetTask();$('#link')?.focus();return}
    if(action==='folder' || action==='login' || action==='paste') return send(action);
    if(!ready()) return;
    if(action==='quality') return options(action);
    if(action==='q' && /^[012]$/.test(arg)) {
        quality=Number(arg);render();live.textContent=qualities()[quality];
    }
}
function failure(message) {
    if(message.transfer) resetTask(raw);
    const interrupted=message.transfer && !message.login && !message.folder &&
        /UNEXPECTED_EOF|ConnectionResetError|Connection reset|connection (?:was )?(?:aborted|refused)|timed out|network is unreachable|temporary failure in name resolution|unable to resolve host|remote end closed|nodename nor servname/i.test(message.text);
    if(interrupted){
        const site=platform() || L('网站','the site');
        const note=L('连接 '+site+' 时中断了。请检查网络后重试。','The connection to '+site+' was interrupted. Check your network and try again.');
        modal(L('连接中断','Connection interrupted'),`<p class="problem">${esc(note)}</p><div class="retry-row">
            ${button('close',L('取消','Cancel'),'','secondary')}${button('go',icon('rotate-ccw',16)+L('重试','Retry'),'','positive')}</div>`);
        return;
    }
    modal(L('操作未完成','Could not complete the action'),`<p class="problem">${esc(message.text)}</p>`+
        (message.folder?button('folder',icon('folder')+L('更改位置','Choose folder'),'','positive wide'):
        message.login&&prefs.windows?button('login',icon('user-round')+L('选择登录方式','Choose sign-in method'),'','positive wide'):
        button('close',L('知道了','OK'),'','positive wide')));
}
function receive(m) {
    switch(m.type) {
    case 'prefs':
        if(!stage.firstElementChild || Object.keys(m.prefs).some(k=>prefs[k]!==m.prefs[k])) {
            Object.assign(prefs,m.prefs);
            render(false,true);
        }
        break;
    case 'restore':
        raw=m.url;quality=m.quality;status='active';phase='reading';sequence=1;render();break;
    case 'paste': loadLink(m.text);break;
    case 'progress':
        if(!busy() || status==='stopping') return;
        if(m.title)mediaTitle=m.title;
        if(status==='paused')return;
        const next=Number.isFinite(m.value)?Math.min(100,Math.max(0,Math.floor(m.value))):null;
        if(!m.title && phase===m.phase && value===next)return;
        const refresh=isGif()!==(m.phase==='gif');
        const announce=phase!==m.phase || m.title;
        phase=m.phase;value=next;
        if(announce)live.textContent=phaseText();
        if(refresh)render();
        else {
            if(m.title) {
                const heading=$('.ps-mini h2, .gl-spec h1');
                heading.title=heading.textContent=title();
            }
            paintProgress();
        }
        break;
    case 'paused': case 'resumed':
        if(!busy()||status==='stopping')return;
        status=m.type==='paused'?'paused':'active';
        if(status==='active' && value==null && phase==='reading')phase='resume';
        render();live.textContent=phaseText();break;
    case 'done':
        if(popup.open && !popup.classList.contains('preferences-panel')) popup.close();
        status='done';result=m;value=100;render();
        live.textContent=L('下载完成。','Download complete.');break;
    case 'cancelled':
        resetTask(raw);toast(L('已取消，链接和设置已保留。','Cancelled. Your link and settings are unchanged.'));break;
    case 'failure': failure(m);break;
    case 'notice':toast(m.text);break;
    }
}

document.addEventListener('click',e=>{
    const b=e.target.closest('button[data-act]');
    if(b&&!b.disabled) handle(b.dataset.act);
    else if(e.target===popup && popup.open){
        const r=popup.getBoundingClientRect();
        if(e.clientX<r.left||e.clientX>r.right||e.clientY<r.top||e.clientY>r.bottom)popup.close();
    }
});
popup.addEventListener('close',()=>{
    if(popup.open) return;
    popup.innerHTML='';
    if(lastFocus?.isConnected) lastFocus.focus({preventScroll:true});
});
document.addEventListener('input',e=>{
    if(e.target.id!=='link'||!ready()||e.isComposing) return;
    edit(e.target.value);
});
document.addEventListener('compositionend',e=>{
    if(e.target.id==='link')e.target.dispatchEvent(new Event('input',{bubbles:true}));
});
document.addEventListener('paste',e=>{
    if(popup.open||busy()) return;
    const text=e.clipboardData?.getData('text/plain')||'';
    if(extract(text)||e.target.id!=='link'){e.preventDefault();loadLink(text)}
});
document.addEventListener('keydown',e=>{
    if(e.defaultPrevented || e.altKey || e.isComposing || e.repeat) return;
    if(popup.open){if(e.key==='Escape'){e.preventDefault();popup.close()}return}
    if(e.ctrlKey || e.metaKey) {
        if(e.key===',') {e.preventDefault();settings();return}
        if(e.shiftKey && e.key.toLowerCase()==='t') {e.preventDefault();handle('skin:'+(glass()?'post':'glass'));return}
        if(e.key.toLowerCase()==='v' && !busy() && e.target.id!=='link') {e.preventDefault();send('paste')}
        return;
    }
    if(e.key==='Enter' && !e.target.closest('button')){e.preventDefault();go()}
    if(e.key==='Escape' && e.target.id==='link') e.target.blur();
});
document.addEventListener('dragover',e=>{
    e.preventDefault();
    if(popup.open||busy())return;
    stage.classList.add('dragging');clearTimeout(dropTimer);
    dropTimer=setTimeout(()=>stage.classList.remove('dragging'),240);
});
document.addEventListener('drop',e=>{
    e.preventDefault();stage.classList.remove('dragging');if(popup.open||busy())return;
    loadLink(e.dataTransfer.getData('text/uri-list')||e.dataTransfer.getData('text/plain'));
});
// A cancelled drag must not translate into a click or suppress the next intentional click.
function preventDragClick(control) {
    const skip=e=>e.stopImmediatePropagation();
    control.addEventListener('click',skip,{once:true});
    setTimeout(()=>control.removeEventListener('click',skip),0);
}
function bindMechanics() {
    const gel=$('.gel-btn');
    if(!ready()||!host())return;
    if(gel){
        let down,offset=0;
        gel.onpointerdown=e=>{
            if(e.button!==0||!e.isPrimary)return;
            down=e.clientY;offset=0;gel.setPointerCapture(e.pointerId);gel.classList.add('pulling');
        };
        gel.onpointermove=e=>{
            if(down==null)return;
            offset=e.clientY-down;
            gel.style.transform='translateY('+Math.max(0,Math.min(55,offset*.74))+'px)';
            gel.classList.toggle('armed',offset>=40);
        };
        gel.onpointerup=()=>{
            if(down==null)return;
            if(offset>=40){go();return}
            if(Math.abs(offset)>6)preventDragClick(gel);
            gel.onpointercancel();
        };
        gel.onpointercancel=gel.onlostpointercapture=()=>{
            down=null;gel.style.transform='';gel.classList.remove('pulling','armed');
        };
    }
    const stamp=$('.stamp'), rider=$('.rider');
    if(!stamp || !rider) return;
    let start,copy,hover=false;
    const clean=()=>{copy?.remove();copy=null;start=null;rider.classList.remove('invite','receive');stamp.classList.remove('holding')};
    stamp.onpointerdown=e=>{
        if(e.button!==0||!e.isPrimary)return;
        start=[e.clientX,e.clientY];stamp.setPointerCapture(e.pointerId);
    };
    stamp.onpointermove=e=>{
        if(!start)return;
        if(!copy&&Math.hypot(e.clientX-start[0],e.clientY-start[1])<7)return;
        if(!copy){
            copy=document.createElement('div');copy.className='stamp-ghost';copy.innerHTML=icon('file-video',27);
            document.body.appendChild(copy);stamp.classList.add('holding');rider.classList.add('invite');
        }
        const b=rider.getBoundingClientRect();
        copy.style.transform=`translate3d(${e.clientX-37}px,${e.clientY-39}px,0) rotate(6deg)`;
        hover=e.clientX>b.left-25&&e.clientX<b.right+20&&e.clientY>b.top-18&&e.clientY<b.bottom+22;
        rider.classList.toggle('receive',hover);
    };
    stamp.onpointerup=()=>{
        if(!copy){clean();return}
        if(hover){clean();go();return}
        preventDragClick(stamp);clean();
        toast(L('拖到猫咪身上松手，或点击下载。','Drop the stamp on the cat or click Download.'));
    };
    stamp.onpointercancel=stamp.onlostpointercapture=clean;
}
// The panel is centered. Move only the highlight, once per paint.
let pointerX, highlightFrame;
document.addEventListener('pointermove',e=>{
    if(!glass() || e.pointerType==='touch' || popup.open)return;
    pointerX=e.clientX;
    if(highlightFrame)return;
    highlightFrame=requestAnimationFrame(()=>{
        highlightFrame=0;
        const shine=$('.gloss i');
        if(!shine)return;
        shine.style.transform=`translateX(clamp(-50%, ${pointerX}px - 50vw, 50%))`;
    });
});
document.documentElement.style.setProperty('--sea','url('+ASSET.bay+')');
window.PiCode={receive,canRelease:()=>ready() && !raw && !quality && !sequence && !popup.open && document.activeElement?.id!=='link'};
window.chrome?.webview?.addEventListener('message',e=>receive(e.data));
send('ready');
