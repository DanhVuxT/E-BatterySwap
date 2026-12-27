import {test,expect} from '@playwright/test';
import {readFile} from 'node:fs/promises';
import {parseStationConfig} from '../../../src/EBatterySwap.Simulator/js/state.js';
import {makeSnapshot} from '../../../src/EBatterySwap.Simulator/js/events.js';
import {fenceChargingCommands} from '../../../src/EBatterySwap.Simulator/js/commands.js';

const web='http://127.0.0.1:18173',api='http://127.0.0.1:18180';

test('CN-01 Web reconciles a delivered but unexecuted charging start only after fenced station evidence',async({page,request})=>{
 const fixtures=JSON.parse(await readFile(`.stage7/${process.env.STAGE7_RUN_ID}/browser-fixture.json`,'utf8'));
 const f=fixtures.find(x=>x.scenario==='charge-reconcile');
 const station=parseStationConfig(f.config);
 const device=api+'/api/simulator/stations/'+station.id;
 const email=process.env.BootstrapAdmin__Email,password=process.env.BootstrapAdmin__Password;
 const login=await request.post(api+'/api/auth/login',{data:{email,password}});
 expect(login.status()).toBe(200);
 const headers={Authorization:'Bearer '+(await login.json()).data.accessToken};
 const post=(path,data)=>request.post(api+path,{headers:{...headers,'Idempotency-Key':crypto.randomUUID()},data});
 async function commandStatus(id){
  const response=await request.get(api+'/api/commands/'+id,{headers});
  expect(response.status()).toBe(200);
  return (await response.json()).data.status;
 }
 async function poll(){
  const commands=await request.get(device+'/commands',{headers:f.headers});
  expect(commands.status()).toBe(200);
  return (await commands.json()).data;
 }

 const heartbeat=await request.post(device+'/heartbeat',{headers:f.headers,data:{version:1,occurredAt:new Date().toISOString()}});
 expect(heartbeat.status()).toBe(200);
 const slotId=f.slots[1].slotId,batteryId=f.issued[0].batteryId;
 const measured=await post('/api/operations/batteries/'+batteryId+'/telemetry',{
  soc:60,soh:95,temperature:25,measuredAt:new Date().toISOString()
 });
 expect(measured.status()).toBe(201);
 const start=await post('/api/charging-requests',{slotId,batteryId});
 expect(start.status()).toBe(202);
 const {commandId}= (await start.json()).data;
 // Delivered but never executed. The station must retire the start before confirming it is idle.
 const source=(await poll()).find(c=>c.commandId===commandId);
 expect(source).toMatchObject({commandType:'START_CHARGING',slotId});

 await page.goto(web+'/login');
 await page.getByLabel('Email',{exact:true}).fill(email);
 await page.getByLabel('Mật khẩu',{exact:true}).fill(password);
 await page.getByRole('button',{name:'Đăng nhập',exact:true}).click();
 await expect(page.locator('nav')).toBeVisible();
 await page.goto(web+'/commands');
 const row=page.locator('tbody tr').filter({has:page.locator('td:first-child').filter({hasText:new RegExp('^'+commandId+'$')})});
 await row.getByRole('button',{name:'Đối soát sạc',exact:true}).click();
 const dialog=page.getByRole('dialog');
 await dialog.getByRole('button',{name:'Xác nhận',exact:true}).click();
 await expect(dialog).toBeHidden();

 const snapshot=(await poll()).find(c=>c.commandType==='REQUEST_SNAPSHOT'&&JSON.parse(c.payload).chargingCommandId===commandId);
 expect(snapshot).toMatchObject({slotId});
 expect(await commandStatus(commandId)).toBe('Sent');
 const records=new Map([[commandId,source]]);
 fenceChargingCommands(station,records,snapshot);
 expect(source.completed).toBe(true);
 // Use the Simulator wire format. Configuration-only fields such as slotNumber are invalid here.
 const data=makeSnapshot(station,snapshot.commandId);
 expect(data.slots.find(s=>s.slotId===slotId)).toMatchObject({charging:false,chargingFence:snapshot.commandId});
 const receipt=await request.post(device+'/snapshots',{headers:f.headers,data});
 expect(receipt.status()).toBe(202);
 await expect.poll(()=>commandStatus(snapshot.commandId)).toBe('Succeeded');
 expect(await commandStatus(commandId)).toBe('Cancelled');
});
