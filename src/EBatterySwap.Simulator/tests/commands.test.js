import test from 'node:test';
import assert from 'node:assert/strict';
import {demoStation} from '../js/state.js';
import {inspectCommand,commandDisposition,fenceChargingCommands} from '../js/commands.js';

test('lệnh sai trạm, hết hạn, sai ô hoặc sai pin bị từ chối',()=>{
  const station=demoStation();
  const command={commandId:1,stationId:station.id,slotId:1,commandType:'START_CHARGING',payload:JSON.stringify({version:1,batteryId:1}),deadlineAt:new Date(Date.now()+60000).toISOString()};
  assert.equal(inspectCommand(command,station).slot.id,1);
  assert.match(inspectCommand({...command,stationId:2},station).error,/sai trạm/);
  assert.match(inspectCommand({...command,deadlineAt:new Date(0).toISOString()},station).error,/hết hạn/);
  assert.match(inspectCommand({...command,slotId:999},station).error,/không có/);
  assert.match(inspectCommand({...command,payload:JSON.stringify({version:1,batteryId:2})},station).error,/không khớp/);
});
test('CommandId giao lại giữ trạng thái xử lý, không trở thành lệnh mới',()=>{const records=new Map(),command={commandId:15};assert.equal(commandDisposition(records,command),'new');records.set(15,{completed:false});assert.equal(commandDisposition(records,command),'pending');records.get(15).completed=true;assert.equal(commandDisposition(records,command),'completed')});

test('snapshot đối soát thu hồi lệnh sạc cũ, giữ lệnh mới và không tự giả dừng sạc',()=>{
 const station=demoStation();station.slots[0].charging=true;
 const old={commandId:7,slotId:1,commandType:'START_CHARGING',completed:false},records=new Map([[7,old]]);
 fenceChargingCommands(station,records,{commandId:10,slotId:1,payload:JSON.stringify({version:1,chargingCommandId:7})});
 assert.equal(old.completed,true);assert.equal(station.slots[0].charging,true);
 const command={...old,stationId:station.id,payload:JSON.stringify({version:1,batteryId:1}),deadlineAt:new Date(Date.now()+60000).toISOString()};
 assert.match(inspectCommand(command,station).error,/thu hồi/);
 assert.equal(inspectCommand({...command,commandId:11},station).error,undefined);
 fenceChargingCommands(station,records,{commandId:9,slotId:1,payload:JSON.stringify({version:1,chargingCommandId:7})});
 assert.equal(station.slots[0].chargingFence,10);
});
