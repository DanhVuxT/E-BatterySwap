import assert from 'node:assert/strict';
import {randomUUID,createHmac} from 'node:crypto';
import {readFile} from 'node:fs/promises';
import {spawn} from 'node:child_process';

export async function advancedCases({check,fixture,customer,admin,publicApi,sql,id,until,poll,swapBody,compose,base}){
 await check('advanced locked user and expired token fail closed',async()=>{
  const c=await customer(),me=await c.api('/api/auth/me');
  const [header,payload]=c.token.split('.'),claims=JSON.parse(Buffer.from(payload,'base64url').toString('utf8'));
  assert.equal(JSON.parse(Buffer.from(header,'base64url').toString('utf8')).alg,'HS256');
  claims.exp=Math.floor(Date.now()/1000)-60;claims.nbf=Math.floor(Date.now()/1000)-120;
  const expiredPayload=Buffer.from(JSON.stringify(claims)).toString('base64url'),unsigned=`${header}.${expiredPayload}`;
  const expired=`${unsigned}.${createHmac('sha256',process.env.STAGE7_JWT_KEY).update(unsigned).digest('base64url')}`;
  await publicApi('/api/auth/me','GET',undefined,{Authorization:`Bearer ${expired}`},401);
  await admin(`/api/users/${me.userId}/status`,'PATCH',{status:'Locked'});
  await c.api('/api/auth/me','GET',undefined,{},401);
  await publicApi('/api/auth/login','POST',{email:c.email,password:c.password},{},401);
  await admin(`/api/users/${me.userId}/status`,'PATCH',{status:'Active'});
  assert.ok((await publicApi('/api/auth/login','POST',{email:c.email,password:c.password})).accessToken);
 });

 await check('advanced inactive vehicle, missing assignment, empty slot shortage and fault battery reject cleanly',async()=>{
  const f=await fixture(1),path=`/api/operations/vehicles/${f.vehicle.vehicleId}/status`;
  await admin(path,'PATCH',{status:'Inactive'});await f.c.api('/api/swaps','POST',swapBody(f),{'Idempotency-Key':randomUUID()},409);await admin(path,'PATCH',{status:'Active'});
  await admin(`/api/slots/${f.slots[0].slotId}/operational-status`,'PATCH',{status:'Disabled',reason:'No return slot'});await f.c.api('/api/swaps','POST',swapBody(f),{'Idempotency-Key':randomUUID()},409);await admin(`/api/slots/${f.slots[0].slotId}/operational-status`,'PATCH',{status:'Available',reason:'Restore slot'});
  await admin(`/api/batteries/${f.issued[0].batteryId}/operational-status`,'PATCH',{status:'Fault',reason:'Fault candidate'});await f.c.api('/api/swaps','POST',swapBody(f),{'Idempotency-Key':randomUUID()},409);
  const empty=await f.c.api('/api/vehicles','POST',{licensePlate:`EMPTY-${randomUUID().slice(0,8)}`,modelName:'No handover',batteryCapacityCount:1},{},201);
  await f.c.api('/api/swaps','POST',{...swapBody(f),vehicleId:empty.vehicleId},{'Idempotency-Key':randomUUID()},409);
  assert.equal(sql(`SELECT COUNT(*) FROM dbo.SwapSession WHERE VehicleId IN (${id(f.vehicle.vehicleId)},${id(empty.vehicleId)});`),'0');
 });

 await check('advanced two customers competing for one station have one reservation owner',async()=>{
  const a=await fixture(1),b=await fixture(1);
  const attempts=await Promise.all([a,b].map(f=>fetch(base+'/api/swaps',{method:'POST',headers:{Authorization:`Bearer ${f.c.token}`,'Content-Type':'application/json','Idempotency-Key':randomUUID()},body:JSON.stringify({...swapBody(f),stationId:a.station.stationId})})));
  assert.deepEqual(attempts.map(r=>r.status).sort(),[202,409]);const winnerIndex=attempts.findIndex(r=>r.status===202),winner=[a,b][winnerIndex],s=(await attempts[winnerIndex].json()).data;
  assert.equal(sql(`SELECT COUNT(DISTINCT OwnerId) FROM dbo.ResourceReservation WHERE OwnerType='SWAP' AND ReleasedAt IS NULL AND StationId=${id(a.station.stationId)};`),'1');
  await winner.c.api(`/api/swaps/${s.swapSessionId}/cancel`,'POST');
 });

 await check('advanced cancel racing command delivery never cancels a delivered operation',async()=>{
  const f=await fixture(1),s=await f.c.api('/api/swaps','POST',swapBody(f),{'Idempotency-Key':randomUUID()},202);
  const [cancel,delivery]=await Promise.all([
   fetch(`${base}/api/swaps/${s.swapSessionId}/cancel`,{method:'POST',headers:{Authorization:`Bearer ${f.c.token}`}}),
   f.stationApi(`/api/simulator/stations/${f.station.stationId}/commands`,'GET',undefined,f.headers)
  ]);
  const current=await f.c.api(`/api/swaps/${s.swapSessionId}`);
  if(cancel.status===200){assert.equal(current.status,'Cancelled');assert.equal(delivery.length,0);assert.equal(sql(`SELECT COUNT(*) FROM dbo.ResourceReservation WHERE OwnerType='SWAP' AND OwnerId=${id(s.swapSessionId)} AND ReleasedAt IS NULL;`),'0');}
  else {assert.equal(cancel.status,409);assert.equal(current.endedAt,null);assert.equal(delivery.filter(c=>c.commandType==='UNLOCK_DOOR').length,1);}
 });

 await check('advanced upgrade 001 to 002 preserves legacy populated history and replays safely',async()=>{
  const database=`S7_Legacy_${randomUUID().replaceAll('-','').slice(0,12)}`;assert.match(database,/^S7_Legacy_[a-f0-9]{12}$/);
  sql(`CREATE DATABASE [${database}];`);
  const schema=await readFile('docs/database/schema.sql','utf8'),seed=(await readFile('docs/database/seed-data.sql','utf8')).replace(/^USE E_BatterySwap;\r?$/m,`USE [${database}];`);
  const upgrade1=await readFile('docs/database/upgrades/001-stage4-foundation.sql','utf8'),upgrade2=await readFile('docs/database/upgrades/002-stage6-account-security.sql','utf8');
  sql(`USE [${database}];\nGO\n${schema}`);sql(seed);sql(`USE [${database}];\nGO\n${upgrade1}`);
  const counts=`SELECT CONCAT((SELECT COUNT(*) FROM [${database}].dbo.Users),':',(SELECT COUNT(*) FROM [${database}].dbo.BatteryAssignment),':',(SELECT COUNT(*) FROM [${database}].dbo.SwapSession));`;
  const before=sql(counts);assert.ok(Number(before.split(':')[0])>0);
  sql(`USE [${database}];\nGO\n${upgrade2}`);sql(`USE [${database}];\nGO\n${upgrade2}`);assert.equal(sql(counts),before);
  assert.equal(sql(`SELECT COUNT(*) FROM [${database}].dbo.SchemaVersion WHERE VersionNumber=2;`),'1');
 });

 await check('advanced hard API crash during inbox transaction rolls back then processes once',async()=>{
  const f=await fixture(1),battery=id(f.issued[0].batteryId);
  const input={version:1,eventIdentifier:randomUUID(),eventType:'TELEMETRY_MEASURED',occurredAt:new Date().toISOString(),slotId:f.slots[1].slotId,batteryId:battery,payload:{version:1,soc:93,soh:95,temperature:26}};
  // Hold the telemetry table from a separate connection, then observe the real
  // worker's open transaction blocked on that lock before killing its API process.
  // A trigger cannot be used here: EF's OUTPUT statements reject enabled triggers.
  const lockTag=`S7_Lock_${randomUUID().replaceAll('-','').slice(0,12)}`;
  const holder=spawn('docker',['compose','-p',process.env.STAGE7_PROJECT,'-f','docker-compose.stage7.yml','exec','-T','sqlserver','/bin/bash','-c',`exec /opt/mssql-tools18/bin/sqlcmd -C -S localhost -U sa -P "$MSSQL_SA_PASSWORD" -d E_BatterySwap -H ${lockTag} -b -r 1 -h -1 -W`],{stdio:['pipe','pipe','pipe']});
  let lockSpid=null,writerSpid=null,holderOutput='',holderError=null,killed=false;
  const observe=chunk=>{holderOutput+=chunk.toString();};
  holder.stdout.on('data',observe);holder.stderr.on('data',observe);holder.on('error',error=>{holderError=error;});
  const holderDone=new Promise(resolve=>holder.on('close',resolve));
  holder.stdin.on('error',error=>{holderError=error;});
  holder.stdin.end("SET NOCOUNT ON; BEGIN TRANSACTION; SELECT COUNT(*) FROM dbo.BatteryTelemetry WITH(TABLOCKX,HOLDLOCK); WAITFOR DELAY '00:01:00'; ROLLBACK;\nGO\n");
  try{
   lockSpid=await until(()=>{if(holderError)throw holderError;if(holder.exitCode!==null)throw Error(`SQL lock helper exited: ${holderOutput.slice(0,500)}`);const value=Number(sql(`SELECT COALESCE(MAX(s.session_id),0) FROM sys.dm_exec_sessions s JOIN sys.dm_tran_locks l ON l.request_session_id=s.session_id WHERE s.host_name='${lockTag}' AND l.resource_database_id=DB_ID('E_BatterySwap') AND l.resource_type='OBJECT' AND l.resource_associated_entity_id=OBJECT_ID('dbo.BatteryTelemetry') AND l.request_mode='X' AND l.request_status='GRANT';`));return value>0?value:false;},'SQL fault-injection lock acquired',15000);
   await f.stationApi(`/api/simulator/stations/${f.station.stationId}/events`,'POST',input,f.headers,202);
   writerSpid=await until(()=>{const value=Number(sql(`SELECT COALESCE(MAX(r.session_id),0) FROM sys.dm_exec_requests r WHERE r.database_id=DB_ID('E_BatterySwap') AND r.blocking_session_id=${id(lockSpid)} AND r.open_transaction_count>0;`));return value>0?value:false;},'worker transaction is blocked before commit',15000);
   assert.notEqual(writerSpid,lockSpid);
   compose(['kill','-s','SIGKILL','api']);killed=true;
  }finally{
   if(lockSpid)sql(`KILL ${id(lockSpid)};`);
   await holderDone;
   if(killed){assert.equal(sql(`SELECT COUNT(*) FROM dbo.BatteryTelemetry WHERE BatteryId=${battery};`),'0');assert.equal(sql(`SELECT ProcessingStatus FROM dbo.StationEvent WHERE StationId=${id(f.station.stationId)} AND EventIdentifier='${input.eventIdentifier}';`),'PENDING');}
   compose(['start','api']);
  }
  await until(async()=>{try{return(await fetch(base+'/api/health')).ok;}catch{return false;}},'API starts after hard crash',60000);
  await until(()=>sql(`SELECT ProcessingStatus FROM dbo.StationEvent WHERE StationId=${id(f.station.stationId)} AND EventIdentifier='${input.eventIdentifier}';`)==='PROCESSED','durable inbox reprocessed after rollback',30000);
  assert.equal(sql(`SELECT COUNT(*) FROM dbo.BatteryTelemetry WHERE BatteryId=${battery};`),'1');assert.equal(Number(sql(`SELECT SOC FROM dbo.Battery WHERE BatteryId=${battery};`)),93);
  const replay=await f.stationApi(`/api/simulator/stations/${f.station.stationId}/events`,'POST',input,f.headers,202);assert.equal(replay[0].replayed,true);assert.equal(replay[0].status,200);
 });
}
