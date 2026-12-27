import assert from 'node:assert/strict';
import {execFileSync} from 'node:child_process';
import {mkdir,writeFile,readFile} from 'node:fs/promises';
import {randomUUID} from 'node:crypto';
import {createServer} from 'node:http';
import {extendedCases} from './extended.mjs';
import {advancedCases} from './advanced.mjs';
import {finishingCases} from './finishing.mjs';
const project=process.env.STAGE7_PROJECT,runId=process.env.STAGE7_RUN_ID;
if(!/^ebatteryswap-stage7-[a-f0-9]{8}$/.test(project??'')||!/^[a-f0-9]{32}$/.test(runId??''))throw Error('Run through Run-Stage7.ps1 against an isolated stack.');
const base='http://127.0.0.1:18180',report=[];
const compose=args=>execFileSync('docker',['compose','-p',project,'-f','docker-compose.stage7.yml',...args],{encoding:'utf8',stdio:['pipe','pipe','pipe']});
function sql(query){try{return execFileSync('docker',['compose','-p',project,'-f','docker-compose.stage7.yml','exec','-T','sqlserver','/bin/bash','-c','exec /opt/mssql-tools18/bin/sqlcmd -C -S localhost -U sa -P "$MSSQL_SA_PASSWORD" -d E_BatterySwap -b -h -1 -W'],{input:'SET NOCOUNT ON; SET QUOTED_IDENTIFIER ON;\n'+query+'\nGO\n',encoding:'utf8',stdio:['pipe','pipe','pipe']}).trim();}catch(e){throw Error(`SQL fixture/oracle failed: ${(e.stdout??'').toString().slice(0,1200)} ${(e.stderr??'').toString().slice(0,500)}`);}}
const id=x=>{assert.ok(Number.isSafeInteger(x)&&x>0);return x;};
const wait=ms=>new Promise(resolve=>setTimeout(resolve,ms));
async function until(fn,description,timeout=20000){const end=Date.now()+timeout;while(Date.now()<end){const result=await fn();if(result)return result;await wait(200);}throw Error(`Timeout: ${description}`);}
function client(token=null){return async(path,method='GET',body,headers={},expected=200)=>{const response=await fetch(base+path,{method,headers:{'Content-Type':'application/json',...(token?{Authorization:`Bearer ${token}`} :{}),...headers},body:body===undefined?undefined:JSON.stringify(body),signal:AbortSignal.timeout(15000)});assert.equal(response.status,expected,`${method} ${path}: unexpected HTTP status`);const result=await response.json();return result.data;};}
async function check(name,fn){if(process.env.STAGE7_API_FILTER&&!new RegExp(process.env.STAGE7_API_FILTER).test(name)){report.push({name,status:'NOT_RUN',reason:'Filtered selection'});return;}const start=Date.now();try{await fn();report.push({name,status:'PASS',ms:Date.now()-start});console.log(`PASS ${name}`);}catch(error){report.push({name,status:'FAIL',error:error.message,ms:Date.now()-start});throw error;}}
await mkdir(`.stage7/${runId}`,{recursive:true});
try{
 await until(async()=>{try{return(await fetch(base+'/api/health')).ok;}catch{return false;}},'runtime API health',60000);
 const publicApi=client();
 const adminLogin=await publicApi('/api/auth/login','POST',{email:process.env.BootstrapAdmin__Email,password:process.env.BootstrapAdmin__Password});const admin=client(adminLogin.accessToken);
 await check('deployed database health',async()=>{const response=await fetch(base+'/api/health/db',{headers:{Authorization:`Bearer ${adminLogin.accessToken}`}});assert.equal(response.status,200);assert.equal((await response.json()).database,'connected');});
 await check('upgrade 002 replay preserves users on deployed SQL',async()=>{const before=sql('SELECT COUNT(*) FROM dbo.Users;');const upgrade=await readFile('docs/database/upgrades/002-stage6-account-security.sql','utf8');sql(upgrade);sql(upgrade);assert.equal(sql('SELECT COUNT(*) FROM dbo.Users;'),before);assert.equal(sql('SELECT COUNT(*) FROM dbo.SchemaVersion WHERE VersionNumber=2;'),'1');});
 async function customer(){const email=`c-${randomUUID()}@stage7.test`,password=`S7!${randomUUID()}Aa`;await publicApi('/api/auth/register','POST',{email,password,fullName:'Stage 7 Customer'},{},201);const login=await publicApi('/api/auth/login','POST',{email,password});return {email,password,token:login.accessToken,api:client(login.accessToken)};}
 await check('auth ownership, validation, logout and token revocation',async()=>{const a=await customer(),b=await customer();const v=await a.api('/api/vehicles','POST',{licensePlate:`S7-${randomUUID().slice(0,10)}`,modelName:'Test',batteryCapacityCount:1},{},201);await b.api(`/api/vehicles/${v.vehicleId}`,'GET',undefined,{},404);await a.api('/api/batteries','GET',undefined,{},403);await a.api('/api/auth/logout','POST');await a.api('/api/auth/me','GET',undefined,{},401);await publicApi('/api/auth/login','POST',{email:b.email,password:'wrong-password'},{},401);});
 await check('deployed email outbox, SMTP, verification and password reset',async()=>{
  const c=await customer();
  async function mail(exclude){return until(async()=>{const list=await(await fetch('http://127.0.0.1:18025/api/v1/messages')).json();const item=list.messages?.find(m=>m.ID!==exclude&&m.To.some(to=>to.Address.toLowerCase()===c.email.toLowerCase()));if(!item)return false;const message=await(await fetch(`http://127.0.0.1:18025/api/v1/message/${item.ID}`)).json();return{id:item.ID,code:message.Text.match(/\b\d{8}\b/)?.[0]};},'SMTP inbox delivery');}
  await c.api('/api/auth/email-verification/send','POST');const verify=await mail();assert.ok(verify.code);await c.api('/api/auth/email-verification/confirm','POST',{code:verify.code});assert.equal((await c.api('/api/auth/email-verification')).verified,true);await c.api('/api/auth/email-verification/confirm','POST',{code:verify.code},{},400);
  await publicApi('/api/auth/forgot-password','POST',{email:c.email});const reset=await mail(verify.id);const password=`Changed!${randomUUID()}`;await publicApi('/api/auth/reset-password','POST',{email:c.email,code:reset.code,newPassword:password});await c.api('/api/auth/me','GET',undefined,{},401);assert.ok((await publicApi('/api/auth/login','POST',{email:c.email,password})).accessToken);
 });
 async function fixture(count){
  const c=await customer(),tag=randomUUID().slice(0,8);
  const vehicle=await c.api('/api/vehicles','POST',{licensePlate:`S7-${tag}`,modelName:'Stage 7',batteryCapacityCount:count},{},201);
  const station=await admin('/api/stations','POST',{stationCode:`S7-${tag}`,stationName:`Stage 7 ${tag}`,address:'Test environment',qrIdentifier:`qr-${tag}`,latitude:null,longitude:null},{},201);
  const slots=[];for(let i=0;i<count*2;i++){slots.push(await admin(`/api/stations/${station.stationId}/slots`,'POST',{slotNumber:i+1},{},201));}
  const returned=[],issued=[];
  for(let i=0;i<count*2;i++){const battery=await admin('/api/batteries','POST',{serialNumber:`S7-${tag}-${i}`},{},201);await admin(`/api/batteries/${battery.batteryId}/operational-status`,'PATCH',{status:'Normal',reason:'Test fixture'});(i<count?returned:issued).push(battery);}
  sql(`UPDATE dbo.Slot SET DoorStatus='CLOSED',LockStatus='LOCKED' WHERE StationId=${id(station.stationId)};`);
  for(const slot of slots)await admin(`/api/slots/${slot.slotId}/operational-status`,'PATCH',{status:'Available',reason:'Test fixture'});
  for(let i=0;i<count;i++)sql(`UPDATE dbo.Battery SET LocationType='SLOT',CurrentSlotId=${id(slots[count+i].slotId)},SOC=95,SOH=95,Temperature=25,LastTelemetryAt=SYSUTCDATETIME() WHERE BatteryId=${id(issued[i].batteryId)};`);
  for(const battery of returned)sql(`UPDATE dbo.Battery SET SOC=20,SOH=95,Temperature=25,LastTelemetryAt=SYSUTCDATETIME() WHERE BatteryId=${id(battery.batteryId)};`);
  await admin(`/api/stations/${station.stationId}/operational-status`,'PATCH',{status:'Active',reason:'Test fixture'});
  await admin('/api/handovers','POST',{vehicleId:vehicle.vehicleId,batteryIds:returned.map(x=>x.batteryId)},{'Idempotency-Key':randomUUID()},201);
  const output=compose(['exec','-T','-e',`StationKey__StationId=${id(station.stationId)}`,'api','dotnet','EBatterySwap.API.dll','--rotate-station-key']);
  const keyId=output.match(/Station key identifier: (.+)/)?.[1]?.trim(),secret=output.match(/Station secret \(shown once\): (.+)/)?.[1]?.trim();assert.ok(keyId&&secret,'Station credential creation failed');
  const stationApi=client();const headers={'X-Station-Key-Id':keyId,'X-Station-Secret':secret};
  await stationApi(`/api/simulator/stations/${station.stationId}/heartbeat`,'POST',{version:1,occurredAt:new Date().toISOString()},headers);
  return {c,vehicle,station,slots,returned,issued,headers,stationApi};
 }
 async function event(f,type,commandId=null,slotId=null,batteryId=null,payload=null){const eventIdentifier=randomUUID();await f.stationApi(`/api/simulator/stations/${f.station.stationId}/events`,'POST',{version:1,eventIdentifier,eventType:type,occurredAt:new Date().toISOString(),commandId,slotId,batteryId,payload},f.headers,202);await until(()=>{const status=sql(`SELECT ProcessingStatus FROM dbo.StationEvent WHERE StationId=${id(f.station.stationId)} AND EventIdentifier='${eventIdentifier}';`);if(status==='FAILED')throw Error(`Worker rejected ${type}`);return status==='PROCESSED';},`worker processes ${type}`);}
 async function poll(f,type,slot){return until(async()=>{const commands=await f.stationApi(`/api/simulator/stations/${f.station.stationId}/commands?limit=20`,'GET',undefined,f.headers);const command=commands.find(c=>c.commandType===type&&c.slotId===slot);if(command)assert.match(command.deadlineAt,/Z$/,'Device deadlines must declare UTC');return command;},`command ${type}`);}
 const swapBody=f=>({vehicleId:f.vehicle.vehicleId,stationId:f.station.stationId,returnedBatteryIds:f.returned.map(b=>b.batteryId)});
 await check('deployed concurrent reservation, cancellation and rollback guards',async()=>{
  const f=await fixture(1),body=swapBody(f);
  const results=await Promise.all([0,1].map(()=>fetch(base+'/api/swaps',{method:'POST',headers:{'Content-Type':'application/json',Authorization:`Bearer ${f.c.token}`,'Idempotency-Key':randomUUID()},body:JSON.stringify(body)})));
  assert.deepEqual(results.map(r=>r.status).sort(),[202,409]);const session=(await results.find(r=>r.status===202).json()).data;
  await f.c.api(`/api/swaps/${session.swapSessionId}/cancel`,'POST');assert.equal(sql(`SELECT COUNT(*) FROM dbo.ResourceReservation WHERE OwnerType='SWAP' AND OwnerId=${id(session.swapSessionId)} AND ReleasedAt IS NULL;`),'0');
  const all=await f.stationApi(`/api/simulator/stations/${f.station.stationId}/commands`,'GET',undefined,f.headers);assert.equal(all.filter(c=>c.commandType==='UNLOCK_DOOR').length,0);
 });
 await check('deployed lost response AFTER commit retries the same resource',async()=>{
  const f=await fixture(1),body=swapBody(f),key=randomUUID();let committed;
  const proxy=createServer(async(req,res)=>{try{const chunks=[];for await(const chunk of req)chunks.push(chunk);const upstream=await fetch(base+'/api/swaps',{method:'POST',headers:{'Content-Type':'application/json',Authorization:`Bearer ${f.c.token}`,'Idempotency-Key':key},body:Buffer.concat(chunks)});assert.equal(upstream.status,202);committed=(await upstream.json()).data.swapSessionId;res.socket.destroy();}catch{res.destroy();}});
  await new Promise(resolve=>proxy.listen(0,'127.0.0.1',resolve));try{await assert.rejects(fetch(`http://127.0.0.1:${proxy.address().port}`,{method:'POST',body:JSON.stringify(body),signal:AbortSignal.timeout(15000)}));}finally{await new Promise(resolve=>proxy.close(resolve));}
  assert.ok(committed);const retry=await f.c.api('/api/swaps','POST',body,{'Idempotency-Key':key},202);assert.equal(retry.swapSessionId,committed);assert.equal(sql(`SELECT COUNT(*) FROM dbo.SwapSession WHERE VehicleId=${id(f.vehicle.vehicleId)};`),'1');await f.c.api(`/api/swaps/${committed}/cancel`,'POST');
 });
 await check('deployed unavailable station and stale telemetry reject without leaked swap',async()=>{
  const f=await fixture(1),body=swapBody(f);await admin(`/api/stations/${f.station.stationId}/operational-status`,'PATCH',{status:'Maintenance',reason:'Test unavailable'});await f.c.api('/api/swaps','POST',body,{'Idempotency-Key':randomUUID()},409);await admin(`/api/stations/${f.station.stationId}/operational-status`,'PATCH',{status:'Active',reason:'Test restored'});
  sql(`UPDATE dbo.Battery SET LastTelemetryAt=DATEADD(minute,-10,SYSUTCDATETIME()) WHERE BatteryId=${id(f.issued[0].batteryId)};`);await f.c.api('/api/swaps','POST',body,{'Idempotency-Key':randomUUID()},409);assert.equal(sql(`SELECT COUNT(*) FROM dbo.SwapSession WHERE VehicleId=${id(f.vehicle.vehicleId)};`),'0');
 });
 await check('deployed worker timeout/offline retains resources until complete correlated snapshot',async()=>{
  const f=await fixture(1),session=await f.c.api('/api/swaps','POST',swapBody(f),{'Idempotency-Key':randomUUID()},202);const command=await poll(f,'UNLOCK_DOOR',f.slots[0].slotId);
  sql(`UPDATE dbo.CommandDelivery SET DeadlineAt=DATEADD(second,-1,SYSUTCDATETIME()) WHERE CommandId=${id(command.commandId)}; UPDATE dbo.Station SET LastSeenAt=DATEADD(minute,-2,SYSUTCDATETIME()) WHERE StationId=${id(f.station.stationId)};`);
  await until(async()=>Boolean((await f.c.api(`/api/swaps/${session.swapSessionId}`)).failureReason),'worker timeout');assert.equal((await f.c.api(`/api/swaps/${session.swapSessionId}`)).endedAt,null);assert.ok(Number(sql(`SELECT COUNT(*) FROM dbo.ResourceReservation WHERE OwnerType='SWAP' AND OwnerId=${id(session.swapSessionId)} AND ReleasedAt IS NULL;`))>0);
  const reconcile=await admin(`/api/operations/swaps/${session.swapSessionId}/reconcile`,'POST',undefined,{},202);await poll(f,'REQUEST_SNAPSHOT',null);
  const snapshot=slots=>f.stationApi(`/api/simulator/stations/${f.station.stationId}/snapshots`,'POST',{version:1,eventIdentifier:randomUUID(),occurredAt:new Date().toISOString(),commandId:reconcile.commandId,slots},f.headers,202);
  const receive={slotId:f.slots[0].slotId,doorStatus:'CLOSED',lockStatus:'LOCKED',batteryId:null};await snapshot([receive]);await wait(2000);assert.equal((await f.c.api(`/api/swaps/${session.swapSessionId}`)).endedAt,null);
  await snapshot([receive,{slotId:f.slots[1].slotId,doorStatus:'CLOSED',lockStatus:'LOCKED',batteryId:f.issued[0].batteryId}]);await until(async()=>(await f.c.api(`/api/swaps/${session.swapSessionId}`)).status==='Failed','safe terminal after snapshot');
 });
 for(const [capacity,partial,selected] of [[1,false,1],[2,false,2],[2,true,2],[2,false,1]])await check(`deployed exchange ${selected} of ${capacity} batteries${partial?' partial after door fault':''}: worker, assignments, positions and reservations`,async()=>{
  const count=selected,f=await fixture(capacity),key=randomUUID(),body={vehicleId:f.vehicle.vehicleId,stationId:f.station.stationId,returnedBatteryIds:f.returned.slice(0,count).map(x=>x.batteryId)};
  const session=await f.c.api('/api/swaps','POST',body,{'Idempotency-Key':key},202),repeat=await f.c.api('/api/swaps','POST',body,{'Idempotency-Key':key},202);assert.equal(session.swapSessionId,repeat.swapSessionId);
  await f.c.api('/api/swaps','POST',{...body,returnedBatteryIds:[f.issued[0].batteryId]},{'Idempotency-Key':key},409);
  await f.c.api('/api/swaps','POST',body,{'Idempotency-Key':randomUUID()},409);
  const initial=await f.c.api(`/api/swaps/${session.swapSessionId}/progress`);assert.equal(initial.canCancel,true);assert.equal(initial.returnSlotNumber,1,'Progress must expose allocated slot before physical return');
  for(let i=0;i<count;i++){
   const receive=f.slots[i].slotId,issue=f.slots[capacity+i].slotId;
   if(partial&&i===1){
    const failed=await poll(f,'UNLOCK_DOOR',receive);await event(f,'COMMAND_FAILED',failed.commandId);
    const uncertain=await f.c.api(`/api/swaps/${session.swapSessionId}`);assert.equal(uncertain.status,'InProgress');assert.ok(uncertain.failureReason);assert.equal(uncertain.endedAt,null);
    const reconcile=await admin(`/api/operations/swaps/${session.swapSessionId}/reconcile`,'POST',undefined,{},202);
    await poll(f,'REQUEST_SNAPSHOT',null);
    const slots=f.slots.map((s,n)=>({slotId:s.slotId,doorStatus:'CLOSED',lockStatus:'LOCKED',batteryId:n===0?f.returned[0].batteryId:n===3?f.issued[1].batteryId:null}));
    await f.stationApi(`/api/simulator/stations/${f.station.stationId}/snapshots`,'POST',{version:1,eventIdentifier:randomUUID(),occurredAt:new Date().toISOString(),commandId:reconcile.commandId,slots},f.headers,202);
    await until(async()=>(await f.c.api(`/api/swaps/${session.swapSessionId}`)).status==='PartiallyCompleted','partial reconciliation');break;
   }
   for(const [slot,step,battery] of [[receive,'RETURN',f.returned[i].batteryId],[issue,'ISSUE',f.issued[i].batteryId]]){
    const unlock=await poll(f,'UNLOCK_DOOR',slot);assert.equal((await f.c.api(`/api/swaps/${session.swapSessionId}/progress`)).canCancel,false);await f.c.api(`/api/swaps/${session.swapSessionId}/cancel`,'POST',undefined,{},409);await event(f,'COMMAND_SUCCEEDED',unlock.commandId);await event(f,'DOOR_STATE',null,slot,null,{version:1,status:'OPEN'});await event(f,'LOCK_STATE',null,slot,null,{version:1,status:'UNLOCKED'});await event(f,step==='RETURN'?'BATTERY_RETURNED':'BATTERY_ISSUED',unlock.commandId,slot,battery);
    const lock=await poll(f,'LOCK_DOOR',slot);await event(f,'COMMAND_SUCCEEDED',lock.commandId);await event(f,'DOOR_STATE',null,slot,null,{version:1,status:'CLOSED'});await event(f,'LOCK_STATE',null,slot,null,{version:1,status:'LOCKED'});
   }
   const current=await f.c.api(`/api/swaps/${session.swapSessionId}`);assert.equal(current.items[i].status,'Completed');if(i<count-1)assert.equal(current.status,'InProgress');
  }
  const final=await f.c.api(`/api/swaps/${session.swapSessionId}`);assert.equal(final.status,partial?'PartiallyCompleted':'Completed');assert.ok(final.endedAt);
  assert.match(final.startedAt,/Z$/,'Persisted swap timestamps must declare UTC');assert.match(final.endedAt,/Z$/);
  for(let i=0;i<(partial?1:count);i++){assert.equal(final.items[i].returnSlotNumber,f.slots[i].slotNumber);assert.equal(final.items[i].issueSlotNumber,f.slots[capacity+i].slotNumber);assert.equal(final.items[i].returnedSerialNumber,f.returned[i].serialNumber);assert.equal(final.items[i].issuedSerialNumber,f.issued[i].serialNumber);}
  const assignments=await f.c.api(`/api/vehicles/${f.vehicle.vehicleId}/assignments?pageSize=100`);assert.deepEqual(assignments.items.filter(x=>!x.endedAt).map(x=>x.batteryId).sort(),(partial?[f.issued[0].batteryId,f.returned[1].batteryId]:[...f.issued.slice(0,count),...f.returned.slice(count)].map(x=>x.batteryId)).sort());
  assert.ok(assignments.items.every(x=>x.serialNumber),'Owned assignment projection exposes serial without granting inventory access');
  assert.equal(sql(`SELECT COUNT(*) FROM dbo.ResourceReservation WHERE OwnerType='SWAP' AND OwnerId=${id(session.swapSessionId)} AND ReleasedAt IS NULL;`),'0');
  for(let i=0;i<(partial?1:count);i++)assert.equal(sql(`SELECT CurrentSlotId FROM dbo.Battery WHERE BatteryId=${id(f.returned[i].batteryId)};`),String(f.slots[i].slotId));
 });
 await extendedCases({check,fixture,customer,client,publicApi,admin,adminLogin,sql,id,until,wait,event,poll,swapBody,compose,base});
 await advancedCases({check,fixture,customer,admin,publicApi,sql,id,until,poll,swapBody,compose,base});
 await finishingCases({check,fixture,customer,admin,publicApi,sql,id,until,wait,event,poll,swapBody,compose,base});
 const browserFixtures=[];
 for(const [scenario,count] of [['one',1],['two',2],['subset',2],['door',1],['partial',2],['offline',1],['reload',1],['charge-ui',1],['charge-fault-ui',1],['charge-reconcile',1],['lock-after-issue',2]]){const f=await fixture(count);browserFixtures.push({scenario,count,customer:{email:f.c.email,password:f.c.password,token:f.c.token},vehicle:f.vehicle,station:f.station,slots:f.slots,returned:f.returned,issued:f.issued,headers:f.headers,config:{stationId:f.station.stationId,stationCode:f.station.stationCode,stationName:f.station.stationName,slots:f.slots.map((s,i)=>({slotId:s.slotId,slotNumber:s.slotNumber,doorStatus:'Closed',lockStatus:'Locked',batteryId:i<count?null:f.issued[i-count].batteryId})),batteries:[...f.returned,...f.issued].map(b=>({batteryId:b.batteryId,serialNumber:b.serialNumber,soc:f.returned.includes(b)?20:scenario.startsWith('charge-')?60:95,soh:95,temperature:25}))}});}
 await writeFile(`.stage7/${runId}/browser-fixture.json`,JSON.stringify(browserFixtures),{mode:0o600});
}catch(error){console.error(error.message);process.exitCode=1;}
finally{await writeFile(`.stage7/${runId}/deployed-report-${process.env.STAGE7_ITERATION??'1'}.json`,JSON.stringify({runId,layer:'deployed-api-with-HTTP-event-driver',cases:report},null,2));}
