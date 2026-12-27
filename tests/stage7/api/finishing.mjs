import assert from 'node:assert/strict';
import {randomUUID} from 'node:crypto';

export async function finishingCases({check,fixture,customer,admin,publicApi,sql,id,until,wait,event,poll,swapBody,compose,base}){
 const postSwap=(f,body=swapBody(f),key=randomUUID())=>f.c.api('/api/swaps','POST',body,{'Idempotency-Key':key},202);
 const session=(f,s)=>f.c.api(`/api/swaps/${s.swapSessionId}`);
 const reservations=s=>Number(sql(`SELECT COUNT(*) FROM dbo.ResourceReservation WHERE OwnerType='SWAP' AND OwnerId=${id(s.swapSessionId)} AND ReleasedAt IS NULL;`));
 async function transfer(f,slot,battery,kind,lock=true){
  const command=await poll(f,'UNLOCK_DOOR',slot);
  await event(f,'COMMAND_SUCCEEDED',command.commandId);await event(f,'DOOR_STATE',null,slot,null,{version:1,status:'OPEN'});await event(f,'LOCK_STATE',null,slot,null,{version:1,status:'UNLOCKED'});
  await event(f,kind==='RETURN'?'BATTERY_RETURNED':'BATTERY_ISSUED',command.commandId,slot,battery);
  const close=await poll(f,'LOCK_DOOR',slot);
  if(lock){await event(f,'COMMAND_SUCCEEDED',close.commandId);await event(f,'DOOR_STATE',null,slot,null,{version:1,status:'CLOSED'});await event(f,'LOCK_STATE',null,slot,null,{version:1,status:'LOCKED'});}
  return close;
 }
 async function startCharge(f){
  const slot=f.slots[f.returned.length].slotId,battery=f.issued[0].batteryId;
  const command=await admin('/api/charging-requests','POST',{slotId:slot,batteryId:battery},{'Idempotency-Key':randomUUID()},202);
  await poll(f,'START_CHARGING',slot);await event(f,'CHARGING_STARTED',command.commandId,slot,battery);await event(f,'COMMAND_SUCCEEDED',command.commandId);
  const chargeId=Number(sql(`SELECT ChargingSessionId FROM dbo.ChargingSession WHERE BatteryId=${id(battery)} AND EndedAt IS NULL;`));id(chargeId);
  return {slot,battery,chargeId,commandId:command.commandId};
 }
 async function chargeReservations(chargeId){return Number(sql(`SELECT COUNT(*) FROM dbo.ResourceReservation WHERE OwnerType='CHARGING' AND OwnerId=${id(chargeId)} AND ReleasedAt IS NULL;`));}

 await check('finish request lookup is read-only, scoped, and returns current terminal state',async()=>{
  const f=await fixture(1),other=await customer(),key=randomUUID(),before=sql('SELECT COUNT(*) FROM dbo.SwapSession;');
  await f.c.api(`/api/swaps/by-request?key=${key}`,'GET',undefined,{},404);assert.equal(sql('SELECT COUNT(*) FROM dbo.SwapSession;'),before);
  const s=await postSwap(f,swapBody(f),key);assert.equal((await f.c.api(`/api/swaps/by-request?key=${key}`)).swapSessionId,s.swapSessionId);
  await other.api(`/api/swaps/by-request?key=${key}`,'GET',undefined,{},404);await admin(`/api/swaps/by-request?key=${key}`,'GET',undefined,{},403);
  await f.c.api(`/api/swaps/${s.swapSessionId}/cancel`,'POST');assert.equal((await f.c.api(`/api/swaps/by-request?key=${key}`)).status,'Cancelled');
  await f.c.api('/api/swaps/by-request?key=bad%20key','GET',undefined,{},400);
 });

 await check('finish rotated station key revokes old credential and accepts only the new secret',async()=>{
  const f=await fixture(1),out=compose(['exec','-T','-e',`StationKey__StationId=${id(f.station.stationId)}`,'api','dotnet','EBatterySwap.API.dll','--rotate-station-key']);
  const key=out.match(/Station key identifier: (.+)/)?.[1]?.trim(),secret=out.match(/Station secret \(shown once\): (.+)/)?.[1]?.trim();assert.ok(key&&secret);
  await publicApi(`/api/simulator/stations/${f.station.stationId}/commands`,'GET',undefined,f.headers,401);
  await publicApi(`/api/simulator/stations/${f.station.stationId}/heartbeat`,'POST',{version:1,occurredAt:new Date().toISOString()},{'X-Station-Key-Id':key,'X-Station-Secret':secret});
 });

 await check('finish same vehicle at two stations and swap-charge races preserve unique owners',async()=>{
  const a=await fixture(1),b=await fixture(1);
  const responses=await Promise.all([a,b].map(f=>fetch(base+'/api/swaps',{method:'POST',headers:{Authorization:`Bearer ${a.c.token}`,'Content-Type':'application/json','Idempotency-Key':randomUUID()},body:JSON.stringify({...swapBody(a),stationId:f.station.stationId})})));
  for(const response of responses)if(response.status>=500){const p=await response.clone().json();throw Error(`Two-station race HTTP ${response.status}: ${p.detail?.split('\n')[0]}`);}
  assert.deepEqual(responses.map(r=>r.status).sort(),[202,409],'same vehicle at two stations');const s=(await responses.find(r=>r.status===202).json()).data;
  assert.equal(sql(`SELECT COUNT(*) FROM dbo.ResourceReservation WHERE VehicleId=${id(a.vehicle.vehicleId)} AND ReleasedAt IS NULL;`),'1');await a.c.api(`/api/swaps/${s.swapSessionId}/cancel`,'POST');
  const f=await fixture(1),adminLogin=await publicApi('/api/auth/login','POST',{email:process.env.BootstrapAdmin__Email,password:process.env.BootstrapAdmin__Password});
  const race=await Promise.all([
   fetch(base+'/api/swaps',{method:'POST',headers:{Authorization:`Bearer ${f.c.token}`,'Content-Type':'application/json','Idempotency-Key':randomUUID()},body:JSON.stringify(swapBody(f))}),
   fetch(base+'/api/charging-requests',{method:'POST',headers:{Authorization:`Bearer ${adminLogin.accessToken}`,'Content-Type':'application/json','Idempotency-Key':randomUUID()},body:JSON.stringify({slotId:f.slots[1].slotId,batteryId:f.issued[0].batteryId})})
  ]);
  for(const response of race)if(response.status>=500){const p=await response.clone().json();throw Error(`Swap-charge race HTTP ${response.status}: ${p.detail?.split('\n')[0]}`);}
  assert.deepEqual(race.map(r=>r.status).sort(),[202,409],'swap versus charging');assert.equal(sql(`SELECT COUNT(*) FROM dbo.ResourceReservation WHERE ResourceType='BATTERY' AND ResourceId=${id(f.issued[0].batteryId)} AND ReleasedAt IS NULL;`),'1');
 });

 await check('finish wrong physical return records evidence without granting an issued battery',async()=>{
  const f=await fixture(2),s=await postSwap(f,{...swapBody(f),returnedBatteryIds:[f.returned[0].batteryId]}),slot=f.slots[0].slotId;
  const command=await poll(f,'UNLOCK_DOOR',slot);await event(f,'COMMAND_SUCCEEDED',command.commandId);await event(f,'DOOR_STATE',null,slot,null,{version:1,status:'OPEN'});await event(f,'LOCK_STATE',null,slot,null,{version:1,status:'UNLOCKED'});
  await event(f,'BATTERY_RETURNED',command.commandId,slot,f.returned[1].batteryId);
  const current=await session(f,s);assert.equal(current.endedAt,null);assert.ok(current.failureReason);assert.ok(reservations(s)>0);
  assert.equal(sql(`SELECT CurrentSlotId FROM dbo.Battery WHERE BatteryId=${id(f.returned[1].batteryId)};`),String(slot));
  assert.equal(sql(`SELECT COUNT(*) FROM dbo.BatteryAssignment WHERE VehicleId=${id(f.vehicle.vehicleId)} AND EndedAt IS NULL;`),'2');
  assert.equal(sql(`SELECT COUNT(*) FROM dbo.StationCommand WHERE SwapItemId=${id(current.items[0].swapItemId)} AND CommandType='UNLOCK_DOOR' AND SlotId<>${id(slot)};`),'0');
 });

 await check('finish duplicate or mismatched snapshot never forces a terminal session',async()=>{
  const f=await fixture(1),s=await postSwap(f),unlock=await poll(f,'UNLOCK_DOOR',f.slots[0].slotId);await event(f,'COMMAND_FAILED',unlock.commandId);
  const reconcile=await admin(`/api/operations/swaps/${s.swapSessionId}/reconcile`,'POST',undefined,{},202);await poll(f,'REQUEST_SNAPSHOT',null);
  const empty={slotId:f.slots[0].slotId,doorStatus:'CLOSED',lockStatus:'LOCKED',batteryId:null},full={slotId:f.slots[1].slotId,doorStatus:'CLOSED',lockStatus:'LOCKED',batteryId:f.issued[0].batteryId};
  async function snapshot(slots,status){const eventIdentifier=randomUUID();await f.stationApi(`/api/simulator/stations/${f.station.stationId}/snapshots`,'POST',{version:1,eventIdentifier,occurredAt:new Date().toISOString(),commandId:reconcile.commandId,slots},f.headers,202);await until(()=>sql(`SELECT ProcessingStatus FROM dbo.StationEvent WHERE StationId=${id(f.station.stationId)} AND EventIdentifier='${eventIdentifier}';`)===status,'snapshot receipt reaches expected worker state');}
  await snapshot([empty,empty,full],'FAILED');assert.equal((await session(f,s)).endedAt,null);assert.ok(reservations(s)>0);
  await snapshot([{...empty,batteryId:f.returned[0].batteryId},full],'PROCESSED');assert.equal((await session(f,s)).endedAt,null);assert.ok(reservations(s)>0);
  await snapshot([empty,full],'PROCESSED');await until(async()=>(await session(f,s)).status==='Failed','complete matching snapshot closes safely');assert.equal(reservations(s),0);
 });

 await check('finish lock fault after issue preserves new ownership then resumes after physical closure',async()=>{
  const f=await fixture(1),s=await postSwap(f);await transfer(f,f.slots[0].slotId,f.returned[0].batteryId,'RETURN');
  const lock=await transfer(f,f.slots[1].slotId,f.issued[0].batteryId,'ISSUE',false);await event(f,'COMMAND_FAILED',lock.commandId);
  let current=await session(f,s);assert.equal(current.items[0].status,'IssueConfirmed');assert.equal(current.endedAt,null);assert.ok(reservations(s)>0);
  const assignments=await f.c.api(`/api/vehicles/${f.vehicle.vehicleId}/assignments`);assert.deepEqual(assignments.items.filter(x=>!x.endedAt).map(x=>x.batteryId),[f.issued[0].batteryId]);
  const reconcile=await admin(`/api/operations/swaps/${s.swapSessionId}/reconcile`,'POST',undefined,{},202);await poll(f,'REQUEST_SNAPSHOT',null);
  await f.stationApi(`/api/simulator/stations/${f.station.stationId}/snapshots`,'POST',{version:1,eventIdentifier:randomUUID(),occurredAt:new Date().toISOString(),commandId:reconcile.commandId,slots:[{slotId:f.slots[0].slotId,doorStatus:'CLOSED',lockStatus:'LOCKED',batteryId:f.returned[0].batteryId},{slotId:f.slots[1].slotId,doorStatus:'OPEN',lockStatus:'UNLOCKED',batteryId:null}]},f.headers,202);
  await wait(1500);assert.equal((await session(f,s)).endedAt,null);
  await event(f,'DOOR_STATE',null,f.slots[1].slotId,null,{version:1,status:'CLOSED'});await event(f,'LOCK_STATE',null,f.slots[1].slotId,null,{version:1,status:'LOCKED'});
  await until(async()=>(await session(f,s)).status==='Completed','physical closure after repair completes issued item');assert.equal(reservations(s),0);
 });

 for(const [code,outcome] of [['OVER_TEMPERATURE','Failed'],['CHARGING_FAULT','Failed'],['DOOR_FAULT','Interrupted']])await check(`finish charging ${code} awaits physical stop then becomes ${outcome}`,async()=>{
  const f=await fixture(1),c=await startCharge(f);
  if(code==='OVER_TEMPERATURE')await event(f,'TELEMETRY_MEASURED',null,c.slot,c.battery,{version:1,soc:95,soh:95,temperature:80});
  else await event(f,'FAULT',c.commandId,c.slot,null,{version:1,code});
  const stop=await poll(f,'STOP_CHARGING',c.slot);assert.equal((await admin(`/api/charging-sessions/${c.chargeId}`)).status,'Charging');assert.equal(await chargeReservations(c.chargeId),2);
  await event(f,'CHARGING_STOPPED',stop.commandId,c.slot,c.battery);await event(f,'COMMAND_SUCCEEDED',stop.commandId);
  const final=await admin(`/api/charging-sessions/${c.chargeId}`);assert.equal(final.status,outcome);assert.ok(final.endedAt);assert.equal(await chargeReservations(c.chargeId),0);
 });

 await check('finish stale hot telemetry cannot issue a new stop; failed stop keeps charge reserved',async()=>{
  const f=await fixture(1),c=await startCharge(f),eventIdentifier=randomUUID();
  await f.stationApi(`/api/simulator/stations/${f.station.stationId}/events`,'POST',{version:1,eventIdentifier,eventType:'TELEMETRY_MEASURED',occurredAt:new Date(Date.now()-60000).toISOString(),slotId:c.slot,batteryId:c.battery,payload:{version:1,soc:100,soh:95,temperature:90}},f.headers,202);
  await until(()=>sql(`SELECT ProcessingStatus FROM dbo.StationEvent WHERE StationId=${id(f.station.stationId)} AND EventIdentifier='${eventIdentifier}';`)==='PROCESSED','stale telemetry only enters history');
  assert.equal(sql(`SELECT COUNT(*) FROM dbo.StationCommand WHERE ChargingSessionId=${id(c.chargeId)} AND CommandType='STOP_CHARGING';`),'0');
  const stop=await admin(`/api/charging-sessions/${c.chargeId}/stop`,'POST',{reason:'Operator requested stop'},{},202);await poll(f,'STOP_CHARGING',c.slot);await event(f,'COMMAND_FAILED',stop.commandId);
  assert.equal((await admin(`/api/charging-sessions/${c.chargeId}`)).status,'Charging');assert.equal(await chargeReservations(c.chargeId),2);
 });

 await check('finish catalog search and status filter run before pagination; manual station code is unambiguous',async()=>{
  const tag=randomUUID().slice(0,8),prefix=`SEARCH-${tag}`,batteries=[];
  for(let i=0;i<3;i++){const b=await admin('/api/batteries','POST',{serialNumber:`${prefix}-${i}`},{},201);batteries.push(b);await admin(`/api/batteries/${b.batteryId}/operational-status`,'PATCH',{status:i===2?'Fault':'Normal',reason:'Filter fixture'});}
  const first=await admin(`/api/batteries?search=${prefix}&status=Normal&pageSize=1&page=1`),second=await admin(`/api/batteries?search=${prefix}&status=Normal&pageSize=1&page=2`);assert.equal(first.totalCount,2);assert.equal(second.totalCount,2);assert.notEqual(first.items[0].batteryId,second.items[0].batteryId);
  await admin('/api/batteries?status=not-a-status','GET',undefined,{},400);
  const c=await customer(),s=await admin('/api/stations','POST',{stationCode:prefix,stationName:prefix,address:'Search fixture',qrIdentifier:`QR-${prefix}`,latitude:10.75,longitude:106.66},{},201);
  const result=await c.api(`/api/stations?search=${prefix}&status=Inactive&pageSize=1`);assert.equal(result.totalCount,1);assert.equal(result.items[0].stationId,s.stationId);
  assert.equal((await c.api(`/api/stations/resolve-code?code=${prefix.toLowerCase()}`)).stationId,s.stationId);
  await c.api(`/api/stations/resolve-qr?qr=${prefix}`,'GET',undefined,{},404);
  await c.api('/api/stations?status=unknown','GET',undefined,{},400);
 });

 await check('finish SMTP retry cap stops after the last permitted failed attempt',async()=>{
  let c;compose(['stop','mailpit']);
  try{
   c=await customer();
   await c.api('/api/auth/email-verification/send','POST');await until(()=>Number(sql(`SELECT COALESCE(MAX(Attempts),0) FROM dbo.AccountMail WHERE Recipient='${c.email}';`))>=1,'first SMTP failure recorded');
   // Fault injection advances the retry clock to the final permitted attempt, not the business outcome.
   sql(`UPDATE dbo.AccountMail SET Attempts=4,NextAttemptAt=DATEADD(second,-1,SYSUTCDATETIME()) WHERE Recipient='${c.email}' AND SentAt IS NULL;`);
   await until(()=>Number(sql(`SELECT Attempts FROM dbo.AccountMail WHERE Recipient='${c.email}';`))===5,'last SMTP attempt recorded');
  }finally{compose(['start','mailpit']);}
  await wait(7000);assert.equal(sql(`SELECT Attempts FROM dbo.AccountMail WHERE Recipient='${c.email}' AND SentAt IS NULL;`),'5');
 });
}
