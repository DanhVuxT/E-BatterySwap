import {AppText as Text,AppTextInput as TextInput,AppButton as Button} from '../components/Typography';
import {StationsPanel} from '../components/StationsPanel';
import React,{useEffect,useState} from 'react';
import AccountTools from '../components/AccountTools';
import {VehiclesPanel} from '../components/VehiclesPanel';
import {ActivityIndicator,Alert,AppState,Linking,ScrollView,StyleSheet,TouchableOpacity,View} from 'react-native';
import {SafeAreaProvider,SafeAreaView} from 'react-native-safe-area-context';
import * as SecureStore from 'expo-secure-store';
import * as Location from 'expo-location';
import {CameraView,useCameraPermissions} from 'expo-camera';
import {apiClient,ApiError,pollingDelay,allPages,recoverPendingSwaps,normalizedSwapBody,PendingSwapRequest,distanceKm,Page,Station,Swap,User,Vehicle,label,terminalSwap,theme} from '@ebs/shared';
const base=process.env.EXPO_PUBLIC_API_BASE_URL;
let token:string|null=null;
const api=apiClient(base??'',()=>token);
export default function App(){const [ready,setReady]=useState(false),[user,setUser]=useState<User|null>(null),[email,setEmail]=useState(''),[password,setPassword]=useState(''),[tab,setTab]=useState('Trang chủ'),[error,setError]=useState(''),[busy,setBusy]=useState(false),[stations,setStations]=useState<Station[]>([]),[vehicles,setVehicles]=useState<Vehicle[]>([]),[history,setHistory]=useState<Swap[]>([]),[pendingRequests,setPendingRequests]=useState<PendingSwapRequest[]>([]),[selected,setSelected]=useState<Station|null>(null),[vehicle,setVehicle]=useState<Vehicle|null>(null),[batteries,setBatteries]=useState<{batteryId:number;serialNumber?:string}[]>([]),[selectedBatteries,setSelectedBatteries]=useState<number[]>([]),[swap,setSwap]=useState<Swap|null>(null),[manual,setManual]=useState(''),[permission,requestPermission]=useCameraPermissions(),[scanning,setScanning]=useState(true),[plate,setPlate]=useState(''),[model,setModel]=useState(''),[capacity,setCapacity]=useState('1'),[instruction,setInstruction]=useState(''),[canCancel,setCanCancel]=useState(false);const [progressError,setProgressError]=useState(''),[progressUpdatedAt,setProgressUpdatedAt]=useState<number|null>(null);
async function clearAccount(){token=null;await SecureStore.deleteItemAsync('token').catch(()=>{});setUser(null);setSwap(null);setHistory([]);setVehicles([]);setStations([]);setSelected(null);setVehicle(null);setBatteries([]);setSelectedBatteries([]);setPendingRequests([]);setInstruction('');setCanCancel(false);setProgressError('');setProgressUpdatedAt(null);setTab('Trang chủ');setPassword('');setManual('');}
async function load(){
 const actorToken=token;
 const [s,v,h]=await Promise.all([api<Page<Station>>('/api/stations?pageSize=20'),allPages<Vehicle>(api,'/api/vehicles'),allPages<Swap>(api,'/api/swaps')]);
 if(token!==actorToken||!token)return;
 const me=user??await api<User>('/api/auth/me');
 const recovery=await recoverPendingSwaps(api,SecureStore,me.userId,v.map(x=>x.vehicleId));
 if(token!==actorToken)return;
 const sessions=[...new Map([...h,...recovery.recovered].map(x=>[x.swapSessionId,x])).values()];
 setStations(s.items);setVehicles(v);setHistory(sessions);setPendingRequests(recovery.pending);
 setSwap(current=>sessions.find(x=>x.swapSessionId===current?.swapSessionId)??sessions.find(x=>!terminalSwap(x.status))??null);
}
async function retryPending(pending:PendingSwapRequest){
 let result:Swap;
 try{result=await api<Swap>('/api/swaps',{method:'POST',headers:{'Idempotency-Key':pending.key},body:JSON.stringify(pending.body)});}
 catch(error){if(error instanceof ApiError&&[400,403,404,409,422].includes(error.status)){await SecureStore.deleteItemAsync(pending.storageKey);setPendingRequests(items=>items.filter(x=>x.storageKey!==pending.storageKey));}throw error;}
 const actual=await api<Swap>(`/api/swaps/${result.swapSessionId}`);await SecureStore.deleteItemAsync(pending.storageKey);await load();setSwap(actual);
}
async function run(fn:()=>Promise<void>){setBusy(true);setError('');try{await fn();}catch(e){if(e instanceof ApiError&&e.status===401){await clearAccount();}setError(e instanceof Error?e.message:'Không thực hiện được yêu cầu.');}finally{setBusy(false);}}
useEffect(()=>{(async()=>{try{token=await SecureStore.getItemAsync('token');if(token){const me=await api<User>('/api/auth/me');if(me.role!=='CUSTOMER')throw new Error('Ứng dụng dành cho khách hàng.');setUser(me);await load();}}catch(e){if(e instanceof ApiError&&e.status===401){await clearAccount();}setError(e instanceof Error?e.message:'Không kết nối được.');}finally{setReady(true);}})();},[]);
useEffect(()=>{
 if(!swap||terminalSwap(swap.status))return;
 let stopped=false,inflight=false,failures=0,nextAllowed=0;const controller=new AbortController();
 const refresh=async()=>{
  if(stopped||inflight||AppState.currentState!=='active'||Date.now()<nextAllowed)return;inflight=true;
  try{const next=await api<{session:Swap;canCancel:boolean;instruction:string}>(`/api/swaps/${swap.swapSessionId}/progress`,{signal:controller.signal});
   if(!stopped){setSwap(next.session);setCanCancel(next.canCancel);setInstruction(next.instruction);setProgressUpdatedAt(Date.now());setProgressError('');failures=0;nextAllowed=0;}}
  catch(e){if(!stopped){if(e instanceof ApiError&&e.status===401)await clearAccount();else {setProgressError(e instanceof Error?e.message:'Mất kết nối.');nextAllowed=Date.now()+pollingDelay(e,++failures,2000);}}}
  finally{inflight=false;}
 };
 setInstruction('');setCanCancel(false);setProgressError('');setProgressUpdatedAt(null);void refresh();
 const timer=setInterval(refresh,2000),sub=AppState.addEventListener('change',state=>{if(state==='active')void refresh();});
 return()=>{stopped=true;controller.abort();clearInterval(timer);sub.remove();};
},[swap?.swapSessionId,swap?.status]);
const vehicleBusy=!!swap&&!terminalSwap(swap.status)&&swap.vehicleId===vehicle?.vehicleId;
useEffect(()=>{
 if(!swap)return;
 setHistory(items=>items.some(item=>item.swapSessionId===swap.swapSessionId)
  ?items.map(item=>item.swapSessionId===swap.swapSessionId?swap:item)
  :[swap,...items]);
},[swap]);

// The server changes battery assignments during a swap. Never reuse the pre-swap selection.
useEffect(()=>{
 setSelectedBatteries([]);
 setBatteries([]);
 if(!vehicle||vehicleBusy)return;
 let stopped=false;
 allPages<{batteryId:number;serialNumber?:string;endedAt?:string}>(api,`/api/vehicles/${vehicle.vehicleId}/assignments`)
  .then(rows=>{if(!stopped)setBatteries(rows.filter(row=>!row.endedAt));})
  .catch(async e=>{
   if(stopped)return;
   if(e instanceof ApiError&&e.status===401)await clearAccount();
   setError(e instanceof Error?e.message:'Không tải được pin. Hãy chọn lại phương tiện.');
  });
 return ()=>{stopped=true;};
},[vehicle,vehicleBusy]);

async function resolve(qr:string,byCode=false){setScanning(false);await run(async()=>{setSelected(await api<Station>(byCode?`/api/stations/resolve-code?code=${encodeURIComponent(qr)}`:`/api/stations/resolve-qr?qr=${encodeURIComponent(qr)}`));setTab('Đổi pin');});}
const input=(placeholder:string,value:string,set:(s:string)=>void,secure=false)=><TextInput style={s.input} placeholder={placeholder} accessibilityLabel={placeholder} value={value} onChangeText={set} secureTextEntry={secure} autoCapitalize="none"/>;
if(!ready)return <ActivityIndicator style={{flex:1}}/>;
return <SafeAreaProvider><SafeAreaView style={s.safe}><View style={s.header}><Text style={s.brand}>ϟ E-BatterySwap</Text><Text style={s.caption}>{user?'Hành trình luôn tiếp nối':'Ứng dụng khách hàng'}</Text></View><ScrollView contentContainerStyle={s.content} keyboardShouldPersistTaps="handled">{error?<Text accessibilityRole="alert" style={s.error}>{error}</Text>:null}{busy&&<ActivityIndicator/>}{!base&&<Text style={s.error}>Chưa cấu hình địa chỉ máy chủ trong EXPO_PUBLIC_API_BASE_URL.</Text>}{!user?<View style={s.card}><Text style={s.title}>Chào mừng trở lại</Text>{input('Email',email,setEmail)}{input('Mật khẩu',password,setPassword,true)}<Button title="Đăng nhập" disabled={busy||!base} onPress={()=>run(async()=>{const result=await api<{accessToken:string}>('/api/auth/login',{method:'POST',body:JSON.stringify({email,password})});token=result.accessToken;const me=await api<User>('/api/auth/me');if(me.role!=='CUSTOMER'){token=null;throw new Error('Vui lòng dùng Web để vận hành trạm.');}await SecureStore.setItemAsync('token',token!);setUser(me);await load();})}/><AccountTools user={null} request={api} onProfile={setUser} onInvalidated={()=>{}}/></View>:<>
{pendingRequests.map(p=><View key={p.storageKey} style={s.card}><Text style={s.subtitle}>Yêu cầu đổi pin chưa xác định kết quả</Text><Text>{vehicles.find(v=>v.vehicleId===p.body.vehicleId)?.licensePlate??'Phương tiện'} · {stations.find(st=>st.stationId===p.body.stationId)?.stationName??'Trạm đã chọn'}</Text><Text style={s.caption}>Chưa tìm thấy phiên tương ứng trên máy chủ. Chỉ thử lại khi bạn vẫn ở đúng trạm và muốn tiếp tục yêu cầu cũ.</Text><Button title="Thử lại yêu cầu cũ" disabled={busy} onPress={()=>Alert.alert('Tiếp tục yêu cầu cũ','Xác nhận bạn đang ở đúng trạm. Máy chủ sẽ kiểm tra lại điều kiện đổi pin.',[{text:'Để sau'},{text:'Tiếp tục',onPress:()=>run(()=>retryPending(p))}])}/></View>)}
{tab==='Trang chủ'&&<><Text style={s.title}>Xin chào, {user.fullName}</Text><View style={s.card}><Text style={s.subtitle}>Sẵn sàng đổi pin?</Text><Text style={s.caption}>Quét mã tại trạm và làm theo hướng dẫn.</Text><Button title="Quét QR tại trạm" onPress={()=>{setScanning(true);setTab('Quét QR');}}/></View><Text style={s.subtitle}>Phương tiện của bạn</Text>{vehicles.map(v=><View style={s.card} key={v.vehicleId}><Text style={s.subtitle}>{v.licensePlate}</Text><Text>{v.modelName} · {v.batteryCapacityCount} pin</Text><Text style={s.caption}>{label(v.status)}</Text></View>)}<Button title="Làm mới dữ liệu" onPress={()=>run(load)}/></>}
{tab==='Trạm'&&<StationsPanel request={api} onUnauthorized={clearAccount}/>}
{tab==='Quét QR'&&<><Text style={s.title}>Quét QR tại trạm</Text>{permission?.granted?<CameraView style={{height:300,borderRadius:12}} barcodeScannerSettings={{barcodeTypes:['qr']}} onBarcodeScanned={scanning&&!busy?({data})=>resolve(data):undefined}/>:<Button title="Cho phép sử dụng camera" onPress={requestPermission}/>}<Button title="Quét lại" onPress={()=>setScanning(true)}/>{input('Nhập mã trạm',manual,setManual)}<Button title="Xác định trạm" disabled={busy||!manual.trim()} onPress={()=>resolve(manual.trim(),true)}/></>}
{tab==='Đổi pin'&&selected&&<><Text style={s.title}>{selected.stationName}</Text><Text>{selected.address}</Text><Text style={s.subtitle}>Chọn phương tiện</Text>{vehicles.filter(v=>v.status==='Active').map(v=><TouchableOpacity style={[s.card,vehicle?.vehicleId===v.vehicleId&&s.selected]} key={v.vehicleId} onPress={()=>{setError('');setSelectedBatteries([]);setBatteries([]);setVehicle({...v});}}><Text>{v.licensePlate}</Text></TouchableOpacity>)}<Text style={s.subtitle}>Chọn pin cần trả</Text>{batteries.map(b=><TouchableOpacity key={b.batteryId} style={[s.card,selectedBatteries.includes(b.batteryId)&&s.selected]} onPress={()=>setSelectedBatteries(selectedBatteries.includes(b.batteryId)?selectedBatteries.filter(x=>x!==b.batteryId):[...selectedBatteries,b.batteryId])}><Text>{b.serialNumber??`Pin #${b.batteryId}`} {selectedBatteries.includes(b.batteryId)?'✓':''}</Text></TouchableOpacity>)}<Button title="Yêu cầu đổi pin" disabled={busy||!vehicle||!selectedBatteries.length||vehicleBusy} onPress={()=>run(async()=>{const body=normalizedSwapBody({vehicleId:vehicle!.vehicleId,stationId:selected.stationId,returnedBatteryIds:selectedBatteries});const storageKey=`pending-swap-${user.userId}-${vehicle!.vehicleId}`;const stored=await SecureStore.getItemAsync(storageKey);const pending=stored?JSON.parse(stored):{key:`swap-${Date.now()}-${Math.random().toString(36).slice(2)}`,body};if(JSON.stringify(normalizedSwapBody(pending.body))!==JSON.stringify(body))throw new Error('Có yêu cầu chưa xác định kết quả. Hãy kiểm tra lịch sử và thử lại đúng yêu cầu cũ.');await SecureStore.setItemAsync(storageKey,JSON.stringify(pending));const result=await api<Swap>('/api/swaps',{method:'POST',headers:{'Idempotency-Key':pending.key},body:JSON.stringify(pending.body)}).catch(async error=>{if(error instanceof ApiError&&[400,403,404,409,422].includes(error.status))await SecureStore.deleteItemAsync(storageKey);throw error;});setSelectedBatteries([]);setBatteries([]);setSwap(result);await SecureStore.deleteItemAsync(storageKey);})}/></>}
{swap&&<View style={s.card}><Text style={s.subtitle}>Phiên #{swap.swapSessionId}</Text><Text>{label(swap.status)}</Text>{progressUpdatedAt&&<Text>Cập nhật: {new Date(progressUpdatedAt).toLocaleString('vi-VN')}</Text>}{progressError&&<Text accessibilityRole="alert" style={s.error}>{progressError} · Dữ liệu tiến trình có thể đã cũ.</Text>}{!terminalSwap(swap.status)&&instruction&&<Text style={s.caption}>{instruction}</Text>}{!terminalSwap(swap.status)&&canCancel&&<Button title="Hủy yêu cầu trước khi trạm bắt đầu" onPress={()=>Alert.alert('Hủy yêu cầu','Chỉ hủy được khi chưa có lệnh vật lý gửi tới trạm.',[{text:'Tiếp tục chờ'},{text:'Hủy yêu cầu',onPress:()=>run(async()=>{const cancelled=await api<Swap>(`/api/swaps/${swap.swapSessionId}/cancel`,{method:'POST'});setSwap(cancelled);setCanCancel(false);setInstruction('');await load();})}])}/> }{swap.items.map(item=><View key={item.swapItemId} style={s.step}><Text>Pin {item.sequenceNumber}: {label(item.status)}</Text><Text style={s.caption}>Ô nhận: {item.returnSlotNumber??'—'} · Ô cấp: {item.issueSlotNumber??'—'}</Text><Text style={s.caption}>Pin trả: {item.returnedSerialNumber??'—'} · Pin cấp: {item.issuedSerialNumber??'—'}</Text></View>)}{swap.failureReason&&<Text style={s.error}>{swap.failureReason}</Text>}</View>}
{tab==='Lịch sử'&&<><Text style={s.title}>Lịch sử đổi pin</Text><Button title="Làm mới" onPress={()=>run(load)}/>{history.map(h=><TouchableOpacity key={h.swapSessionId} style={s.card} onPress={()=>{setInstruction('');setCanCancel(false);setSwap(h);}}><Text style={s.subtitle}>Phiên #{h.swapSessionId}</Text><Text>{label(h.status)}</Text><Text style={s.caption}>{new Date(h.startedAt).toLocaleString('vi-VN')}</Text></TouchableOpacity>)}</>}
{tab==='Tài khoản'&&<><VehiclesPanel vehicles={vehicles} request={api} onSaved={load}/><AccountTools user={user} request={api} onProfile={setUser} onInvalidated={()=>{void clearAccount();}}/><View style={s.card}><Text style={s.title}>{user.fullName}</Text><Text>{user.email}</Text></View><View style={s.card}><Text style={s.subtitle}>Thêm phương tiện</Text>{input('Biển số xe',plate,setPlate)}{input('Dòng xe',model,setModel)}{input('Số pin: 1 hoặc 2',capacity,setCapacity)}<Button title="Thêm xe" disabled={busy} onPress={()=>run(async()=>{if(!['1','2'].includes(capacity))throw new Error('Xe sử dụng một hoặc hai pin.');await api('/api/vehicles',{method:'POST',body:JSON.stringify({licensePlate:plate,modelName:model,batteryCapacityCount:Number(capacity)})});setPlate('');setModel('');await load();})}/></View><Button title="Đăng xuất" disabled={busy} onPress={()=>{Alert.alert('Đăng xuất','Phiên đổi đang chạy vẫn được trạm xử lý.',[{text:'Ở lại'},{text:'Đăng xuất',onPress:async()=>{try{await api('/api/auth/logout',{method:'POST'});}catch(e){if(e instanceof ApiError&&e.status===401){await clearAccount();}setError(e instanceof Error?e.message:'Không thu hồi được phiên tại máy chủ.');return;}await clearAccount();}}]);}}/></>}
</>}</ScrollView>{user&&<View style={s.tabs}>{['Trang chủ','Trạm','Quét QR','Lịch sử','Tài khoản'].map(t=><TouchableOpacity key={t} style={s.tab} onPress={()=>setTab(t)}><Text style={{color:tab===t?theme.primary:theme.muted,fontSize:11,fontWeight:tab===t?'700':'400'}}>{t}</Text></TouchableOpacity>)}</View>}</SafeAreaView></SafeAreaProvider>}
const s=StyleSheet.create({safe:{flex:1,backgroundColor:theme.background},header:{padding:20,backgroundColor:'white'},brand:{fontSize:23,fontWeight:'700',color:theme.primary},caption:{fontSize:13,color:theme.muted,lineHeight:22,marginVertical:8},content:{padding:20,paddingBottom:35},card:{backgroundColor:'white',padding:20,borderRadius:12,marginVertical:10},title:{fontSize:24,fontWeight:'700',color:theme.text,marginVertical:12},subtitle:{fontSize:17,fontWeight:'600',color:theme.text,marginBottom:10},input:{borderWidth:1,borderColor:'#d8e2ef',padding:14,borderRadius:8,marginVertical:9,backgroundColor:'white'},error:{color:'#b32342',backgroundColor:'#fff0f2',padding:12,borderRadius:8,marginVertical:8},tabs:{flexDirection:'row',backgroundColor:'white',paddingVertical:12},tab:{flex:1,minHeight:48,justifyContent:'center',alignItems:'center'},selected:{borderWidth:2,borderColor:theme.primary},step:{paddingVertical:14,borderBottomWidth:1,borderColor:theme.background}});
