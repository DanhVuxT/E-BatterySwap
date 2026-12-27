export const commandTypes=new Set(['UNLOCK_DOOR','LOCK_DOOR','START_CHARGING','STOP_CHARGING','REQUEST_SNAPSHOT']);
export function commandDisposition(records,command){const existing=records.get(command.commandId);return !existing?'new':existing.completed?'completed':'pending'}

export function inspectCommand(command,station,now=Date.now()){
  if(!Number.isSafeInteger(command?.commandId)||command.commandId<1||command.stationId!==station.id)return {error:'Lệnh sai trạm hoặc thiếu CommandId.'};
  if(!commandTypes.has(command.commandType))return {error:'Loại lệnh không hỗ trợ.'};
  if(!Number.isFinite(Date.parse(command.deadlineAt))||Date.parse(command.deadlineAt)<=now)return {error:'Lệnh đã hết hạn.'};
  const slot=command.commandType==='REQUEST_SNAPSHOT'?null:station.slots.find(x=>x.id===command.slotId);
  if(command.commandType!=='REQUEST_SNAPSHOT'&&!slot)return {error:'Lệnh tham chiếu ô không có trong cấu hình.'};
  let payload;
  try{payload=command.payload?JSON.parse(command.payload):{}}catch{return {error:'Payload lệnh không hợp lệ.'}}
  if(!payload||typeof payload!=='object'||Array.isArray(payload)||payload.version!==1)return {error:'Phiên bản payload lệnh không hợp lệ.'};
  if(['UNLOCK_DOOR','LOCK_DOOR'].includes(command.commandType)&&!['RETURN','ISSUE'].includes(payload.step))return {error:'Bước nhận/cấp pin không hợp lệ.'};
  if(['START_CHARGING','STOP_CHARGING'].includes(command.commandType)&&slot.chargingFence>=command.commandId)return {error:'Lệnh sạc đã bị thu hồi bởi đối soát.'};
  if(['START_CHARGING','STOP_CHARGING'].includes(command.commandType)&&payload.batteryId!=null&&payload.batteryId!==slot.batteryId)return {error:'Pin trong lệnh không khớp ô.'};
  return {slot,payload};
}

// A reconciliation snapshot retires earlier charging commands for its slot.
export function fenceChargingCommands(station,records,command){
 const payload=JSON.parse(command.payload||'{}');if(payload.chargingCommandId==null)return;
 const slot=station.slots.find(x=>x.id===command.slotId);
 if(!slot||!Number.isSafeInteger(payload.chargingCommandId)||payload.chargingCommandId>=command.commandId)throw Error('Đối soát sạc thiếu tham chiếu hợp lệ.');
 slot.chargingFence=Math.max(slot.chargingFence||0,command.commandId);
 for(const c of records.values())if(c.slotId===slot.id&&c.commandId<command.commandId&&['START_CHARGING','STOP_CHARGING'].includes(c.commandType))c.completed=true;
}
