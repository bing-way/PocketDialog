'use strict';
// Run together with a -TestBuild. This driver never controls the user's desktop.
const {chromium}=require('playwright');
const fs=require('node:fs'),path=require('node:path'),assert=require('node:assert/strict');
const root=path.resolve(process.argv[2]),file=s=>path.join(root,s);
const delay=n=>new Promise(r=>setTimeout(r,n));
(async()=>{
  let browser,page;
  try{
    const launch={headless:true};if(process.env.PD_CHROME)launch.executablePath=process.env.PD_CHROME;
    browser=await chromium.launch(launch);
    page=await browser.newPage({locale:'zh-CN',viewport:{width:390,height:818},isMobile:true,hasTouch:true,acceptDownloads:true});
    page.setDefaultTimeout(14000);
    const snap=s=>page.screenshot({path:file('phone-'+s+'.png'),animations:'disabled',fullPage:true});
    const wait=s=>page.locator(s).waitFor({state:'visible'});
    const click=s=>page.locator(s).click();
    for(let i=0;i<160&&!fs.existsSync(file('demo-url.txt'));i++){
      if(fs.existsSync(file('app-error.txt'))||fs.existsSync(file('failure.txt')))throw Error('Desktop reported failure');
      await delay(100);
    }
    const url=fs.readFileSync(file('demo-url.txt'),'utf8').replace(/^\ufeff/,'');
    assert.match(url,/^http:\/\/127\.0\.0\.1:\d+\/#[a-zA-Z0-9_-]{43}$/);
    await page.goto(url);await wait('#picker');await snap('01-pick');
    await click('#build');await click('#samples');await wait('.page:nth-child(3)');
    await page.locator('#maxSize').selectOption('100000');await snap('02-pages');
    await click('#generate');await wait('#confirm');await snap('03-confirm');
    await click('#offer');await wait('#wait');await snap('04-wait');
    await wait('#complete');await snap('05-done');
    await wait('#download');await snap('06-get');await click('#download');await wait('#save');await snap('07-save');
    const coming=page.waitForEvent('download');await click('#save');const dl=await coming;
    assert.equal(dl.suggestedFilename(),'活动回执.txt');
    await dl.saveAs(file('downloaded.txt'));
    assert.deepEqual(fs.readFileSync(file('downloaded.txt')),fs.readFileSync(file('receipt.txt')));
    fs.writeFileSync(file('browser-done.txt'),'PASS received exact receipt bytes');
    console.log('PASS browser to real dialog and back');
  }catch(e){
    if(page && !page.isClosed()){await page.screenshot({path:file('browser-error.png')});console.log(await page.locator('body').innerText())}
    console.error(e.message);process.exitCode=1;
  }finally{if(browser)await browser.close()}
})();
