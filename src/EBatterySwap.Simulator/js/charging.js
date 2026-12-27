import {batteryOf,checkBattery} from './state.js?v=stage5-3';

export function tickCharging(station,mode='demo',now=Date.now()){
  const changes=[];
  for(const slot of station.slots){
    if(!slot.charging)continue;
    const battery=batteryOf(station,slot);
    if(!battery||slot.fault||slot.door!=='Closed'||slot.lock!=='Locked'||checkBattery(battery,'return').length){
      slot.charging=false;
      changes.push({slot,battery,kind:'interrupted'});
      continue;
    }
    battery.soc=Math.min(100,battery.soc+0.5);
    battery.measuredAt=now;
    if(battery.soc>=100&&!slot.fullNotified){
      slot.fullNotified=true;
      if(mode==='demo')slot.charging=false;
      changes.push({slot,battery,kind:'full'});
    }
  }
  return changes;
}
