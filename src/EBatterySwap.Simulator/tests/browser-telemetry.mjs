// Isolated browser regression: no requests to the real Backend or live station.
// Run from repo root: node src/EBatterySwap.Simulator/tests/browser-telemetry.mjs
import {chromium} from '@playwright/test';
import {readFile} from 'node:fs/promises';
import assert from 'node:assert/strict';

const root=new URL('../',import.meta.url);
const browser=await chromium.launch({headless:true});
try {
 const page=await browser.newPage();
 page.setDefaultTimeout(10000);
 const start=Date.now();
 await page.clock.install({time:start});
 await page.route('https://simulator.test/**',async route=>{
  const pathname=new URL(route.request().url()).pathname;
  const path=pathname==='/'?'index.html':pathname.slice(1);
  const body=await readFile(new URL(path,root));
  await route.fulfill({contentType:path.endsWith('.js')?'text/javascript':path.endsWith('.css')?'text/css':'text/html',body});
 });
 await page.goto('https://simulator.test/');
 await page.locator('#runBtn').click();
 await page.locator('.other-actions > summary').click();
 await page.locator('#serial').fill('BAT-001');
 await page.locator('#identifyBtn').click();
 await page.clock.fastForward(130000);
 await page.locator('#checkBtn').click();
 assert.match(await page.locator('#checkResult').textContent(),/Pin đạt kiểm tra cấp/);
 console.log('PASS: parked Demo battery stays fresh after 130 seconds');

 const config={stationId:1,stationCode:'TEST',slots:[{slotId:1,slotNumber:1,batteryId:1}],batteries:[{batteryId:1,serialNumber:'TEST-1',soc:95,soh:95,temperature:25}]};
 const checkpoint={version:1,savedAt:new Date(start).toISOString(),station:{id:1,code:'TEST',name:'TEST',slots:[{id:1,number:1,door:'Closed',lock:'Locked',status:'Available',batteryId:1,charging:false,fault:null,commandId:123,step:'ISSUE'}],batteries:[{id:1,serial:'TEST-1',soc:95,soh:95,temperature:25,status:'Normal',measuredAt:start-130000}]},commands:[{commandId:123,stationId:1,slotId:1,commandType:'UNLOCK_DOOR',step:'ISSUE',completed:false,payload:JSON.stringify({version:1,step:'ISSUE'}),deadlineAt:new Date(start+86400000).toISOString()}],events:[]};
 await page.evaluate(data=>localStorage.setItem('ebs.simulator.checkpoint.v1.1',JSON.stringify(data)),checkpoint);
 await page.reload();
 let pendingResponse;
 const received=[];
 await page.route('https://backend.test/**',async route=>{
  const path=new URL(route.request().url()).pathname;
  let data=[];
  if(path.endsWith('/commands'))data=checkpoint.commands;
  if(path.endsWith('/events')){
   const event=route.request().postDataJSON();received.push(event);
   if(pendingResponse)await pendingResponse;
   data=[{status:202}];
  }
  await route.fulfill({status:200,json:{data}});
 });
 await page.locator('.setup > summary').click();
 await page.locator('input[value=backend]').check();
 await page.locator('#configFile').setInputFiles({name:'station.json',mimeType:'application/json',buffer:Buffer.from(JSON.stringify(config))});
 await page.locator('#apiUrl').fill('https://backend.test');
 await page.locator('#keyId').fill('test-key');
 await page.locator('#secret').fill('test-secret');
 await page.locator('#runBtn').click();
 await page.waitForFunction(()=>document.querySelector('#checkResult').textContent==='Đã gửi ảnh trạng thái.');
 await page.locator('.other-actions > summary').click();
 await page.locator('#serial').fill('TEST-1');
 await page.locator('#identifyBtn').click();
 await page.locator('#checkBtn').click();
 assert.match(await page.locator('#checkResult').textContent(),/Pin đạt kiểm tra cấp/);
 let release;
 pendingResponse=new Promise(resolve=>{release=resolve;});
 await page.clock.fastForward(5000);
 await page.waitForFunction(()=>JSON.parse(localStorage.getItem('ebs.simulator.checkpoint.v1.1')).events.length>0);
 const queued=await page.evaluate(()=>JSON.parse(localStorage.getItem('ebs.simulator.checkpoint.v1.1')).events[0]);
 await page.clock.fastForward(130000);
 await page.locator('#checkBtn').click();
 assert.match(await page.locator('#checkResult').textContent(),/Pin đạt kiểm tra cấp/);
 const state=await page.evaluate(()=>JSON.parse(localStorage.getItem('ebs.simulator.checkpoint.v1.1')));
 assert.equal(state.station.slots[0].batteryId,1);
 assert.equal(state.station.slots[0].door,'Closed');
 assert.equal(state.station.slots[0].lock,'Locked');
 assert.equal(state.commands[0].commandId,123);
 assert.equal(state.events[0].eventIdentifier,queued.eventIdentifier);
 assert.equal(state.events[0].occurredAt,queued.occurredAt);
 release();pendingResponse=null;
 console.log('PASS: checkpoint recovery, idle telemetry and blocked network preserve pending event and physical state');
} finally {
 await browser.close();
}
