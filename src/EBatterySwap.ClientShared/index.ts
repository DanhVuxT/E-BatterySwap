export type Role = 'CUSTOMER' | 'STAFF' | 'ADMIN';
export {recoverPendingSwaps,normalizedSwapBody} from './swapRecovery';
export type {PendingSwapRequest,SwapRequestBody} from './swapRecovery';
export interface User { userId: number; email: string; fullName: string; phoneNumber?: string; role: Role; status: string }
export interface Page<T> { items: T[]; page: number; pageSize: number; totalCount: number }
export interface Station {distanceKm?:number|null; stationId: number; stationCode: string; stationName: string; address: string; latitude?: number; longitude?: number; operationalStatus: string; connectionStatus: string; availableBatteryCount: number }
export interface Vehicle {userId?:number; vehicleId: number; licensePlate: string; modelName: string; batteryCapacityCount: number; status: string }
export interface Swap { swapSessionId: number; vehicleId: number; stationId: number; status: string; startedAt: string; endedAt?: string; failureReason?: string; items: {swapItemId: number; sequenceNumber: number; status: string; returnSlotId?: number; issueSlotId?: number; returnedBatteryId?: number; issuedBatteryId?: number; returnSlotNumber?: number; issueSlotNumber?: number; returnedSerialNumber?: string; issuedSerialNumber?: string}[] }
export class ApiError extends Error {
  constructor(public status: number, public traceId?: string, public errors?: Record<string,string[]>, public retryAfterMs?:number) {
    super(({400:'Dữ liệu chưa hợp lệ. Kiểm tra lại các trường.',401:'Phiên đăng nhập không hợp lệ hoặc đã hết hạn.',403:'Bạn không có quyền thực hiện thao tác này.',404:'Không tìm thấy dữ liệu.',409:'Dữ liệu đã thay đổi hoặc thao tác xung đột. Hãy tải lại.',429:'Bạn thao tác quá nhanh. Vui lòng chờ rồi thử lại.',503:'Dịch vụ tạm thời không khả dụng.'} as Record<number,string>)[status] ?? 'Không thể thực hiện yêu cầu. Vui lòng thử lại.');
  }
}
export function parseRetryAfter(value:string|null,now=Date.now()):number|undefined {
 if(!value?.trim())return undefined;
 const seconds=Number(value);if(Number.isFinite(seconds)&&seconds>=0)return seconds*1000;
 const date=Date.parse(value);return Number.isFinite(date)?Math.max(0,date-now):undefined;
}
export function pollingDelay(error:unknown,failures:number,normalMs=5000){
 if(error instanceof ApiError&&error.retryAfterMs!=null)return Math.max(normalMs,error.retryAfterMs);
 return Math.min(60000,normalMs*2**Math.min(failures,5));
}
export function apiClient(baseUrl: string, getToken: () => string | null, onUnauthorized?:()=>void) {
 return async function request<T>(path:string,options:RequestInit={}):Promise<T>{
  const headers=new Headers(options.headers);headers.set('Accept','application/json');if(options.body)headers.set('Content-Type','application/json');
  const token=getToken();if(token)headers.set('Authorization',`Bearer ${token}`);
  const controller=new AbortController();let timedOut=false;
  const stop=()=>controller.abort();options.signal?.addEventListener('abort',stop,{once:true});if(options.signal?.aborted)controller.abort();
  const timer=setTimeout(()=>{timedOut=true;controller.abort();},15000);
  try{
   if(controller.signal.aborted)throw Object.assign(new Error('Đã hủy yêu cầu.'),{name:'AbortError'});
   let response:Response;
   try{response=await fetch(`${baseUrl.replace(/\/$/,'')}${path}`,{...options,headers,signal:controller.signal});}
   catch(error){if(timedOut)throw new Error('Máy chủ phản hồi quá lâu. Kiểm tra kết quả giao dịch trước khi thử lại.');if(error instanceof Error&&error.name==='AbortError')throw error;throw new Error('Không kết nối được máy chủ. Kiểm tra mạng và thử lại.');}
   const body=await response.json().catch(()=>null);
   if(token!==null&&getToken()!==token)throw Object.assign(new Error('Tài khoản đã thay đổi.'),{name:'AbortError'});
   if(!response.ok){
    if(response.status===401&&token&&getToken()===token&&!path.startsWith('/api/auth/change-password'))onUnauthorized?.();
    throw new ApiError(response.status,body?.traceId,body?.errors,parseRetryAfter(response.headers.get('Retry-After')));
   }
   if(body===null)throw new Error('Phản hồi chưa đầy đủ. Kiểm tra kết quả giao dịch trước khi thử lại.');
   return body.data as T;
  }finally{clearTimeout(timer);options.signal?.removeEventListener('abort',stop);}
 };
}
export const terminalSwap = (status: string) => ['Completed','PartiallyCompleted','Failed','Cancelled'].includes(status);
export const labels: Record<string,string> = {Active:'Hoạt động',Inactive:'Ngừng hoạt động',Online:'Trực tuyến',Offline:'Ngoại tuyến',Pending:'Đang chờ',InProgress:'Đang thực hiện',Completed:'Hoàn tất',PartiallyCompleted:'Hoàn tất một phần',Failed:'Thất bại',Cancelled:'Đã hủy',Open:'Chưa xử lý',Acknowledged:'Đã tiếp nhận',Resolved:'Đã xử lý',ReturnConfirmed:'Đã nhận pin trả',IssueConfirmed:'Đã cấp pin',Charging:'Đang sạc',Available:'Sẵn sàng',Normal:'Bình thường',Locked:'Đã khóa',Unlocked:'Đã mở khóa',Closed:'Đóng',Unknown:'Chưa xác định'};
Object.assign(labels,{Interrupted:'Gián đoạn',Warning:'Cảnh báo',Fault:'Lỗi',Maintenance:'Bảo trì',Retired:'Ngừng sử dụng',Disabled:'Vô hiệu hóa',Sent:'Đã gửi',Succeeded:'Thành công',Timeout:'Quá thời hạn',Storage:'Trong kho',Vehicle:'Trên xe',Slot:'Trong ô',Processed:'Đã xử lý',UNLOCK_DOOR:'Mở khóa cửa',LOCK_DOOR:'Khóa cửa',START_CHARGING:'Bắt đầu sạc',STOP_CHARGING:'Dừng sạc',REQUEST_SNAPSHOT:'Yêu cầu trạng thái',TELEMETRY_MEASURED:'Thông số đo',BATTERY_RETURNED:'Đã nhận pin',BATTERY_ISSUED:'Đã cấp pin',CHARGING_STARTED:'Sạc đã bắt đầu',CHARGING_STOPPED:'Sạc đã dừng',SNAPSHOT:'Ảnh trạng thái',HEARTBEAT:'Tín hiệu kết nối',COMMAND_ACCEPTED:'Đã nhận lệnh',COMMAND_SUCCEEDED:'Lệnh thành công',COMMAND_FAILED:'Lệnh thất bại',DOOR_STATE:'Trạng thái cửa',LOCK_STATE:'Trạng thái khóa',FAULT:'Sự cố'});
export const label = (value: unknown) => value == null ? '—' : labels[String(value)] ?? String(value);
export const theme = {background:'#edf2f9',surface:'#ffffff',primary:'#2c7be5',text:'#344050',muted:'#748194',success:'#00a86b',danger:'#e63757'};
export function distanceKm(from:{latitude:number;longitude:number},to:{latitude?:number|null;longitude?:number|null}) {
  if(to.latitude==null||to.longitude==null)return Infinity;
  const rad=(x:number)=>x*Math.PI/180;
  const dLat=rad(to.latitude-from.latitude),dLon=rad(to.longitude-from.longitude);
  const a=Math.sin(dLat/2)**2+Math.cos(rad(from.latitude))*Math.cos(rad(to.latitude))*Math.sin(dLon/2)**2;
  return 6371*2*Math.atan2(Math.sqrt(a),Math.sqrt(Math.max(0,1-a)));
}
export async function allPages<T>(request:<R>(path:string)=>Promise<R>,path:string):Promise<T[]> {
  const result:T[]=[];let page=1;
  for(;;){const data=await request<Page<T>>(`${path}${path.includes('?')?'&':'?'}page=${page}&pageSize=100`);result.push(...data.items);if(result.length>=data.totalCount)return result;if(!data.items.length)throw new Error('Danh sách đã thay đổi. Vui lòng tải lại.');page++;}
}
