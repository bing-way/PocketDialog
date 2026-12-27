'use strict';
(() => {
  const $=id=>document.getElementById(id),text=(id,v)=>$(id).textContent=v,show=(id,yes=true)=>$(id).hidden=!yes;
  const loopback=location.hostname==='127.0.0.1';
  const sections=['picker','editor','file','confirm','progress','wait','download','save','complete'];
  let key=location.hash.slice(1), client='', state=null, pages=[], local=null, editing=false,
      loading=false, busy=false, closed=false, saved='', joined=false, seen=0, validUntil=0;
  let autoUploadTurn=-1, reviewURL='', targetCap=0, channel;
  const phases=['waiting','paired','request','offered','available','ready','uploading','downloading','delivered','done','failed'];
  function clearReview(){
    if(reviewURL)URL.revokeObjectURL(reviewURL);
    reviewURL='';targetCap=0;$('review').removeAttribute('href');show('review',false);
  }
  const limit=128*1024*1024;
  const format=n=>n<1024?n+' B':n<1048576?(n/1024).toFixed(1)+' KiB':(n/1048576).toFixed(2)+' MiB';
  const error=msg=>{text('err',msg||'');show('err',!!msg)};
  function record(name,size){
    show('file');text('basename',name);text('size',format(size));
    const type=name.includes('.')?name.split('.').pop().toUpperCase():'文件';
    text('ext',type.length>4?'文件':type);
  }
  function hero(title,note){text('heading',title);text('note',note)}
  function wait(msg){show('wait');text('waitLabel',msg)}
  function tick(){
    const secs=Math.max(0,Math.floor((validUntil-Date.now())/1000));
    text('clock',String(Math.floor(secs/60)).padStart(2,'0')+':'+String(secs%60).padStart(2,'0'));
  }
  function render(){
    sections.forEach(id=>show(id,false));
    if(!state) return;
    const {Mode,Phase,Name,Size,Code,Turn}=state;
    const incoming=Mode==='receive';
    text('dir',incoming?'手机  →  电脑':'电脑  →  手机');
    text('code',Code.slice(0,3)+' '+Code.slice(3));show('session');
    if(Phase==='paired'){
      if(editing){
        hero('把照片排成一份 PDF','按这里的顺序装订，在本机生成。');show('editor');return;
      }
      if(local){
        hero('确认这份文件','先把文件名和大小发给电脑，确认后再传文件。');
        record(local.name,local.size);show('confirm');
        if(reviewURL && targetCap){
          text('size',local.size.toLocaleString('zh-CN')+' 字节 · 已小于 '+$('maxSize').selectedOptions[0].text.replace('小于 ',''));
        }
        return;
      }
      hero('把什么交给电脑？','拍照或选文件，电脑确认后就能接收。');show('picker');return;
    }
    if(Name)record(Name,Size);
    if(Phase==='offered'||Phase==='request'){
      hero('请在电脑上确认','核对两边的六位数字是否相同，再在电脑上点允许。');
      wait('等电脑确认 · 请保持本页打开');return;
    }
    if(Phase==='ready'){
      if(!local || local.size!==Size || local.name!==Name){
        hero('请重新发起','本页刷新后不会保留尚未发送的文件。请在电脑上断开，再试一次。');return;
      }
      if(!busy && autoUploadTurn!==Turn){autoUploadTurn=Turn;transfer('upload')}
      hero('正在传送','传输期间请留在本页。');show('progress');return;
    }
    if(Phase==='available'){
      hero('电脑发来一份文件','先接收，完成后再点保存。');show('download');return;
    }
    if(Phase==='uploading'||Phase==='downloading'){
      hero(incoming?'正在发给电脑':'正在接收文件','传输期间请保持本页打开。');show('progress');return;
    }
    if(Phase==='delivered'){
      if(saved){
        hero('文件已到浏览器','请保存文件。电脑端可能尚未收到回执。');show('save');
      }else hero('传输已结束','如果接收过程中刷新了页面，请在电脑上重新发起。');
      return;
    }
    if(Phase==='done'){
      if(!incoming && saved){
        hero('文件已到浏览器','点下方保存按钮。如果打开预览，可用系统分享菜单存到文件。');show('save');
      }else if(!incoming){
        hero('本次文件已发送','若刷新前未保存，请在电脑上重新发起。');
      }else{
        hero('电脑已收到','回到电脑查看结果，再决定是否打开。');
      }
      show('complete');return;
    }
    if(Phase==='failed')hero('这次没有传完',state.Message||'请在电脑上重新开始。');
  }
  function disconnected(msg){
    closed=true;text('live','已断开');$('live').className='chip';show('session',false);
    if(saved){hero('连接已结束','已接收的文件仍可手动保存。');show('save');show('complete',false);return}
    sections.forEach(id=>show(id,false));hero('连接已结束',msg||'请返回电脑重新生成二维码。');
    error('');clearPages();local=null;
  }
  function clearPages(){
    clearReview();pages.forEach(p=>URL.revokeObjectURL(p.url));pages=[];$('pages').replaceChildren();
  }
  function accept(s){
    if(closed || !s.Phase || (state && s.Turn<state.Turn)) return;
    if(state && state.Turn===s.Turn && phases.indexOf(s.Phase)<phases.indexOf(state.Phase))return;
    const changed=!state || state.Turn!==s.Turn || state.Phase!==s.Phase;
    if(state && state.Turn!==s.Turn){
      clearPages();local=null;editing=false;
      if(saved){URL.revokeObjectURL(saved);saved='';$('save').removeAttribute('href')}
      $('bar').value=0;text('barLabel','');
    }
    state=s;joined=true;seen=Date.now();
    text('live',loopback?'本机体验':'已连接');$('live').className='chip on';
    validUntil=seen+s.Seconds*1000;tick();
    if(changed){error('');render()}
  }
  function api(route,method='POST',body=null,file=false) {
    const turn=state?state.Turn:0;
    const h={'X-Pocket-Proof':channel.proof(method,route,turn),'X-Pocket-Turn':String(turn)};
    if(body)h['Content-Type']='application/octet-stream';
    return new Promise((ok,no)=>{
      const x=new XMLHttpRequest();
      x.open(method,'/'+route);for(const k in h)x.setRequestHeader(k,h[k]);
      x.responseType='blob';x.timeout=file?250000:7000;
      x.onerror=x.ontimeout=()=>no(new Error('与电脑的连接中断，请检查网络。'));
      if(file)(route==='upload'?x.upload:x).onprogress=e=>{
        if(!e.lengthComputable)return;
        const n=Math.min(100,Math.round(e.loaded/e.total*100));$('bar').value=n;text('barLabel',n+'% · '+format(e.loaded)+' / '+format(e.total));
      };
      x.onload=async()=>{
        try{
          if(x.status!==200){
            const result=JSON.parse(await x.response.text());let err=new Error(result.Error||'操作未完成。');
            err.status=x.status;no(err);return;
          }
          if(route==='download'){ok(x.response);return}
          ok(await channel.state(x.response));
        }catch(_){no(new Error('电脑返回了无法读取的信息。'))}
      };
      x.send(file?body:body?channel.offer(body,turn):null);
    });
  }
  async function transfer(dir) {
    const uploading=dir==='upload';
    busy=true;error('');show('download',false);show('progress');$('bar').value=0;
    hero(uploading?'正在发给电脑':'正在接收文件','传输期间请保持本页打开。');
    try{
      const step=txt=>ratio=>{text('barLabel',txt+' · '+Math.round(ratio*100)+'%');$('bar').value=Math.round(ratio*100)};
      const wire=uploading?await channel.protectFile(local,state.Turn,step('加密文件')):null;
      let r=await api(dir,'POST',wire,true);
      if(!uploading)r=await channel.readFile(r,state.Size,state.Turn,step('校验文件'));
      if(uploading){
        local=null;accept(r);
      }else{
        if(r.size!==state.Size) throw new Error('接收不完整，请重新发起。');
        saved=URL.createObjectURL(r);
        $('save').href=saved;$('save').download=state.Name;
        try{accept(await api('receipt'))}
        catch(_){accept({...state,Phase:'delivered'})}
      }
    }catch(e){
      error(e.message);show('progress',false);
      hero('传输中断','请在电脑上重新发起。');
    }finally{busy=false}
  }
  async function poll(){
    if(closed)return;
    if(!busy){
      try{
        const s=await api(joined?'state':'join',joined?'GET':'POST');
        if(!busy)accept(s);
      }catch(e){
        if(!joined || e.status===403 || e.status===410 || Date.now()-seen>10000){disconnected(e.message);return}
        text('live','重连中');$('live').className='chip';
      }
    }
    setTimeout(poll,document.hidden?2200:850);
  }
  function selectFile(file){
    if(!file)return;
    if(!file.size||file.size>limit||!/\.(jpe?g|png|gif|webp|heic|heif|avif|bmp|mp4|mov|m4v|pdf|txt)$/i.test(file.name)){
      error('请选择不超过 128 MiB 的照片、视频、PDF 或 TXT。');return;
    }
    error('');local=file;editing=false;render();
  }
  function refreshPages(){
    const list=$('pages');list.replaceChildren();
    pages.forEach((p,i)=>{
      const div=document.createElement('div');div.className='page';
      const img=document.createElement('img');img.src=p.url;img.alt='第 '+(i+1)+' 页';
      img.style.transform='rotate('+(90*p.r)+'deg)';div.append(img);
      const info=document.createElement('div'),title=document.createElement('b'),size=document.createElement('small');
      title.textContent='第 '+(i+1)+' 页';size.textContent=format(p.image.size);info.append(title,size);div.append(info);
      const act=(txt,cb,lock)=>{
        let b=document.createElement('button');b.textContent=txt;b.setAttribute('aria-label','第 '+(i+1)+' 页'+txt);b.disabled=loading||lock;
        b.onclick=()=>{cb();refreshPages()};div.append(b);
      };
      act('上移',()=>{[pages[i-1],pages[i]]=[pages[i],pages[i-1]]},i===0);
      act('旋转',()=>{p.r=(p.r+1)%4});
      act('删除',()=>{URL.revokeObjectURL(p.url);pages.splice(i,1)});
      list.append(div);
    });
    show('samples',loopback&&!pages.length);
    $('generate').disabled=loading||!pages.length;
    text('generate',loading?'正在处理照片…':pages.length?'合成 '+pages.length+' 页 PDF':'生成 PDF');
    for(const id of ['moreCamera','moreFiles','samples'])$(id).disabled=loading||pages.length>=12;
    $('exitEditor').disabled=$('maxSize').disabled=$('fileTitle').disabled=loading;
  }
  async function append(files,examples=false){
    if(loading)return;
    loading=true;error('');refreshPages();
    try{
      for(const file of files){
        if(pages.length>=12){error('已达到 12 页上限。');break}
        const p=examples?await Stack.example(file):await Stack.photo(file);
        if(closed||!editing){URL.revokeObjectURL(p.url);break}
        pages.push(p);
      }
    }catch(e){error(e.message)}
    finally{loading=false;refreshPages()}
  }
  function input(btn,id,cb){
    $(btn).onclick=()=>$(id).click();
    $(id).onchange=e=>{const files=Array.from(e.target.files);e.target.value='';if(files.length)cb(files)};
  }
  input('shoot','cameraFile',files=>selectFile(files[0]));input('select','openFile',files=>selectFile(files[0]));
  input('moreCamera','scanFile',append);input('moreFiles','album',append);
  $('build').onclick=()=>{editing=true;error('');refreshPages();render()};
  $('samples').onclick=()=>append([0,1,2],true);
  $('exitEditor').onclick=()=>{editing=false;error('');clearPages();render()};
  $('generate').onclick=async()=>{
    if(loading || !pages.length)return;
    const title=$('fileTitle').value.trim().replace(/\.pdf$/i,'');
    if(!title||/[\/\\<>:"|?*\u0000-\u001f\u202a-\u202e]/.test(title)||title.startsWith('.')){error('请换个简单的文件名。');return}
    loading=true;refreshPages();error('');
    const cap=Number($('maxSize').value);
    try{
      const doc=await Stack.limited(pages.slice(),title,cap,(pass,i)=>{
        if(closed)throw new Error('连接已结束。');
        text('generate','正在压缩 · 第 '+pass+' 轮 · '+i+' / '+pages.length+' 页');
      });
      if(!closed && editing){
        clearReview();reviewURL=URL.createObjectURL(doc);targetCap=cap;
        $('review').href=reviewURL;$('review').download=doc.name;show('review');
        selectFile(doc);
      }
    }catch(e){if(!closed){error(e.message);$('err').scrollIntoView({block:'center'})}}
    finally{loading=false;refreshPages()}
  };
  $('remove').onclick=()=>{clearReview();local=null;editing=!!pages.length;error('');render()};
  $('offer').onclick=async()=>{
    if(!local || busy)return;
    busy=true;error('');$('offer').disabled=$('remove').disabled=true;
    try{accept(await api('offer','POST',{Name:local.name,Size:local.size}));clearPages()}
    catch(e){error(e.message)}finally{busy=false;$('offer').disabled=$('remove').disabled=false}
  };
  $('download').onclick=()=>{if(!busy)transfer('download')};
  if(loopback)text('network','仅在这台电脑内传输');
  try{
    let cache={};
    try{cache=JSON.parse(sessionStorage.getItem('pocket')||'{}')||{}}catch(_){}
    if(!key)key=cache.key||'';
    if(!/^[\w-]{43}$/.test(key)){disconnected('缺少本次连接信息。请重新扫码。');return}
    client=key===cache.key&&cache.client?cache.client:btoa(String.fromCharCode(...crypto.getRandomValues(new Uint8Array(24)))).replace(/\+/g,'-').replace(/\//g,'_');
    try{sessionStorage.setItem('pocket',JSON.stringify({key,client}));history.replaceState(null,'',location.pathname)}catch(_){}
    channel=PocketChannel(key,client);
    setInterval(tick,1000);poll();
  }catch(_){disconnected('当前浏览器不支持配对，请换用系统浏览器。')}
})();
