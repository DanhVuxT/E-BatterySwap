import {parseStationConfig} from './state.js';

export const checkpointKey=id=>`ebs.simulator.checkpoint.v1.${id}`;
const identity=station=>JSON.stringify({id:station.id,slots:station.slots.map(s=>[s.id,s.number]).sort((a,b)=>a[0]-b[0]),batteries:station.batteries.map(b=>[b.id,b.serial]).sort((a,b)=>a[0]-b[0])});

export function encodeCheckpoint(station,commands,events){
 return JSON.stringify({version:1,savedAt:new Date().toISOString(),station,commands:[...commands.values()].map(c=>({commandId:c.commandId,stationId:c.stationId,slotId:c.slotId,commandType:c.commandType,payload:c.payload,deadlineAt:c.deadlineAt,step:c.step,completed:c.completed})),events});
}

export function restoreCheckpoint(config,raw){
 const state=JSON.parse(raw);
 if(state.version!==1||!state.station||!Array.isArray(state.commands)||!Array.isArray(state.events)||state.events.length>100)throw Error('Bản lưu Simulator không hợp lệ; cần đối soát, không tự nạp lại Demo.');
 const st=state.station;
 // Validate physical identity/occupancy using the same rules as an imported configuration.
 const checked=parseStationConfig({stationId:st.id,stationCode:st.code,stationName:st.name,slots:st.slots.map(s=>({slotId:s.id,slotNumber:s.number,doorStatus:s.door,lockStatus:s.lock,batteryId:s.batteryId})),batteries:st.batteries.map(b=>({batteryId:b.id,serialNumber:b.serial,soc:b.soc,soh:b.soh,temperature:b.temperature,status:b.status}))});
 if(identity(config)!==identity(checked))throw Error('Bản lưu khác cấu hình trạm/pin/ô; cần đối chiếu trước khi tiếp tục.');
 const ids=new Set(st.slots.map(s=>s.id)),commandIds=new Set(),eventIds=new Set();
 for(const s of st.slots)if(typeof s.charging!=='boolean'||(s.chargingFence!=null&&(!Number.isSafeInteger(s.chargingFence)||s.chargingFence<1)))throw Error('Trạng thái sạc lưu không hợp lệ.');
 for(const c of state.commands){
  if(!Number.isSafeInteger(c.commandId)||c.commandId<1||commandIds.has(c.commandId)||c.stationId!==st.id||
     (c.slotId!=null&&!ids.has(c.slotId))||typeof c.completed!=='boolean'||!['UNLOCK_DOOR','LOCK_DOOR','START_CHARGING','STOP_CHARGING','REQUEST_SNAPSHOT'].includes(c.commandType))throw Error('Lệnh lưu không hợp lệ.');
  commandIds.add(c.commandId);
 }
 for(const e of state.events){if(e.version!==1||typeof e.eventIdentifier!=='string'||!e.eventIdentifier||eventIds.has(e.eventIdentifier)||!Number.isFinite(Date.parse(e.occurredAt))||(e.slotId!=null&&!ids.has(e.slotId)))throw Error('Event lưu không hợp lệ.');eventIds.add(e.eventIdentifier);}
 return {station:st,commands:new Map(state.commands.map(c=>[c.commandId,c])),events:state.events,savedAt:state.savedAt};
}
