import test from 'node:test';
import assert from 'node:assert/strict';
import {demoStation,checkBattery,policy} from '../js/state.js';
import {sampleStationTelemetry} from '../js/telemetry.js';
import {encodeCheckpoint,restoreCheckpoint} from '../js/checkpoint.js';
import {EventQueue,makeEvent} from '../js/events.js';

test('idle batteries receive real sample times without changing readings or physical state',()=>{
 const station=demoStation(),now=Date.now(),battery=station.batteries[0];
 battery.soc=95;battery.measuredAt=now-policy.maxTelemetryAgeMs-1;
 const before=structuredClone(station);
 assert.ok(checkBattery(battery,'issue',now).includes('Thông số pin đã cũ'));
 const events=sampleStationTelemetry(station,now);
 assert.deepEqual(checkBattery(battery,'issue',now),[]);
 assert.deepEqual(station.slots,before.slots);
 assert.deepEqual(events[0].payload,{version:1,soc:95,soh:battery.soh,temperature:battery.temperature});
 assert.equal(Date.parse(events[0].occurredAt),battery.measuredAt);
 // Batteries outside the cabinet cannot be measured by its sensors.
 assert.equal(station.batteries[11].measuredAt,before.batteries[11].measuredAt);
 assert.equal(events.length,8);
 assert.ok(checkBattery(battery,'issue',now+policy.maxTelemetryAgeMs+1).includes('Thông số pin đã cũ'));
});

test('new samples do not bypass low SOC/SOH, temperature, status or invalid-reading guards',()=>{
 for(const change of [{soc:20},{soh:20},{temperature:55},{status:'Fault'},{soc:NaN}]){
  const station=demoStation();Object.assign(station.batteries[0],change);
  sampleStationTelemetry(station);
  assert.ok(checkBattery(station.batteries[0],'issue').length);
 }
});

test('checkpoint recovery and resampling never rewrite pending event identity, values or time',async()=>{
 const config=demoStation(),now=Date.now();config.batteries[0].soc=95;
 const events=sampleStationTelemetry(config,now-130000).map(sample=>({...makeEvent('TELEMETRY_MEASURED',sample),occurredAt:sample.occurredAt}));
 const command={commandId:7,stationId:1,slotId:1,commandType:'UNLOCK_DOOR',step:'ISSUE',completed:false};
 const raw=encodeCheckpoint(config,new Map([[7,command]]),events);
 const restored=restoreCheckpoint(config,raw),oldEvent=structuredClone(restored.events[0]);
 assert.ok(checkBattery(restored.station.batteries[0],'issue',now).length);
 const queue=new EventQueue({events:async event=>({data:[{status:202}]})},()=>{});
 queue.items=restored.events;
 sampleStationTelemetry(restored.station,now);
 assert.deepEqual(checkBattery(restored.station.batteries[0],'issue',now),[]);
 assert.deepEqual(queue.items[0],oldEvent);
 assert.deepEqual(restored.station.slots,config.slots);
 assert.equal(restored.commands.get(7).completed,false);
 await queue.flush();
 assert.equal(queue.items.length,0);
});
