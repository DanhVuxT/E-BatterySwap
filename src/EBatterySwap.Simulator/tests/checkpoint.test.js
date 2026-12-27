import {test} from 'node:test';
import assert from 'node:assert/strict';
import {demoStation} from '../js/state.js';
import {makeEvent} from '../js/events.js';
import {encodeCheckpoint,restoreCheckpoint} from '../js/checkpoint.js';

test('checkpoint restores physical state, command identity/fence and unsent events without credentials',()=>{
 const config=demoStation(),station=structuredClone(config);station.slots[0].door='Open';station.slots[0].lock='Unlocked';station.slots[0].chargingFence=10;
 const command={commandId:11,stationId:station.id,slotId:1,commandType:'LOCK_DOOR',completed:false,secret:'must-not-persist',keyId:'must-not-persist'};
 const event=makeEvent('DOOR_STATE',{slotId:1,payload:{version:1,status:'OPEN'}});
 const raw=encodeCheckpoint(station,new Map([[11,command]]),[event]);assert.ok(!raw.includes('must-not-persist'));
 const restored=restoreCheckpoint(config,raw);assert.equal(restored.station.slots[0].door,'Open');assert.equal(restored.station.slots[0].chargingFence,10);
 assert.equal(restored.commands.get(11).completed,false);assert.equal(restored.events[0].eventIdentifier,event.eventIdentifier);
});
test('checkpoint rejects wrong inventory, duplicate event and invalid physical state',()=>{
 const station=demoStation(),raw=encodeCheckpoint(station,new Map(),[]),wrong=demoStation();wrong.batteries[0].serial='different';
 assert.throws(()=>restoreCheckpoint(wrong,raw),/khác cấu hình/);
 const data=JSON.parse(raw),event=makeEvent('HEARTBEAT');data.events=[event,event];assert.throws(()=>restoreCheckpoint(station,JSON.stringify(data)),/Event/);
 data.events=[];data.station.slots[1].batteryId=1;assert.throws(()=>restoreCheckpoint(station,JSON.stringify(data)),/trùng/);
 assert.throws(()=>restoreCheckpoint(station,'broken'));
});
