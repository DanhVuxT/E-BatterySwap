import {execFileSync} from 'node:child_process';
import {mkdir,readFile,writeFile} from 'node:fs/promises';
import {randomUUID} from 'node:crypto';
const base='http://localhost:8080',root='.stage7/demo';
async function api(path,method='GET',body,token,extra={}){
 const r=await fetch(base+path,{method,headers:{'Content-Type':'application/json',...(token?{Authorization:`Bearer ${token}`} :{}),...extra},body:body===undefined?undefined:JSON.stringify(body),signal:AbortSignal.timeout(20000)});
 if(!r.ok)throw Error(`${method} ${path}: HTTP ${r.status}`);return(await r.json()).data;
}
const admin=(await api('/api/auth/login','POST',{email:'admin@demo.com',password:'12345678'})).accessToken;
await mkdir(root,{recursive:true});
let current;try{current=JSON.parse(await readFile(`${root}/current.json`,'utf8'));}catch(e){if(e.code!=='ENOENT')throw e;}
if(current&&!process.argv.includes('--new')){
 await api(`/api/stations/${current.stationId}`,'GET',undefined,admin);
 console.log(`Existing demo retained: ${current.directory}. Use --new only to create another independent fixture.`);
 process.exit(0);
}
const tag=randomUUID().slice(0,8),directory=`${root}/${tag}`;
await mkdir(directory,{recursive:true});
const customer=(await api('/api/auth/login','POST',{email:'user@demo.com',password:'12345678'})).accessToken;
const user=(await api('/api/auth/me','GET',undefined,customer));
let staff;
for(let page=1;;page++){
 const users=await api(`/api/users?page=${page}&pageSize=100`,'GET',undefined,admin);
 staff=users.items.find(u=>u.email.toLowerCase()==='staff@demo.com');
 if(staff||page*100>=users.totalCount)break;
}
if(!staff)staff=await api('/api/users/staff','POST',{email:'staff@demo.com',password:'12345678',fullName:'Nhân viên demo',phoneNumber:'0900000000'},admin);
const vehicles=[];
for(const count of [1,2])vehicles.push(await api('/api/vehicles','POST',{licensePlate:`DEMO-${tag}-${count}`,modelName:`Demo ${count} pin`,batteryCapacityCount:count},customer));
const station=await api('/api/stations','POST',{stationCode:`DEMO-${tag}`,stationName:`Trạm demo ${tag}`,address:'Môi trường thử local',qrIdentifier:`DEMO-QR-${tag}`,latitude:10.7769,longitude:106.7009},admin);
const slots=[],batteries=[];
for(let i=0;i<6;i++)slots.push(await api(`/api/stations/${station.stationId}/slots`,'POST',{slotNumber:i+1},admin));
for(let i=0;i<6;i++){
 const b=await api('/api/batteries','POST',{serialNumber:`DEMO-${tag}-${i+1}`},admin);
 await api(`/api/batteries/${b.batteryId}/operational-status`,'PATCH',{status:'Normal',reason:'Khởi tạo fixture demo riêng'},admin);batteries.push(b);
}
const id=x=>{if(!Number.isSafeInteger(x)||x<1)throw Error('Invalid fixture ID');return x;};
await writeFile(`${directory}/provisioning.json`,JSON.stringify({station,slots,batteries,vehicles},null,2));
function sql(query){execFileSync('docker',['compose','exec','-T','sqlserver','/bin/bash','-c','exec /opt/mssql-tools18/bin/sqlcmd -C -S localhost -U sa -P "$MSSQL_SA_PASSWORD" -d E_BatterySwap -b'],{input:'SET QUOTED_IDENTIFIER ON; '+query,stdio:['pipe','pipe','pipe']});}
sql(`UPDATE dbo.Slot SET DoorStatus='CLOSED',LockStatus='LOCKED' WHERE StationId=${id(station.stationId)};`);
for(const s of slots)await api(`/api/slots/${s.slotId}/operational-status`,'PATCH',{status:'Available',reason:'Fixture mới có cửa đóng khóa'},admin);
sql(batteries.map((b,i)=>`UPDATE dbo.Battery SET SOC=${i<3?20:95},SOH=95,Temperature=25,LastTelemetryAt=SYSUTCDATETIME()${i>=3?`,LocationType='SLOT',CurrentSlotId=${id(slots[i].slotId)}`:''} WHERE BatteryId=${id(b.batteryId)};`).join(''));
await api(`/api/stations/${station.stationId}/operational-status`,'PATCH',{status:'Active',reason:'Trạm demo riêng'},admin);
for(let i=0;i<2;i++)await api('/api/handovers','POST',{vehicleId:vehicles[i].vehicleId,batteryIds:(i===0?batteries.slice(0,1):batteries.slice(1,3)).map(b=>b.batteryId)},admin,{'Idempotency-Key':randomUUID()});
const output=execFileSync('docker',['compose','exec','-T','-e',`StationKey__StationId=${id(station.stationId)}`,'api','dotnet','EBatterySwap.API.dll','--rotate-station-key'],{encoding:'utf8',stdio:['pipe','pipe','pipe']});
const keyId=output.match(/Station key identifier: (.+)/)?.[1]?.trim(),secret=output.match(/Station secret \(shown once\): (.+)/)?.[1]?.trim();
if(!keyId||!secret)throw Error('Station credential creation failed. Existing fixture is retained; do not reset other stations.');
const headers={'X-Station-Key-Id':keyId,'X-Station-Secret':secret};
await api(`/api/simulator/stations/${station.stationId}/heartbeat`,'POST',{version:1,occurredAt:new Date().toISOString()},null,headers);
const config={stationId:station.stationId,stationCode:station.stationCode,stationName:station.stationName,slots:slots.map((s,i)=>({slotId:s.slotId,slotNumber:s.slotNumber,doorStatus:'Closed',lockStatus:'Locked',batteryId:i<3?null:batteries[i].batteryId})),batteries:batteries.map((b,i)=>({batteryId:b.batteryId,serialNumber:b.serialNumber,soc:i<3?20:95,soh:95,temperature:25}))};
await writeFile(`${directory}/station.json`,JSON.stringify(config,null,2));
await writeFile(`${directory}/credential.private.json`,JSON.stringify({keyId,secret}),{mode:0o600});
await writeFile(`${directory}/fixture.json`,JSON.stringify({station,vehicles,customerUserId:user.userId,staffUserId:staff.userId,createdAt:new Date().toISOString()},null,2));
await writeFile(`${root}/current.json`,JSON.stringify({stationId:station.stationId,directory}));
console.log(`Demo ready: ${directory}. CUSTOMER user@demo.com has vehicles for 1 and 2 batteries. Import station.json; read credential.private.json locally; never share it.`);
console.log('SQL writes only initialized newly created physical fixtures; workflow completion must use Simulator events.');
