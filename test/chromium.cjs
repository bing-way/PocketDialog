// node chromium.cjs ISOLATED_BROWSER QA_HELPER SYNTHETIC_PDF QA_ROOT
// A fresh, offline, browser profile. Access is restricted to locally generated QA data.
const {chromium}=require('playwright');
const {randomBytes,createHash}=require('node:crypto');
const fs=require('node:fs'),path=require('node:path'),assert=require('node:assert/strict');
const {execFile}=require('node:child_process');
const run=require('node:util').promisify(execFile);
const nonce=randomBytes(10).toString('hex');
const root=path.resolve(process.argv[5],'chromium-'+nonce);
fs.mkdirSync(root,{recursive:true});
const sample=path.join(root,'申请材料.pdf');
fs.copyFileSync(process.argv[4],sample);
fs.writeFileSync(path.join(root,'test-only'),'Generated exclusively for local browser integration testing.');
(async()=>{
 let server,browser;
 try{
  server=await chromium.launchServer({
    executablePath:process.argv[2],headless:false,host:'127.0.0.1',
    args:['--disable-background-networking','--no-first-run','--disable-default-apps','--disable-sync','--no-default-browser-check','--disable-component-update','--window-size=830,580']
  });
  browser=await chromium.connect(server.wsEndpoint());
  const ctx=await browser.newContext({offline:true,locale:'zh-CN',viewport:{width:830,height:580}});
  const page=await ctx.newPage();
  const title='PocketDialog QA '+nonce;
  await page.goto(require('node:url').pathToFileURL(path.join(__dirname,'../demo/报名表.html')).href);
  await page.evaluate(title=>document.title=title,title);
  await page.screenshot({path:path.join(root,'before.png')});
  const check=run(process.argv[3],[String(server.process().pid),nonce,root],{windowsHide:true,timeout:16000});
  await page.locator('#input').click({timeout:6000});
  let r;
  try{r=await check;}catch(e){console.error('Dialog test exited:',e.code,e.stdout,e.stderr);throw e}
  console.log('Native:',r.stdout.trim());
  await page.waitForFunction(()=>document.querySelector('#input').files.length===1,{},{timeout:7000});
  const info=await page.evaluate(async()=>{
    const f=document.querySelector('#input').files[0];
    const bytes=new Uint8Array(await f.arrayBuffer());
    let raw='';for(let b of bytes)raw+=String.fromCharCode(b);
    if(!f.name.endsWith('.pdf'))throw Error('Wrong extension');
    return {name:f.name,payload:btoa(raw)};
  });
  const digest=b=>createHash('sha256').update(b).digest('hex');
  assert.equal(info.name,'申请材料.pdf');assert.equal(digest(Buffer.from(info.payload,'base64')),digest(fs.readFileSync(sample)));
  await page.locator('#task.success').waitFor({timeout:3500});
  await page.screenshot({path:path.join(root,'after.png')});
  console.log('PASS Chromium '+browser.version()+': native file selection returned an exact byte-for-byte PDF to an offline file input.');
  console.log(path.basename(root));
 }finally{
  if(browser)await browser.close().catch(()=>{});
  if(server)await server.close().catch(()=>{});
 }
})().catch(e=>{console.error(e.message);process.exitCode=1});
