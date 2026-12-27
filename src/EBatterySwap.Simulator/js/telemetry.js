import {batteryOf} from './state.js?v=stage5-3';

// A simulated sensor reads occupied slots, even when charging is stopped.
// Sampling is independent of network delivery; queued events keep their original time.
export function sampleStationTelemetry(station,now=Date.now()){
  const occurredAt=new Date(now).toISOString();
  const samples=[];
  for(const slot of station.slots){
    const battery=batteryOf(station,slot);
    if(!battery)continue;
    battery.measuredAt=now;
    samples.push({
      slotId:slot.id,batteryId:battery.id,
      payload:{version:1,soc:battery.soc,soh:battery.soh,temperature:battery.temperature},
      occurredAt
    });
  }
  return samples;
}
