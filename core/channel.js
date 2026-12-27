'use strict';
// The session key comes from the QR fragment. It is never sent to the HTTP handler.
// The page itself is delivered over HTTP: use only a trusted local network.
window.PocketChannel = function(secret,client){
  const decode=s=>Uint8Array.from(atob(s.replace(/-/g,'+').replace(/_/g,'/')+'='.repeat((4-s.length%4)%4)),c=>c.charCodeAt(0));
  const encode=b=>btoa(String.fromCharCode(...b)).replace(/\+/g,'-').replace(/\//g,'_').replace(/=+$/,'');
  const key=decode(secret), encoder=new TextEncoder(),decoder=new TextDecoder();
  if(key.length!==nacl.secretbox.keyLength)throw new Error('本次密钥无效。');
  const block=256*1024, overhead=24+16+9;
  function seal(kind,turn,part,plain){
    const nonce=nacl.randomBytes(24);
    const data=new Uint8Array(9+plain.length),fields=new DataView(data.buffer);
    fields.setUint8(0,kind);fields.setUint32(1,turn);fields.setUint32(5,part);
    data.set(plain,9);
    const out=new Uint8Array(plain.length+overhead);
    out.set(nonce);out.set(nacl.secretbox(data,nonce,key),24);return out;
  }
  function open(kind,turn,part,box){
    if(box.byteLength<overhead)throw new Error('未收到完整数据。');
    const msg=nacl.secretbox.open(box.subarray(24),box.subarray(0,24),key);
    if(!msg || msg.length<9)throw new Error('内容验证未通过，已停止传输。');
    const d=new DataView(msg.buffer,msg.byteOffset,msg.byteLength);
    if(d.getUint8(0)!==kind || d.getUint32(1)!==turn || d.getUint32(5)!==part)throw new Error('收到的数据与本次任务不符。');
    return msg.subarray(9);
  }
  async function protectFile(file,turn,progress){
    const parts=[];
    for(let start=0,i=0;start<file.size;start+=block,i++){
      const data=new Uint8Array(await file.slice(start,start+block).arrayBuffer());
      parts.push(new Blob([seal(4,turn,i,data)]));
      if(i%8===0)progress(Math.min(start+block,file.size)/file.size);
    }
    return new Blob(parts,{type:'application/octet-stream'});
  }
  async function readFile(blob,size,turn,progress){
    if(blob.size!==size+Math.ceil(size/block)*overhead)throw new Error('未收到完整文件。');
    const parts=[];
    for(let start=0,i=0;start<blob.size;start+=block+overhead,i++){
      const data=new Uint8Array(await blob.slice(start,start+block+overhead).arrayBuffer());
      parts.push(new Blob([open(5,turn,i,data)]));
      if(i%8===0)progress(Math.min(start+block+overhead,blob.size)/blob.size);
    }
    return new Blob(parts,{type:'application/octet-stream'});
  }
  return {
    proof:(method,route,turn)=>encode(seal(1,turn,0,encoder.encode(client+'\n'+method+' /'+route))),
    state:async blob=>JSON.parse(decoder.decode(open(2,0,0,new Uint8Array(await blob.arrayBuffer())))),
    offer:(data,turn)=>seal(3,turn,0,encoder.encode(JSON.stringify(data))),
    protectFile,readFile
  };
};
