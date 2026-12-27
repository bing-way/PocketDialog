'use strict';
// Small image-only PDF writer. Pages are drawn from decoded/re-encoded JPEG pixels;
// no HTML, EXIF, user-provided PDF commands, URLs, fonts, or remote services.
window.Stack = (() => {
  const encode = s => new TextEncoder().encode(s);
  const jpeg = (canvas, quality=.85) => new Promise((resolve,reject) => {
    canvas.toBlob(b => b ? resolve(b) : reject(new Error('照片编码失败，请用相册中的 JPG 重试。')), 'image/jpeg', quality);
  });
  async function page(canvas) {
    const image = await jpeg(canvas);
    const w=canvas.width, h=canvas.height;
    canvas.width=canvas.height=1;
    return {image,w,h,r:0,url:URL.createObjectURL(image)};
  }
  async function photo(file) {
    if (!file || file.size>48*1024*1024 || file.size===0 ||
      !(/^image\/(png|jpe?g|webp|avif|heif|heic|gif|bmp)$/i.test(file.type) || (!file.type && /\.(jpe?g|png|webp|heif|heic|avif|bmp|gif)$/i.test(file.name)))) {
      throw new Error('请选用小于 48 MiB 的照片。');
    }
    const img = new Image(),url=URL.createObjectURL(file);
    try {
      await new Promise((ok,no)=>{img.onload=ok;img.onerror=()=>no(new Error('浏览器无法读取这张照片，请换成 JPG 或 PNG。'));img.src=url});
      if (!img.naturalWidth || !img.naturalHeight) throw new Error('图片尺寸无效。');
      const k=Math.min(1,1800/Math.max(img.naturalWidth,img.naturalHeight));
      const canvas=document.createElement('canvas');
      canvas.width=Math.max(1,Math.round(img.naturalWidth*k));
      canvas.height=Math.max(1,Math.round(img.naturalHeight*k));
      const ctx=canvas.getContext('2d');
      if(!ctx) throw new Error('浏览器内存不足。请减少照片数量。');
      ctx.fillStyle='#fff';ctx.fillRect(0,0,canvas.width,canvas.height);
      ctx.drawImage(img,0,0,canvas.width,canvas.height);
      return await page(canvas);
    } finally { URL.revokeObjectURL(url);img.src=''; }
  }
  function pdf(pages,title) {
    if (!pages.length || pages.length>12) throw new Error('每份 PDF 需要 1 至 12 页。');
    const blocks=[], offsets=[0];let pos=0;
    function add(b) { if(typeof b==='string') b=encode(b);blocks.push(b);pos+=b.size ?? b.byteLength; }
    function object(n,content){offsets[n]=pos;add(n+' 0 obj\n'+content+'\nendobj\n')}
    add('%PDF-1.4\n%');add(new Uint8Array([226,227,207,211,10]));
    object(1,'<< /Type /Catalog /Pages 2 0 R >>');
    object(2,'<< /Type /Pages /Count '+pages.length+' /Kids ['+pages.map((_,i)=>(3+i*3)+' 0 R').join(' ')+'] >>');
    pages.forEach(({image,w,h,r},i)=>{
      const n=3+i*3,sw=(r%2?h:w),sh=(r%2?w:h);
      const [pw,ph]=sw>sh ? [842,595]:[595,842];
      const k=Math.min((pw-36)/sw,(ph-36)/sh),W=sw*k,H=sh*k,x=(pw-W)/2,y=(ph-H)/2;
      const matrix=[[W,0,0,H,x,y],[0,-H,W,0,x,y+H],[-W,0,0,-H,x+W,y+H],[0,H,-W,0,x+W,y]][r];
      const instructions='q\n'+matrix.map(a=>a.toFixed(3)).join(' ')+' cm\n/Photo Do\nQ\n';
      object(n,'<< /Type /Page /Parent 2 0 R /MediaBox [0 0 '+pw+' '+ph+'] /Resources << /XObject << /Photo '+(n+1)+' 0 R >> >> /Contents '+(n+2)+' 0 R >>');
      offsets[n+1]=pos;
      add((n+1)+' 0 obj\n<< /Type /XObject /Subtype /Image /Width '+w+' /Height '+h+' /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /DCTDecode /Length '+image.size+' >>\nstream\n');
      add(image);add('\nendstream\nendobj\n');
      object(n+2,'<< /Length '+encode(instructions).length+' >>\nstream\n'+instructions+'endstream');
    });
    const xref=pos;
    add('xref\n0 '+offsets.length+'\n0000000000 65535 f \n');
    for(const off of offsets.slice(1)) add(String(off).padStart(10,'0')+' 00000 n \n');
    add('trailer\n<< /Size '+offsets.length+' /Root 1 0 R >>\nstartxref\n'+xref+'\n%%EOF\n');
    return new File(blocks,title+'.pdf',{type:'application/pdf'});
  }
  // Compare actual PDF bytes, including the xref, not an estimate of JPEG size.
  async function limited(pages,title,cap,notify) {
    const original=pdf(pages,title);
    if(!cap || original.size<cap) return original;
    const factors=[[1,.71],[.86,.67],[.76,.58],[.65,.53],[.55,.48],[.45,.44],[.36,.39],[.30,.34]];
    // Decode at most one page at a time. A failed pass never replaces the source images.
    for(let pass=0;pass<factors.length;pass++) {
      const [scale,quality]=factors[pass];
      const resized=[];
      for(const p of pages) {
        notify(pass+1,resized.length+1);
        const image=new Image();
        await new Promise((ok,no)=>{image.onload=ok;image.onerror=()=>no(new Error('图片读取失败。'));image.src=p.url});
        const canvas=document.createElement('canvas');
        const w=canvas.width=Math.max(1,Math.round(p.w*scale)),h=canvas.height=Math.max(1,Math.round(p.h*scale));
        const ctx=canvas.getContext('2d');
        if(!ctx)throw new Error('内存不足，请减少照片数量。');
        ctx.imageSmoothingQuality='high';ctx.drawImage(image,0,0,w,h);
        const next=await jpeg(canvas,quality);canvas.width=canvas.height=1;
        resized.push(next.size<p.image.size?{w,h,r:p.r,image:next}:p);
        if(resized.reduce((sum,x)=>sum+x.image.size,0)>=cap)break;
      }
      if(resized.length===pages.length){
        const doc=pdf(resized,title);
        if(doc.size<cap)return doc;
      }
    }
    throw new Error('这几页无法在保留基本清晰度的同时满足所选大小。请减少页数或调高上限。');
  }
  // Synthetic paper samples for loopback mode only.
  async function example(i){
    const c=document.createElement('canvas');c.width=900;c.height=1272;
    const g=c.getContext('2d'), ink='#17264b', accent=['#3553dc','#00745f','#bd532a'][i];
    function rect(x,y,w,h,color){g.fillStyle=color;g.fillRect(x,y,w,h)}
    function line(s,x,y,font,color){g.fillStyle=color||ink;g.font=font+'px "Microsoft YaHei",sans-serif';g.fillText(s,x,y)}
    rect(0,0,900,1272,'#fff');rect(0,0,900,17,accent);
    line('POCKET / 读书会     •     示例材料',72,100,23,accent);
    line('0'+(i+1),718,136,94,accent);
    line(['场地申请表','当天活动安排','物资清单'][i],72,245,66);
    line('春日读书会     /     活动资料     /     仅供演示',72,312,27,'#61708a');
    const rows=[
      [['使用区域','南楼 · 共享阅览室'],['活动时间','周日下午 14:00 — 16:00'],['预计人数','24 人'],['场地要求','可移动座椅、投影幕布'],['活动主题','交换一本喜欢的书']],
      [['14:00','签到与书籍登记'],['14:15','读书会开场'],['14:30','分组交换图书'],['15:15','朗读最喜欢的一段'],['15:50','合照与场地整理']],
      [['折叠座椅','24 把'],['纸质书签','36 枚'],['桌面立牌','6 套'],['投影仪','1 台'],['留言卡','30 张']]
    ][i];
    rows.forEach(([k,v],j)=>{
      const y=390+j*118;
      rect(72,y,756,2,'#d9dfed');line(k,85,y+71,27,accent);line(v,344,y+71,28);
    });
    rect(72,980,756,2,'#d9dfed');
    rect(72,1080,13,72,accent);line('文件由本机生成，不含个人资料。',111,1127,25,'#61708a');
    return page(c);
  }
  return {photo,pdf,limited,example};
})();
