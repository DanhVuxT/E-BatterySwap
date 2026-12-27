import {test,expect} from '@playwright/test';
import {readFile} from 'node:fs/promises';
const api='http://127.0.0.1:18180',sim='http://127.0.0.1:18150',web='http://127.0.0.1:18173';
async function setup(page,scenario,expectedReady){
 const f=JSON.parse(await readFile(`.stage7/${process.env.STAGE7_RUN_ID}/browser-fixture.json`,'utf8')).find(f=>f.scenario===scenario);
 await page.goto(sim);await page.locator('details.setup > summary').click();await page.locator('input[value=backend]').check();await page.locator('#apiUrl').fill(api);await page.locator('#keyId').fill(f.headers['X-Station-Key-Id']);await page.locator('#secret').fill(f.headers['X-Station-Secret']);await page.locator('#configFile').setInputFiles({name:'station.json',mimeType:'application/json',buffer:Buffer.from(JSON.stringify(f.config))});await page.locator('#runBtn').click();await expect(page.locator('#connectionBadge')).toContainText('Online');
 await expect.poll(async()=>{const r=await page.request.get(`${api}/api/stations/${f.station.stationId}`,{headers:{Authorization:`Bearer ${f.customer.token}`}});return(await r.json()).data.availableBatteryCount;}).toBe(expectedReady??f.count);return f;
}
async function call(request,f,path,method='GET',data,status=200){const r=await request.fetch(api+path,{method,headers:{Authorization:`Bearer ${f.customer.token}`,'Idempotency-Key':crypto.randomUUID()},data});expect(r.status()).toBe(status);return(await r.json()).data;}
async function start(request,f,selected=f.returned){return call(request,f,'/api/swaps','POST',{vehicleId:f.vehicle.vehicleId,stationId:f.station.stationId,returnedBatteryIds:selected.map(b=>b.batteryId)},202);}
async function state(request,f,s){return call(request,f,`/api/swaps/${s.swapSessionId}`);}
async function transfer(page,slot,battery,stopAfterTransfer=false){
 await page.locator(`[data-slot-id="${slot.slotId}"]`).click();await page.locator('#serial').fill(battery.serialNumber);
 for(let step=0;step<14;step++){
  await expect(page.locator('#nextBtn')).toBeEnabled({timeout:20000});const caption=await page.locator('#nextBtn').innerText();await page.locator('#nextBtn').click();
  if(stopAfterTransfer&&/Đưa pin vào|Lấy pin ra/.test(caption))return;
  if(/Khóa cửa/.test(caption))return;
 }
 throw Error('Simulator transfer did not reach expected physical step');
}
async function adminToken(request){const r=await request.post(api+'/api/auth/login',{data:{email:process.env.BootstrapAdmin__Email,password:process.env.BootstrapAdmin__Password}});expect(r.status()).toBe(200);return(await r.json()).data.accessToken;}
async function reconcile(request,token,s){
 const r=await request.post(`${api}/api/operations/swaps/${s.swapSessionId}/reconcile`,{headers:{Authorization:`Bearer ${token}`}});
 expect(r.status()).toBe(202);
 return (await r.json()).data;
}
async function assignments(request,f){return(await call(request,f,`/api/vehicles/${f.vehicle.vehicleId}/assignments?pageSize=100`)).items.filter(a=>!a.endedAt).map(a=>a.batteryId).sort();}

test('Simulator exchanges only one battery on a two-battery vehicle',async({page,request})=>{
 const f=await setup(page,'subset'),s=await start(request,f,[f.returned[0]]);
 await transfer(page,f.slots[0],f.returned[0]);await transfer(page,f.slots[2],f.issued[0]);
 await expect.poll(async()=>(await state(request,f,s)).status).toBe('Completed');expect(await assignments(request,f)).toEqual([f.issued[0].batteryId,f.returned[1].batteryId].sort());await page.locator('#runBtn').click();
});

test('KT-04 Simulator repairs a timed-out lock after issue with a fresh reconciliation',async({page,request})=>{
 // Wait through the real 3 x 30 s command deadline, without changing SQL or the station clock.
 test.setTimeout(175000);
 const f=await setup(page,'lock-after-issue'),s=await start(request,f,[f.returned[0]]);
 const token=await adminToken(request),issue=f.slots[2];
 const expected=[f.issued[0].batteryId,f.returned[1].batteryId].sort();
 const events=[],snapshots=[];
 page.on('request',r=>{
  if(r.method()!=='POST')return;
  if(r.url().endsWith('/events'))events.push(r.postDataJSON());
  if(r.url().endsWith('/snapshots'))snapshots.push(r.postDataJSON());
 });
 await transfer(page,f.slots[0],f.returned[0]);
 await transfer(page,issue,f.issued[0],true);
 await expect(page.locator('#nextBtn')).toHaveText('Đóng cửa');
 await page.locator('#nextBtn').click();
 await page.locator('details.faults > summary').click();
 await page.locator('#lockFaultBtn').click();
 await expect.poll(async()=>Boolean((await state(request,f,s)).failureReason)).toBe(true);
 const first=await reconcile(request,token,s);
 const lockFor=id=>snapshots.find(x=>x.commandId===id)?.slots.find(x=>x.slotId===issue.slotId)?.lockStatus;
 await expect.poll(()=>lockFor(first.commandId)).toBe('Unlocked');
 await expect.poll(async()=>(await state(request,f,s)).failureReason,{
  timeout:120000,intervals:[1000,2000]
 }).toContain('timed out');
 const pending=await state(request,f,s);
 expect(pending.endedAt).toBeNull();
 expect(pending.items[0].status).toBe('IssueConfirmed');
 expect(await assignments(request,f)).toEqual(expected);

 await page.locator('#clearFaultBtn').click();
 await page.locator('details.other-actions > summary').click();
 await page.locator('#lockBtn').click();
 await expect(page.locator('#lockState')).toHaveText('Đã khóa');
 await expect.poll(async()=>Number(await page.locator('#pendingCount').innerText())).toBe(0);
 expect(events.find(e=>e.eventType==='LOCK_STATE'&&e.slotId===issue.slotId&&e.payload.status==='Locked'))
  .toMatchObject({commandId:null});
 expect((await state(request,f,s)).endedAt).toBeNull();
 const fresh=await reconcile(request,token,s);
 expect(fresh.commandId).toBeGreaterThan(first.commandId);
 await expect.poll(()=>lockFor(fresh.commandId)).toBe('Locked');
 await expect.poll(async()=>(await state(request,f,s)).status).toBe('Completed');
 expect(await assignments(request,f)).toEqual(expected);
 await page.locator('#runBtn').click();
});

test('Simulator door fault after physical return holds evidence; snapshot cannot force completion',async({page,request})=>{
 const f=await setup(page,'door'),s=await start(request,f);await transfer(page,f.slots[0],f.returned[0],true);
 await page.locator('details.faults > summary').click();await page.locator('#doorFaultBtn').click();
 await expect.poll(async()=>Boolean((await state(request,f,s)).failureReason)).toBe(true);
 const token=await adminToken(request);await reconcile(request,token,s);
 await expect(page.locator('#log')).toContainText('REQUEST_SNAPSHOT');
 await expect.poll(async()=>(await state(request,f,s)).items[0].status).toBe('ReturnConfirmed');
 expect((await state(request,f,s)).endedAt).toBeNull();await expect(page.locator('#doorState')).toHaveText('Đang mở');await expect(page.locator('#batteryState')).toHaveText(f.returned[0].serialNumber);await page.locator('#runBtn').click();
});

test('Simulator first battery completes; second door fault reconciles to partial through real snapshot',async({page,request})=>{
 const f=await setup(page,'partial'),s=await start(request,f);
 await transfer(page,f.slots[0],f.returned[0]);await transfer(page,f.slots[2],f.issued[0]);
 await expect.poll(async()=>(await state(request,f,s)).items[0].status).toBe('Completed');
 await expect(page.locator('#log')).toContainText('UNLOCK_DOOR RETURN');await page.locator(`[data-slot-id="${f.slots[1].slotId}"]`).click();
 // Wait for the second item's actual command, without applying any physical movement.
 await expect(page.locator('#nextBtn')).toBeEnabled({timeout:20000});await page.locator('details.faults > summary').click();await page.locator('#doorFaultBtn').click();
 await expect.poll(async()=>Boolean((await state(request,f,s)).failureReason)).toBe(true);expect((await state(request,f,s)).endedAt).toBeNull();
 await reconcile(request,await adminToken(request),s);
 await expect.poll(async()=>(await state(request,f,s)).status,{timeout:20000}).toBe('PartiallyCompleted');
 expect(await assignments(request,f)).toEqual([f.issued[0].batteryId,f.returned[1].batteryId].sort());await page.locator('#runBtn').click();
});

test('Simulator and customer Web disconnect mid-swap then reconnect to the same session',async({page,request,browser})=>{
 test.setTimeout(180000);const f=await setup(page,'offline'),s=await start(request,f);
 const observerContext=await browser.newContext();try{
  const observer=await observerContext.newPage();await observer.goto(web+'/login');await observer.getByLabel('Email',{exact:true}).fill(f.customer.email);await observer.getByLabel('Mật khẩu',{exact:true}).fill(f.customer.password);await observer.getByRole('button',{name:'Đăng nhập',exact:true}).click();await observer.getByRole('link',{name:/Lịch sử đổi pin/}).click();
  await page.locator('#offlineBtn').click();await observerContext.setOffline(true);await observer.reload().catch(()=>{});
  await expect(page.locator('#nextBtn')).toBeDisabled();expect((await state(request,f,s)).endedAt).toBeNull();
  await page.locator('#offlineBtn').click();await expect(page.locator('#connectionBadge')).toContainText('Online');
  await transfer(page,f.slots[0],f.returned[0]);await transfer(page,f.slots[1],f.issued[0]);await expect.poll(async()=>(await state(request,f,s)).status).toBe('Completed');
  await observerContext.setOffline(false);await observer.goto(web+'/swaps');await expect(observer.getByText('Hoàn tất',{exact:true})).toBeVisible();await page.locator('#runBtn').click();
 }finally{await observerContext.close();}
});

test('Simulator reload restores physical state and queued event IDs, then resumes the same swap',async({page,request})=>{
 const f=await setup(page,'reload'),s=await start(request,f);await expect(page.locator('#nextBtn')).toBeEnabled({timeout:20000});
 const eventsUrl=`${api}/api/simulator/stations/${f.station.stationId}/events`;
 await page.route(eventsUrl,route=>route.abort('internetdisconnected'));
 await page.locator('details.other-actions > summary').click();await page.locator('#unlockBtn').click();await expect(page.locator('#lockState')).toHaveText('Đã mở khóa');
 await expect(page.locator('#pendingCount')).toHaveText(/^[1-9]\d*$/);
 const saved=await page.evaluate(id=>JSON.parse(localStorage.getItem(`ebs.simulator.checkpoint.v1.${id}`)),f.station.stationId);
 expect(saved.events.length).toBeGreaterThan(0);expect(JSON.stringify(saved)).not.toContain(f.headers['X-Station-Secret']);
 page.on('dialog',dialog=>dialog.accept());await page.reload();await expect(page.locator('#modeBadge')).toHaveText('Demo');
 await expect(page.locator('#secret')).toHaveValue('');
 await page.unroute(eventsUrl);await setup(page,'reload',0);
 await page.locator(`[data-slot-id="${f.slots[0].slotId}"]`).click();await expect(page.locator('#lockState')).toHaveText('Đã mở khóa');
 await expect.poll(async()=>Number(await page.locator('#pendingCount').innerText())).toBe(0);
 const restored=await page.evaluate(id=>JSON.parse(localStorage.getItem(`ebs.simulator.checkpoint.v1.${id}`)),f.station.stationId);
 for(const event of saved.events)expect(restored.events.some(x=>x.eventIdentifier===event.eventIdentifier)).toBe(false);
 expect((await state(request,f,s)).endedAt).toBeNull();const progress=await call(request,f,`/api/swaps/${s.swapSessionId}/progress`);expect(progress.canCancel).toBe(false);
 expect(await assignments(request,f)).toEqual([f.returned[0].batteryId]);
 await transfer(page,f.slots[0],f.returned[0]);await transfer(page,f.slots[1],f.issued[0]);
 await expect.poll(async()=>(await state(request,f,s)).status).toBe('Completed');
 expect(await assignments(request,f)).toEqual([f.issued[0].batteryId]);await page.locator('#runBtn').click();
});
