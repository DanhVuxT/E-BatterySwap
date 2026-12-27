import assert from 'node:assert/strict';
import {randomUUID} from 'node:crypto';

// Uses the same isolated runtime, HTTP clients and read-only business oracles as deployed.mjs.
export async function extendedCases({check,fixture,customer,client,publicApi,admin,adminLogin,sql,id,until,wait,event,poll,swapBody,compose,base}) {
 const heartbeat=f=>f.stationApi(`/api/simulator/stations/${f.station.stationId}/heartbeat`,'POST',{version:1,occurredAt:new Date().toISOString()},f.headers);
 const activeReservations=session=>Number(sql(`SELECT COUNT(*) FROM dbo.ResourceReservation WHERE OwnerType='SWAP' AND OwnerId=${id(session)} AND ReleasedAt IS NULL;`));
 const send=(f,body,status=202)=>f.stationApi(`/api/simulator/stations/${f.station.stationId}/events`,'POST',body,f.headers,status);
 const processed=(f,identifier)=>until(()=>sql(`SELECT ProcessingStatus FROM dbo.StationEvent WHERE StationId=${id(f.station.stationId)} AND EventIdentifier='${identifier}';`)==='PROCESSED','durable inbox processed');

 await check('deployed concurrent SAME key creates exactly one swap',async()=>{
  const f=await fixture(1),key=randomUUID(),body=swapBody(f);
  const sessions=await Promise.all([1,2].map(()=>f.c.api('/api/swaps','POST',body,{'Idempotency-Key':key},202)));
  assert.equal(sessions[0].swapSessionId,sessions[1].swapSessionId);
  assert.equal(sql(`SELECT COUNT(*) FROM dbo.SwapSession WHERE VehicleId=${id(f.vehicle.vehicleId)};`),'1');
  await f.c.api(`/api/swaps/${sessions[0].swapSessionId}/cancel`,'POST');
 });

 await check('deployed station credentials, event replay, ordering and mixed 207 receipts',async()=>{
  const f=await fixture(1),other=await fixture(1),path=`/api/simulator/stations/${f.station.stationId}/events`;
  await publicApi(`/api/simulator/stations/${f.station.stationId}/commands`,'GET',undefined,{},401);
  await publicApi(`/api/simulator/stations/${other.station.stationId}/commands`,'GET',undefined,f.headers,401);
  await publicApi(`/api/simulator/stations/${f.station.stationId}/commands`,'GET',undefined,{...f.headers,'X-Station-Secret':'incorrect'},401);
  await publicApi(`/api/simulator/stations/${f.station.stationId}/heartbeat`,'POST',{version:1,occurredAt:new Date().toISOString().replace(/Z$/,'')},f.headers,400);
  const input={version:1,eventIdentifier:randomUUID(),eventType:'TELEMETRY_MEASURED',occurredAt:new Date().toISOString(),slotId:f.slots[1].slotId,batteryId:f.issued[0].batteryId,payload:{version:1,soc:91,soh:94,temperature:26}};
  await send(f,input);await processed(f,input.eventIdentifier);
  const replay=await send(f,input);assert.equal(replay[0].replayed,true);assert.equal(replay[0].status,200);
  const conflict=await send(f,{...input,payload:{...input.payload,soc:70}},207);assert.equal(conflict[0].status,409);
  const old={...input,eventIdentifier:randomUUID(),occurredAt:new Date(Date.now()-60000).toISOString(),payload:{version:1,soc:10,soh:80,temperature:20}};
  await send(f,old);await processed(f,old.eventIdentifier);
  assert.equal(Number(sql(`SELECT SOC FROM dbo.Battery WHERE BatteryId=${id(f.issued[0].batteryId)};`)),91);
  assert.equal(sql(`SELECT COUNT(*) FROM dbo.BatteryTelemetry WHERE BatteryId=${id(f.issued[0].batteryId)};`),'2');
  const receipts=await f.stationApi(path,'POST',[
   {version:1,eventIdentifier:randomUUID(),eventType:'HEARTBEAT',occurredAt:new Date().toISOString()},
   {...input,eventIdentifier:randomUUID(),slotId:other.slots[1].slotId},
   {version:1,eventIdentifier:randomUUID(),eventType:'COMMAND_ACCEPTED',occurredAt:new Date().toISOString(),commandId:2147483647}
  ],f.headers,207);
  assert.deepEqual(receipts.map(x=>x.status),[202,409,409]);
  assert.equal(sql(`SELECT COUNT(*) FROM dbo.StationEvent WHERE StationId=${id(f.station.stationId)};`),'3');
 });

 await check('deployed charging reserves resources, stops from evidence and blocks swap/handover',async()=>{
  const f=await fixture(1),body={batteryId:f.issued[0].batteryId,slotId:f.slots[1].slotId},key=randomUUID();
  const charge=await admin('/api/charging-requests','POST',body,{'Idempotency-Key':key},202);
  assert.equal((await admin('/api/charging-requests','POST',body,{'Idempotency-Key':key},202)).commandId,charge.commandId);
  await f.c.api('/api/swaps','POST',swapBody(f),{'Idempotency-Key':randomUUID()},409);
  await admin('/api/handovers','POST',{vehicleId:f.vehicle.vehicleId,batteryIds:[f.issued[0].batteryId]},{'Idempotency-Key':randomUUID()},409);
  await poll(f,'START_CHARGING',body.slotId);await event(f,'CHARGING_STARTED',charge.commandId,body.slotId,body.batteryId);
  const sessionId=Number(sql(`SELECT ChargingSessionId FROM dbo.ChargingSession WHERE BatteryId=${id(body.batteryId)} AND EndedAt IS NULL;`));id(sessionId);
  assert.equal((await admin(`/api/charging-sessions/${sessionId}`)).status,'Charging');
  await event(f,'TELEMETRY_MEASURED',null,body.slotId,body.batteryId,{version:1,soc:96,soh:95,temperature:27});
  assert.ok((await admin(`/api/charging-sessions/${sessionId}/telemetry`)).totalCount>=1);
  const stop=await admin(`/api/charging-sessions/${sessionId}/stop`,'POST',{reason:'Stage 7 operator stop'},{},202);
  assert.equal((await admin(`/api/charging-sessions/${sessionId}`)).status,'Charging');
  await poll(f,'STOP_CHARGING',body.slotId);await event(f,'CHARGING_STOPPED',stop.commandId,body.slotId,body.batteryId);
  const final=await admin(`/api/charging-sessions/${sessionId}`);assert.equal(final.status,'Completed');assert.ok(final.endedAt);
  assert.equal(sql(`SELECT COUNT(*) FROM dbo.ResourceReservation WHERE OwnerType='CHARGING' AND OwnerId=${id(sessionId)} AND ReleasedAt IS NULL;`),'0');
  await heartbeat(f);const swap=await f.c.api('/api/swaps','POST',swapBody(f),{'Idempotency-Key':randomUUID()},202);
  await admin('/api/charging-requests','POST',body,{'Idempotency-Key':randomUUID()},409);
  await admin(`/api/batteries/${body.batteryId}/operational-status`,'PATCH',{status:'Maintenance',reason:'Reserved guard'},{},409);
  await f.c.api(`/api/swaps/${swap.swapSessionId}/cancel`,'POST');
 });

 await check('deployed invalid issue thresholds reject with no orphan session',async()=>{
  const f=await fixture(1),battery=id(f.issued[0].batteryId);
  for(const state of ['SOC=5,SOH=95,Temperature=25','SOC=95,SOH=5,Temperature=25','SOC=95,SOH=95,Temperature=80']){
   // Fault injection into initial physical telemetry, never a workflow outcome.
   sql(`UPDATE dbo.Battery SET ${state},LastTelemetryAt=SYSUTCDATETIME() WHERE BatteryId=${battery};`);
   await f.c.api('/api/swaps','POST',swapBody(f),{'Idempotency-Key':randomUUID()},409);
 }
  assert.equal(sql(`SELECT COUNT(*) FROM dbo.SwapSession WHERE VehicleId=${id(f.vehicle.vehicleId)};`),'0');
 });

 await check('deployed lock failure AFTER physical return preserves evidence and reservations',async()=>{
  const f=await fixture(1),swap=await f.c.api('/api/swaps','POST',swapBody(f),{'Idempotency-Key':randomUUID()},202),slot=f.slots[0].slotId,battery=f.returned[0].batteryId;
  const unlock=await poll(f,'UNLOCK_DOOR',slot);await event(f,'COMMAND_SUCCEEDED',unlock.commandId);
  await event(f,'DOOR_STATE',null,slot,null,{version:1,status:'OPEN'});await event(f,'LOCK_STATE',null,slot,null,{version:1,status:'UNLOCKED'});
  await event(f,'BATTERY_RETURNED',unlock.commandId,slot,battery);
  const lock=await poll(f,'LOCK_DOOR',slot);await event(f,'COMMAND_FAILED',lock.commandId);
  const current=await f.c.api(`/api/swaps/${swap.swapSessionId}`);assert.equal(current.endedAt,null);assert.ok(current.failureReason);assert.equal(current.items[0].status,'ReturnConfirmed');
  assert.equal(sql(`SELECT CurrentSlotId FROM dbo.Battery WHERE BatteryId=${id(battery)};`),String(slot));
  assert.ok(activeReservations(swap.swapSessionId)>0);
  assert.equal(sql(`SELECT COUNT(*) FROM dbo.StationCommand WHERE SwapItemId=${id(current.items[0].swapItemId)} AND SlotId=${id(f.slots[1].slotId)} AND CommandType='UNLOCK_DOOR';`),'0');
  const reconcile=await admin(`/api/operations/swaps/${swap.swapSessionId}/reconcile`,'POST',undefined,{},202);await poll(f,'REQUEST_SNAPSHOT',null);
  await f.stationApi(`/api/simulator/stations/${f.station.stationId}/snapshots`,'POST',{version:1,eventIdentifier:randomUUID(),occurredAt:new Date().toISOString(),commandId:reconcile.commandId,slots:[{slotId:slot,doorStatus:'OPEN',lockStatus:'UNLOCKED',batteryId:battery},{slotId:f.slots[1].slotId,doorStatus:'CLOSED',lockStatus:'LOCKED',batteryId:f.issued[0].batteryId}]},f.headers,202);
  await wait(1500);assert.equal((await f.c.api(`/api/swaps/${swap.swapSessionId}`)).endedAt,null);assert.ok(activeReservations(swap.swapSessionId)>0);
 });

 await check('deployed fault after successful unlock reconciles; repeated success does not regress command',async()=>{
  const f=await fixture(1),swap=await f.c.api('/api/swaps','POST',swapBody(f),{'Idempotency-Key':randomUUID()},202);
  const unlock=await poll(f,'UNLOCK_DOOR',f.slots[0].slotId);await event(f,'COMMAND_SUCCEEDED',unlock.commandId);
  await event(f,'FAULT',unlock.commandId,f.slots[0].slotId,null,{version:1,code:'DOOR_FAULT'});
  assert.ok((await f.c.api(`/api/swaps/${swap.swapSessionId}`)).failureReason);assert.ok(activeReservations(swap.swapSessionId)>0);
  const reconcile=await admin(`/api/operations/swaps/${swap.swapSessionId}/reconcile`,'POST',undefined,{},202);await poll(f,'REQUEST_SNAPSHOT',null);
  await f.stationApi(`/api/simulator/stations/${f.station.stationId}/snapshots`,'POST',{version:1,eventIdentifier:randomUUID(),occurredAt:new Date().toISOString(),commandId:reconcile.commandId,slots:[{slotId:f.slots[0].slotId,doorStatus:'CLOSED',lockStatus:'LOCKED',batteryId:null},{slotId:f.slots[1].slotId,doorStatus:'CLOSED',lockStatus:'LOCKED',batteryId:f.issued[0].batteryId}]},f.headers,202);
  await until(async()=>(await f.c.api(`/api/swaps/${swap.swapSessionId}`)).status==='Failed','fault snapshot finishes without movement');
  await event(f,'COMMAND_SUCCEEDED',reconcile.commandId);await event(f,'COMMAND_SUCCEEDED',reconcile.commandId);
  assert.equal(sql(`SELECT Status FROM dbo.StationCommand WHERE CommandId=${id(reconcile.commandId)};`),'SUCCEEDED');assert.equal(activeReservations(swap.swapSessionId),0);
 });

 await check('deployed API restart preserves accepted inbox, command identity and token',async()=>{
  const f=await fixture(1),key=randomUUID(),body=swapBody(f),swap=await f.c.api('/api/swaps','POST',body,{'Idempotency-Key':key},202);
  const command=await poll(f,'UNLOCK_DOOR',f.slots[0].slotId);
  const telemetry={version:1,eventIdentifier:randomUUID(),eventType:'TELEMETRY_MEASURED',occurredAt:new Date().toISOString(),slotId:f.slots[1].slotId,batteryId:f.issued[0].batteryId,payload:{version:1,soc:94,soh:95,temperature:26}};
  await send(f,telemetry);
  compose(['restart','api']);
  await until(async()=>{try{return(await fetch(base+'/api/health')).ok;}catch{return false;}},'API restart health',60000);
  assert.ok((await f.c.api('/api/auth/me')).userId);
  await processed(f,telemetry.eventIdentifier);await send(f,telemetry);
  assert.equal(sql(`SELECT COUNT(*) FROM dbo.BatteryTelemetry WHERE BatteryId=${id(f.issued[0].batteryId)};`),'1');
  assert.equal((await f.c.api('/api/swaps','POST',body,{'Idempotency-Key':key},202)).swapSessionId,swap.swapSessionId);
  // Expire only the command lease: prove redelivery uses the original command, not a new unlock.
  sql(`UPDATE dbo.CommandDelivery SET LeaseUntil=DATEADD(second,-1,SYSUTCDATETIME()) WHERE CommandId=${id(command.commandId)};`);
  assert.equal((await poll(f,'UNLOCK_DOOR',f.slots[0].slotId)).commandId,command.commandId);
  assert.ok(activeReservations(swap.swapSessionId)>0);
 });

 await check('deployed SMTP failure retries encrypted outbox across API restart',async()=>{
  let c;compose(['stop','mailpit']);
  try{
   c=await customer();
   await c.api('/api/auth/email-verification/send','POST');
   await until(()=>Number(sql(`SELECT COALESCE(MAX(Attempts),0) FROM dbo.AccountMail WHERE Recipient='${c.email}';`))>=1,'SMTP failed attempt persisted');
   assert.equal(sql(`SELECT COUNT(*) FROM dbo.AccountMail WHERE Recipient='${c.email}' AND SentAt IS NULL AND ProtectedBody<>'';`),'1');
   compose(['restart','api']);
   await until(async()=>{try{return(await fetch(base+'/api/health')).ok;}catch{return false;}},'API restart with key volume',60000);
  }finally{compose(['start','mailpit']);}
  // Container start does not imply the SMTP UI listener is ready. Retry only this read-only probe.
  await until(async()=>{try{return(await fetch('http://127.0.0.1:18025/api/v1/messages')).ok;}catch{return false;}},'Mailpit HTTP ready after restart',30000);
  const code=await until(async()=>{
   const list=await(await fetch('http://127.0.0.1:18025/api/v1/messages')).json();const item=list.messages?.find(m=>m.To.some(to=>to.Address.toLowerCase()===c.email.toLowerCase()));if(!item)return false;
   const message=await(await fetch(`http://127.0.0.1:18025/api/v1/message/${item.ID}`)).json();return message.Text.match(/\b\d{8}\b/)?.[0];
  },'SMTP retry decrypts persisted outbox',100000);
  await c.api('/api/auth/email-verification/confirm','POST',{code});
  assert.equal((await c.api('/api/auth/email-verification')).verified,true);
  assert.equal(sql(`SELECT COUNT(*) FROM dbo.AccountMail WHERE Recipient='${c.email}' AND SentAt IS NOT NULL AND ProtectedBody='';`),'1');
 });

 await check('deployed SQL outage returns sanitized 503 and recovers without data loss',async()=>{
  const c=await customer(),usersBefore=sql('SELECT COUNT(*) FROM dbo.Users;');
  compose(['stop','sqlserver']);
  try{
   assert.equal((await fetch(base+'/api/health')).status,200);
   const response=await fetch(base+'/api/auth/login',{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify({email:c.email,password:c.password}),signal:AbortSignal.timeout(180000)});
   const problem=await response.json();
   const exceptionType=problem.detail?.match(/^([\w.]*Exception)/)?.[1],sqlNumber=problem.detail?.match(/Error Number:\s*(-?\d+)/)?.[1];
   const firstLine=problem.detail?.split('\n')[0]?.replace(/Password=[^;\s]*/ig,'Password=[redacted]');
   assert.equal(response.status,503,`SQL outage response ${response.status}; exception type=${exceptionType}; SQL number=${sqlNumber}; ${firstLine}`);assert.equal(problem.title,'Database unavailable');
   assert.ok(!JSON.stringify(problem).includes('Password='));assert.ok(!JSON.stringify(problem).includes('SqlException'));
  }finally{compose(['up','-d','--wait','sqlserver']);}
  await until(async()=>{try{return Boolean((await c.api('/api/auth/me')).userId);}catch{return false;}},'API recovers SQL connection',30000);
  assert.equal(sql('SELECT COUNT(*) FROM dbo.Users;'),usersBefore);
 });
}
