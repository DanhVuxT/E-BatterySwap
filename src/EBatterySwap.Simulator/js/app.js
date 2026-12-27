import {checkpointKey,encodeCheckpoint,restoreCheckpoint} from './checkpoint.js?v=acceptance-1';
import {demoStation,parseStationConfig,batteryOf,checkBattery,checkTransferCandidate,changeDoor,changeLock,moveBattery} from './state.js?v=stage5-3';
import {sampleStationTelemetry} from './telemetry.js?v=telemetry-1';
import {tickCharging} from './charging.js?v=stage5-3';
import {inspectCommand,commandDisposition,fenceChargingCommands} from './commands.js?v=stage5-3';
import {StationApi} from './api.js?v=stage5-3';import {makeEvent,makeSnapshot,EventQueue} from './events.js?v=stage5-3';import {renderView,flash} from './view.js?v=stage5-3';
const $=id=>document.getElementById(id);const app={mode:'demo',station:demoStation(),selected:0,running:false,offline:false,api:null,queue:null,commands:new Map(),recognized:null,checked:null,pollTimer:null,heartbeatTimer:null,chargeTimer:null,polling:false,lastTelemetryAt:0};
function saveCheckpoint(){if(app.mode!=='backend'||!app.checkpointReady)return;try{localStorage.setItem(checkpointKey(app.station.id),encodeCheckpoint(app.station,app.commands,app.queue?.items||[]));app.checkpointError=null;}catch(error){app.offline=true;app.checkpointError='Không lưu được trạng thái Simulator. Dừng thao tác và đối soát trước khi tiếp tục.';const el=$('apiStatus');el.hidden=false;el.textContent=app.checkpointError;}}
function log(message){saveCheckpoint();if(message.startsWith('Chờ gửi:')||message.includes('API đã nhận')||message.startsWith('Gửi ')||message.startsWith('Event bị từ chối')){const status=$('apiStatus');status.hidden=false;status.textContent=message}const li=document.createElement('li'),time=document.createElement('time');time.textContent=new Date().toLocaleTimeString('vi-VN');li.append(time,document.createTextNode(message));$('log').prepend(li);while($('log').children.length>200)$('log').lastElementChild.remove()}
function message(text,error=false){$('checkResult').textContent=text;$('checkResult').classList.toggle('error',error);if(error)log(text)}
const slot=()=>app.station.slots[app.selected],battery=()=>batteryOf(app.station,slot());
function render(){saveCheckpoint();renderView(app,id=>{app.selected=app.station.slots.findIndex(s=>s.id===id);app.recognized=null;app.checked=null;const b=battery();$('serial').value=b?.serial||'';message(`Đã chọn ô ${slot().number}`);render()})}
function event(type,payload={}){if(app.mode!=='backend')return;if(!app.running)throw Error('Trạm chưa chạy.');app.queue.add(makeEvent(type,payload));render();if(!app.offline)app.queue.flush().catch(e=>{message(`Gửi event lỗi: ${e.message}`,true);if([401,403].includes(e.status))stop()})}
function queueCurrentTelemetry(samples=sampleStationTelemetry(app.station)){for(const sample of samples)app.queue.add({...makeEvent('TELEMETRY_MEASURED',sample),occurredAt:sample.occurredAt});return app.queue.flush()}
let activeAction=null;document.addEventListener('click',e=>{activeAction=e.target.closest('button')?.id||null},true);function act(fn){const id=slot()?.id;try{fn();render();const effect={identifyBtn:'scan',unlockBtn:'lock-bounce',lockBtn:'lock-bounce',openBtn:'door-shift',closeBtn:'door-shift',returnBtn:'battery-move',issueBtn:'battery-move'}[activeAction];if(effect)flash(id,effect)}catch(e){message(e.message,true);render();flash(id,'shake')}}
function showCheck(b,errors){const box=$('checkDetails');box.replaceChildren();const checks=[['SOC',b?.soc!=null&&b.soc>=0&&b.soc<=100],['SOH',b?.soh!=null&&b.soh>=0&&b.soh<=100],['Nhiệt độ',b?.temperature>=0&&b?.temperature<=45]];checks.forEach(([label,ok],i)=>setTimeout(()=>{const item=document.createElement('span');item.textContent=`${ok?'✓':'✗'} ${label}`;item.className=ok?'':'bad';box.append(item)},i*300));}function requireRunning(){if(app.checkpointError)throw Error(app.checkpointError);if(!app.running)throw Error('Nhấn Bắt đầu trước khi thao tác.');if(app.offline)throw Error('Trạm đang mất kết nối.')}
function currentCommand(type){const s=slot();const c=app.commands.get(s.commandId);if(app.mode==='backend'&&(!c||c.commandType!==type))throw Error(`Ô chưa nhận lệnh ${type} từ backend.`);return c}
function publishState(type,status,commandId=slot().commandId){event(type,{slotId:slot().id,commandId,payload:{version:1,status}})}
$('identifyBtn').onclick=()=>act(()=>{requireRunning();if(slot().fault==='scan')throw Error('Cảm biến nhận diện đang lỗi.');const serial=$('serial').value.trim();const found=app.station.batteries.find(b=>b.serial===serial);if(!found)throw Error('Không tìm thấy serial trong cấu hình trạm.');app.recognized=found;app.checked=null;slot().completedCycle=false;message(`Đã nhận diện pin ${serial}`);log(`Nhận diện ${serial} tại ô ${slot().number}`)});
$('checkBtn').onclick=()=>act(()=>{requireRunning();const kind=slot().batteryId==null?'return':'issue';const errors=checkTransferCandidate(app.station,slot(),app.recognized,kind);app.checked=errors.length?null:{slotId:slot().id,batteryId:app.recognized.id,kind};showCheck(app.recognized,errors);message(errors.length?errors.join('; '):`Pin đạt kiểm tra ${kind==='return'?'tiếp nhận':'cấp'}`,!!errors)});
$('unlockBtn').onclick=()=>act(()=>{requireRunning();const c=currentCommand('UNLOCK_DOOR');changeLock(slot(),'Unlocked');publishState('LOCK_STATE','Unlocked');message('Đã mở khóa.');log(`Mở khóa ô ${slot().number}`);if(c)completeCommand(c)});
$('lockBtn').onclick=()=>act(()=>{
  requireRunning();
  const s=slot(),pending=app.commands.get(s.commandId);
  const command=pending?.commandType==='LOCK_DOOR'&&!pending.completed&&Date.parse(pending.deadlineAt)>Date.now()?pending:null;
  changeLock(s,'Locked');
  // A manual repair after timeout reports physical state only, never a late command success.
  if(!command)s.commandId=null;
  publishState('LOCK_STATE','Locked',command?.commandId??null);
  s.completedCycle=!!s.transferDone;
  s.transferDone=false;
  message('Đã khóa ô.');
  log(`Khóa ô ${s.number}`);
  if(command)completeCommand(command);
});
$('openBtn').onclick=()=>act(()=>{requireRunning();changeDoor(slot(),'Open');publishState('DOOR_STATE','Open');message('Cửa đã mở.');log(`Mở cửa ô ${slot().number}`)});
$('closeBtn').onclick=()=>act(()=>{requireRunning();changeDoor(slot(),'Closed');publishState('DOOR_STATE','Closed');message('Cửa đã đóng.');log(`Đóng cửa ô ${slot().number}`)});
function transfer(kind){act(()=>{requireRunning();const s=slot(),b=app.recognized;if(!b||app.checked?.slotId!==s.id||app.checked.batteryId!==b.id||app.checked.kind!==kind)throw Error('Cần nhận diện và kiểm tra pin tại ô này.');const c=app.commands.get(s.commandId);if(app.mode==='backend'&&(!c||c.commandType!=='UNLOCK_DOOR'||c.step!==(kind==='return'?'RETURN':'ISSUE')))throw Error('Chưa có lệnh cấp/nhận pin tương ứng.');moveBattery(app.station,s,b,kind);s.transferDone=true;event(kind==='return'?'BATTERY_RETURNED':'BATTERY_ISSUED',{commandId:c?.commandId,slotId:s.id,batteryId:b.id,payload:{version:1}});app.checked=null;app.recognized=null;message(kind==='return'?'Đã đưa pin vào ô.':'Đã lấy pin ra khỏi ô.');log(`${kind==='return'?'Nhận':'Cấp'} pin ${b.serial} tại ô ${s.number}`)})}
$('returnBtn').onclick=()=>transfer('return');$('issueBtn').onclick=()=>transfer('issue');
$('chargeBtn').onclick=()=>act(()=>{requireRunning();const s=slot(),b=battery();if(!b)throw Error('Ô chưa có pin.');if(app.mode==='backend')throw Error('Sạc trong chế độ Backend được điều khiển bằng lệnh từ API.');if(!s.charging){if(s.door!=='Closed'||s.lock!=='Locked'||s.fault)throw Error('Cần đóng, khóa ô và xóa lỗi trước khi sạc.');const errors=checkBattery(b,'return');if(errors.length)throw Error(errors.join('; '))}s.charging=!s.charging;if(s.charging)s.fullNotified=false;message(s.charging?'Đã bắt đầu sạc.':'Đã dừng sạc.');$('chargeBtn').textContent=s.charging?'Dừng sạc':'Bắt đầu sạc'});
for(const [id,fault] of [['doorFaultBtn','door'],['lockFaultBtn','lock'],['scanFaultBtn','scan'],['tempFaultBtn','temp']])$(id).onclick=()=>act(()=>{requireRunning();slot().fault=fault;if(fault==='temp'&&battery())battery().temperature=55;slot().charging=false;const code={door:'DOOR_FAULT',lock:'LOCK_FAULT',temp:'OVER_TEMPERATURE'}[fault];if(code)event('FAULT',{slotId:slot().id,commandId:slot().commandId,payload:{version:1,code}});message(`Đã mô phỏng lỗi ${fault}.`,true)});
$('clearFaultBtn').onclick=()=>act(()=>{slot().fault=null;if(battery()?.temperature>45)battery().temperature=28;message('Đã xóa lỗi ô.');log(`Xóa lỗi ô ${slot().number}`)});
$('offlineBtn').onclick=()=>act(()=>{app.offline=!app.offline;message(app.offline?'Đã mô phỏng mất kết nối.':'Đang kết nối lại.');if(!app.offline&&app.mode==='backend'&&app.running)reconnect()});
let toastTimer;function toast(text){const el=$('toast');el.textContent=text;el.classList.add('show');clearTimeout(toastTimer);toastTimer=setTimeout(()=>el.classList.remove('show'),3200)}function stop(){app.running=false;app.api?.stop();clearInterval(app.pollTimer);clearInterval(app.heartbeatTimer);clearInterval(app.chargeTimer);app.pollTimer=app.heartbeatTimer=app.chargeTimer=null;render();log('Đã dừng simulator')}
async function reconnect(){try{await app.api.heartbeat();await app.queue.flush();const result=await app.api.snapshot(makeSnapshot(app.station));if(result.data?.some(x=>x.status>=400))throw Error('Snapshot bị từ chối.');await queueCurrentTelemetry();app.lastTelemetryAt=Date.now();message('Đã gửi ảnh trạng thái.');log('Kết nối lại và gửi snapshot')}catch(e){app.offline=true;message(`Kết nối lại thất bại: ${e.message}`,true);if([401,403].includes(e.status))stop();render()}}
async function poll(){if(app.polling||!app.running||app.offline)return;app.polling=true;try{const result=await app.api.commands();for(const c of result.data||[])await handleCommand(c)}catch(e){message(`Lấy lệnh lỗi: ${e.message}`,true);if([401,403].includes(e.status))stop()}finally{app.polling=false;render()}}
async function completeCommand(c,failed=false){const type=failed?'COMMAND_FAILED':'COMMAND_SUCCEEDED';event(type,{commandId:c.commandId,slotId:c.slotId,payload:{version:1}});const record=app.commands.get(c.commandId);if(record)record.completed=true;if(!failed&&c.commandType==='LOCK_DOOR')slot().commandId=null;log(`${type} #${c.commandId}`)}
async function handleCommand(c){
  const inspected=inspectCommand(c,app.station);
  if(inspected.error){log(`Từ chối lệnh #${c.commandId||'?'}: ${inspected.error}`);return}
  const {slot:s,payload}=inspected;
  const disposition=commandDisposition(app.commands,c);
  const existing=app.commands.get(c.commandId);
  if(disposition==='completed'){log(`Lệnh #${c.commandId} đã xử lý, bỏ qua giao lại`);return}
  if(disposition==='pending'&&['UNLOCK_DOOR','LOCK_DOOR'].includes(c.commandType))return;
  const record=existing||{...c,step:payload.step||null,completed:false};
  if(!existing){
    app.commands.set(c.commandId,record);
    if(s){s.commandId=c.commandId;s.step=record.step}
    event('COMMAND_ACCEPTED',{commandId:c.commandId,slotId:c.slotId,payload:{version:1}});
    log(`Nhận lệnh #${c.commandId}: ${c.commandType}${record.step?' '+record.step:''}`);
  }
  if(c.commandType==='REQUEST_SNAPSHOT'){
    fenceChargingCommands(app.station,app.commands,c);
    await app.queue.flush();
    const result=await app.api.snapshot(makeSnapshot(app.station,c.commandId));
    if(result.data?.some(x=>x.status>=400))throw Error('Snapshot bị từ chối');
    await completeCommand(c);
  }else if(c.commandType==='START_CHARGING'){
    const b=batteryOf(app.station,s);
    if(!b||s.charging||s.door!=='Closed'||s.lock!=='Locked'||checkBattery(b,'return').length){await completeCommand(c,true);return}
    s.charging=true;
    event('CHARGING_STARTED',{commandId:c.commandId,slotId:s.id,batteryId:b.id,payload:{version:1}});
    await completeCommand(c);
  }else if(c.commandType==='STOP_CHARGING'){
    const b=batteryOf(app.station,s);
    if(!b){await completeCommand(c,true);return}
    s.charging=false;
    event('CHARGING_STOPPED',{commandId:c.commandId,slotId:s.id,batteryId:b.id,payload:{version:1}});
    await completeCommand(c);
  }else{
    app.selected=app.station.slots.indexOf(s);
    message(`Có lệnh ${c.commandType} cho ô ${s.number}. Thực hiện trên bảng điều khiển.`);
  }
  render();
}
$('runBtn').onclick=async()=>{if(app.running){stop();return}try{if(app.mode==='backend'){if(!app.checkpointReady)throw Error('Nạp cấu hình trạm trước khi kết nối Backend.');const id=Number($('stationId').value);if(!Number.isSafeInteger(id)||id<1||id!==app.station.id)throw Error('StationId phải khớp file cấu hình trạm.');if(!$('keyId').value.trim()||!$('secret').value)throw Error('Cần nhập Key ID và station secret.');app.api=new StationApi($('apiUrl').value.trim(),id,$('keyId').value.trim(),$('secret').value);if(app.queue)app.queue.api=app.api;else app.queue=new EventQueue(app.api,log);await app.api.heartbeat();app.running=true;app.offline=false;await reconnect();app.heartbeatTimer=setInterval(async()=>{if(app.running&&!app.offline)try{await app.api.heartbeat()}catch(e){message(`Heartbeat lỗi: ${e.message}`,true);if([401,403].includes(e.status))stop()}},15000);app.pollTimer=setInterval(poll,2000);poll()}else{app.running=true;app.offline=false}app.chargeTimer=setInterval(()=>{if(!app.running)return;for(const change of tickCharging(app.station,app.mode)){if(change.kind==='interrupted'){log(`Sạc ô ${change.slot.number} gián đoạn`);if(app.mode==='backend')event('FAULT',{slotId:change.slot.id,commandId:change.slot.commandId,payload:{version:1,code:change.slot.fault==='temp'?'OVER_TEMPERATURE':'CHARGING_FAULT'}})}else{log(`Pin ô ${change.slot.number} đã đầy`);flash(change.slot.id,'full-flash');toast(`Pin ô ${change.slot.number} đã sạc đầy`)}}if(Date.now()-app.lastTelemetryAt>=5000){app.lastTelemetryAt=Date.now();const samples=sampleStationTelemetry(app.station);if(app.mode==='backend'&&!app.offline&&!app.queue.items.length&&!app.queue.pending)queueCurrentTelemetry(samples).catch(e=>{message('Telemetry lỗi: '+e.message,true);if([401,403].includes(e.status))stop()})}render()},1000);log('Simulator đã bắt đầu');render()}catch(e){message(`Không thể bắt đầu: ${e.message}`,true);stop()}};
$('snapshotBtn').onclick=async()=>{try{if(app.mode!=='backend'||!app.running||app.offline)throw Error('Cần kết nối Backend trước khi gửi snapshot.');const r=await app.api.snapshot(makeSnapshot(app.station));if(r.data?.some(x=>x.status>=400))throw Error('Snapshot bị từ chối.');message('API đã nhận snapshot.')}catch(e){message(e.message,true)}};
$('resetBtn').onclick=()=>act(()=>{if(app.mode!=='demo')throw Error('Chỉ đặt lại trong Demo.');stop();app.station=demoStation();app.selected=0;app.recognized=null;app.checked=null;$('serial').value=battery()?.serial||'';$('checkDetails').replaceChildren();message('Đã đặt lại dữ liệu Demo.')});$('clearLogBtn').onclick=()=>$('log').replaceChildren();
document.querySelectorAll('input[name=mode]').forEach(input=>input.onchange=()=>{if(app.mode==='backend'&&(app.queue?.items.length||[...app.commands.values()].some(c=>!c.completed))){input.checked=false;document.querySelector(`input[name=mode][value=${app.mode}]`).checked=true;message('Còn event hoặc lệnh chưa xử lý; hoàn tất kết nối trước khi đổi chế độ.',true);return}stop();app.checkpointReady=false;app.mode=input.value;app.station=demoStation();app.selected=0;app.commands.clear();app.api=null;app.queue=null;$('serial').value=battery()?.serial||'';$('checkDetails').replaceChildren();render()});
$('configFile').onchange=async e=>{try{if(app.running||app.queue?.items.length||[...app.commands.values()].some(c=>!c.completed))throw Error('Hoàn tất event và lệnh rồi dừng simulator trước khi đổi cấu hình.');const file=e.target.files?.[0];if(!file)return;const config=parseStationConfig(await file.text());const raw=localStorage.getItem(checkpointKey(config.id));
let restored=null;if(raw)restored=restoreCheckpoint(config,raw);
app.station=restored?.station??config;$('stationId').value=app.station.id;app.selected=0;app.commands=restored?.commands??new Map();
app.queue=null;if(restored){app.queue=new EventQueue(null,log);app.queue.items=restored.events;}app.checkpointReady=true;
$('serial').value=battery()?.serial||'';message(restored?'Đã khôi phục trạng thái và hàng chờ. Nhập lại credential rồi Bắt đầu để đồng bộ.':'Đã nạp cấu hình trạm.');render()}catch(error){message(error.message,true)}};
$('exampleBtn').onclick=()=>{location.href='./config/station.example.json'};window.addEventListener('beforeunload',e=>{if(app.mode==='backend'&&(app.running||app.queue?.items.length||[...app.commands.values()].some(c=>!c.completed))){e.preventDefault();e.returnValue=''}});$('serial').value=battery()?.serial||'';render();log('Đã nạp trạm mẫu');
