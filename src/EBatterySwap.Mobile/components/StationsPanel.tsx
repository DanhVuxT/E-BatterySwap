import {AppText as Text,AppTextInput as TextInput,AppButton as Button} from './Typography';
import {useEffect,useState} from 'react';
import {Linking,TouchableOpacity,View} from 'react-native';
import * as Location from 'expo-location';
import {ApiError,label,Page,Station,theme} from '@ebs/shared';
type Request=<T>(path:string,options?:RequestInit)=>Promise<T>;
export function StationsPanel({request,onUnauthorized}:{request:Request;onUnauthorized:()=>Promise<void>}){
 const [search,setSearch]=useState(''),[status,setStatus]=useState(''),[connection,setConnection]=useState(''),[ready,setReady]=useState(''),[radius,setRadius]=useState('');
 const [applied,setApplied]=useState<Record<string,string>>({}),[center,setCenter]=useState<{latitude:number;longitude:number}|null>(null),[page,setPage]=useState(1);
 const [result,setResult]=useState<Page<Station>|null>(null),[loading,setLoading]=useState(false),[error,setError]=useState('');
 useEffect(()=>{
  // Reapplying unchanged filters also refreshes live station availability.
  const query=new URLSearchParams({...applied,page:String(page),pageSize:'20'}).toString();
  const controller=new AbortController();setLoading(true);setError('');request<Page<Station>>(`/api/stations?${query}`,{signal:controller.signal})
  .then(x=>{if(!controller.signal.aborted)setResult(x);}).catch(e=>{if(controller.signal.aborted)return;if(e instanceof ApiError&&e.status===401)void onUnauthorized();else setError(e.message);})
  .finally(()=>{if(!controller.signal.aborted)setLoading(false);});return()=>controller.abort();},[applied,page]);
 function apply(point=center){setPage(1);setApplied({...(search.trim()?{search:search.trim()}:{}),...(status?{status}:{}),...(connection?{connectionStatus:connection}:{}),...(ready?{hasReadyBatteries:ready}:{}),...(point?{latitude:String(point.latitude),longitude:String(point.longitude)}:{}),...(radius.trim()?{radiusKm:radius.trim()}:{} )});}
 const choices=(name:string,value:string,set:(x:string)=>void,options:[string,string][])=> <View style={{marginVertical:8}}><Text>{name}</Text><View style={{flexDirection:'row',flexWrap:'wrap',gap:8}}>{options.map(([id,title])=><TouchableOpacity key={id} accessibilityRole="button" accessibilityState={{selected:value===id}} onPress={()=>set(id)} style={{padding:10,borderRadius:8,backgroundColor:value===id?'#dbeafe':'white',borderWidth:1,borderColor:theme.primary}}><Text>{title}</Text></TouchableOpacity>)}</View></View>;
 return <View><Text style={{fontSize:24,fontWeight:'700'}}>Trạm đổi pin</Text>
 <TextInput accessibilityLabel="Tìm trạm theo tên, mã hoặc địa chỉ" placeholder="Tên, mã hoặc địa chỉ trạm" value={search} maxLength={100} onChangeText={setSearch} style={{padding:12,backgroundColor:'white',marginVertical:8}}/>
 {choices('Hoạt động',status,setStatus,[['','Tất cả'],['Active','Hoạt động'],['Inactive','Ngừng hoạt động'],['Maintenance','Bảo trì']])}
 {choices('Kết nối',connection,setConnection,[['','Tất cả'],['Online','Trực tuyến'],['Offline','Ngoại tuyến']])}
 {choices('Pin sẵn sàng',ready,setReady,[['','Tất cả'],['true','Còn pin'],['false','Không còn pin']])}
 <TextInput accessibilityLabel="Bán kính tìm trạm (km)" placeholder="Bán kính km (cần chọn Gần tôi)" keyboardType="decimal-pad" value={radius} onChangeText={setRadius} style={{padding:12,backgroundColor:'white',marginVertical:8}}/>
 <Button title="Áp dụng tìm kiếm" disabled={loading} onPress={()=>apply()}/>
 <Button title="Tìm trạm gần tôi" disabled={loading} onPress={async()=>{try{const permission=await Location.requestForegroundPermissionsAsync();if(permission.status!=='granted'){setError('Bạn vẫn có thể tìm trạm khi không cấp vị trí.');return;}const pos=await Location.getCurrentPositionAsync({});const point={latitude:pos.coords.latitude,longitude:pos.coords.longitude};setCenter(point);apply(point);}catch{setError('Không lấy được vị trí. Kiểm tra GPS hoặc tìm bằng tên/mã trạm.');}}}/>
 {center&&<Button title="Bỏ vị trí và bán kính" onPress={()=>{setCenter(null);setRadius('');setPage(1);setApplied(x=>Object.fromEntries(Object.entries(x).filter(([key])=>!['latitude','longitude','radiusKm'].includes(key))));}}/>}
 {loading&&<Text accessibilityRole="text">Đang tải danh sách…</Text>}{error&&<Text accessibilityRole="alert" style={{color:theme.danger}}>{error}</Text>}
 {!loading&&!error&&result?.items.length===0&&<Text>Không có trạm phù hợp.</Text>}
 {!error&&result?.items.map(st=><View key={st.stationId} style={{padding:16,marginVertical:8,backgroundColor:'white',borderRadius:12}}><Text style={{fontWeight:'700'}}>{st.stationName}</Text><Text>{st.address}</Text><Text>{label(st.operationalStatus)} · {label(st.connectionStatus)} · {st.availableBatteryCount} pin sẵn sàng</Text>
 {st.distanceKm!=null&&<Text>Khoảng cách đường chim bay: {st.distanceKm.toFixed(2)} km</Text>}
 <Button title="Chỉ đường" onPress={()=>Linking.openURL(`https://www.google.com/maps/dir/?api=1&destination=${encodeURIComponent(st.latitude!=null&&st.longitude!=null?`${st.latitude},${st.longitude}`:st.address)}`).catch(()=>setError('Không mở được bản đồ.'))}/></View>)}
 <Text>Trang {page} · {result?.totalCount??0} trạm</Text><Button title="Trang trước" disabled={loading||page===1} onPress={()=>setPage(p=>p-1)}/><Button title="Trang sau" disabled={loading||!result||page*20>=result.totalCount} onPress={()=>setPage(p=>p+1)}/>
 </View>;
}
