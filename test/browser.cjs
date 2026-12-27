'use strict';
// node test/browser.cjs PATH_TO_CORE OUTPUT_FOLDER
// Uses only loopback, a new browser context, and synthetic data.
const {chromium}=require('playwright');
const {spawn}=require('node:child_process');
const {createInterface}=require('node:readline');
const path=require('node:path'),fs=require('node:fs'),crypto=require('node:crypto'),assert=require('node:assert/strict');
const base=path.resolve(process.argv[3]);
fs.mkdirSync(base,{recursive:true});
const inbox=fs.mkdtempSync(path.join(base,'session-'));
const child=spawn(path.resolve(process.argv[2]),[],{windowsHide:true,stdio:['pipe','pipe','inherit']});
const out=createInterface({input:child.stdout});
const results=[], errors=[];
const send=msg=>child.stdin.write(JSON.stringify(msg)+'\n');
const delay=ms=>new Promise(resolve=>setTimeout(resolve,ms));
const hash=buf=>crypto.createHash('sha256').update(buf).digest('hex');
const wait=async(phase,turn=1)=>{
  for(let i=0;i<180;i++){
    const found=results.find(s=>s.Turn===turn && s.Phase===phase);
    if(found)return found;
    if(errors.length || child.exitCode!==null)break;
    await delay(70);
  }
  throw new Error('Timeout '+phase+' '+turn+' '+errors.join(' / '));
};
out.on('line',line=>{
  const msg=JSON.parse(line);
  results.push(msg);
  console.log(msg.Turn,msg.Phase,msg.Mode,msg.Name,msg.Size,msg.Message);
  if(['failed','error'].includes(msg.Phase))errors.push(msg.Message);
});
(async()=>{
  let browser,page;
  try{
    send({Action:'start',Mode:'receive',Bind:'127.0.0.1',Dir:inbox});
    const ready=await wait('waiting');
    const qr=Buffer.from(ready.QR,'base64');assert.equal(qr.subarray(1,4).toString(),'PNG');
    fs.writeFileSync(path.join(base,'qr.png'),qr);fs.writeFileSync(path.join(base,'qr.sha256'),hash(ready.URL));
    const opts={headless:true};if(process.env.PD_CHROME)opts.executablePath=process.env.PD_CHROME;
    browser=await chromium.launch(opts);
    const ctx=await browser.newContext({locale:'zh-CN',viewport:{width:390,height:844},deviceScaleFactor:1,isMobile:true,hasTouch:true,acceptDownloads:true});
    page=await ctx.newPage();page.setDefaultTimeout(8400);
    page.on('pageerror',e=>errors.push(e.message));
    page.on('console',m=>{if(m.type()==='error')console.log('PAGE:',m.text())});
    page.on('request',r=>{if(!r.url().startsWith('blob:')&&!r.url().startsWith('data:')&&new URL(r.url()).origin!==new URL(ready.URL).origin)errors.push('Off-device request')});
    const snap=async id=>{
      await page.screenshot({path:path.join(base,id+'.png'),animations:'disabled',fullPage:true});
      assert.equal(await page.evaluate(()=>document.documentElement.scrollWidth<=window.innerWidth),true);
      assert.equal(await page.evaluate(()=>document.querySelector('#complete').hidden || document.querySelector('#complete').offsetHeight<=135),true,'completion banner overflow');
    };
    const visible=sel=>page.locator(sel).waitFor({state:'visible'});
    const click=sel=>page.locator(sel).click();
    await page.goto(ready.URL);await visible('#picker');const pair=await wait('paired');
    assert.equal((await page.locator('#code').textContent()).replace(' ',''),pair.Code);
    assert.ok(!page.url().includes('#'));await snap('01-picker');
    await page.reload();await visible('#picker');
    await click('#build');await click('#samples');
    await visible('.page:nth-child(3)');
    await click('.page:nth-child(2) button:nth-of-type(1)');
    await click('.page:nth-child(3) button:nth-of-type(2)');
    await page.locator('#maxSize').selectOption('100000');
    await snap('02-pages');
    await click('#generate');await visible('#confirm');await snap('03-confirm');
    await click('#offer');const offered=await wait('offered');await visible('#wait');await snap('04-request');
    assert.equal(offered.Name,'申请材料.pdf');assert.deepEqual(fs.readdirSync(inbox),[]);
    assert.ok(offered.Size<100000,'Strict PDF limit ignored');
    send({Action:'allow',Turn:1});const done=await wait('done');await visible('#complete');await snap('05-received');
    const pdf=fs.readFileSync(done.LocalPath);assert.equal(hash(pdf),done.Digest);
    assert.equal(pdf.subarray(0,5).toString(),'%PDF-');
    fs.writeFileSync(path.join(base,'review.pdf'),pdf);
    send({Action:'new',Mode:'send',Path:done.LocalPath});
    const back=await wait('request',2);assert.equal(back.Code,pair.Code);
    await visible('#wait');assert.ok(!((await page.locator('body').innerText()).includes(back.Name)));
    send({Action:'allow',Turn:2});await visible('#download');await snap('06-download');
    await click('#download');const finished=await wait('done',2);await visible('#save');
    assert.equal(finished.Phase,'done');assert.equal((await wait('delivered',2)).Digest,done.Digest);
    const dl=page.waitForEvent('download');await click('#save');
    const disk=await dl;assert.equal(disk.suggestedFilename(),offered.Name);
    const to=path.join(base,'returned.pdf');await disk.saveAs(to);assert.equal(hash(fs.readFileSync(to)),done.Digest);
    await snap('07-returned');
    send({Action:'new',Mode:'receive',Dir:inbox});await wait('paired',3);await visible('#build');
    await click('#build');
    await page.setInputFiles('#album',[path.join(base,'01-picker.png'),path.join(base,'03-confirm.png')]);
    await visible('.page:nth-child(2)');
    await click('.page:nth-child(1) button:nth-of-type(3)');
    await click('#generate');await visible('#offer');await click('#remove');await visible('#editor');await click('#exitEditor');
    await visible('#picker');await page.setInputFiles('#openFile',path.join(base,'01-picker.png'));await click('#offer');await wait('offered',3);
    send({Action:'allow',Turn:3});const pic=await wait('done',3);
    assert.equal(pic.Digest,hash(fs.readFileSync(path.join(base,'01-picker.png'))));await visible('#complete');
    send({Action:'new',Mode:'receive',Dir:inbox});await wait('paired',4);await visible('#shoot');
    await page.setViewportSize({width:320,height:640});await snap('08-small');
    await page.setInputFiles('#cameraFile',{name:'手机拍照.png',mimeType:'image/png',buffer:fs.readFileSync(path.join(base,'08-small.png'))});
    await click('#offer');await wait('offered',4);send({Action:'allow',Turn:4});await wait('done',4);await visible('#complete');
    // A multi-block transfer that is not a multiple of 256 KiB.
    const big=Buffer.concat([Buffer.from('%PDF-1.7\nPD multi-block QA\n'),crypto.randomBytes(8*1024*1024+123)]);
    send({Action:'new',Mode:'receive',Dir:inbox});await wait('paired',5);await visible('#picker');
    await page.setInputFiles('#openFile',{name:'多块测试.pdf',mimeType:'application/pdf',buffer:big});
    await click('#offer');await wait('offered',5);send({Action:'allow',Turn:5});
    const large=await wait('done',5);
    assert.equal(large.Digest,hash(big));await visible('#complete');
    send({Action:'new',Mode:'send',Path:large.LocalPath});await wait('request',6);send({Action:'allow',Turn:6});
    await visible('#download');await click('#download');await visible('#save');
    const largeDL=page.waitForEvent('download');await click('#save');const finishedDL=await largeDL;
    const returned=await finishedDL.path();assert.equal(hash(fs.readFileSync(returned)),hash(big));
    console.log('PASS multi-block roundtrip',big.length,'bytes');
    assert.deepEqual(errors,[]);
    console.log('PASS loopback mobile: tab reload, 3-page PDF, approval, roundtrip, PNG, narrow screen, synthetic camera');
  }catch(e){
    if(page && !page.isClosed()){
      console.log(await page.locator('body').innerText());
      await page.screenshot({path:path.join(base,'error.png')});
    }
    console.error(e,errors);process.exitCode=1;
  }finally{
    if(!child.stdin.destroyed)child.stdin.end('{"Action":"stop"}\n');
    if(browser)await browser.close();
  }
})();
