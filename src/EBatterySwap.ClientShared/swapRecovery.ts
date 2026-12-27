import type {Swap} from './index';

export interface SwapRequestBody {vehicleId:number;stationId:number;returnedBatteryIds:number[]}
export interface PendingSwapRequest {key:string;body:SwapRequestBody;storageKey:string}
type Store={getItemAsync:(key:string)=>Promise<string|null>;deleteItemAsync:(key:string)=>Promise<unknown>};
type Request=<T>(path:string)=>Promise<T>;
export function normalizedSwapBody(body:SwapRequestBody):SwapRequestBody {
 return {...body,returnedBatteryIds:[...body.returnedBatteryIds].sort((a,b)=>a-b)};
}

// Recovery is read-only: login/foreground never silently creates a new physical operation.
export async function recoverPendingSwaps(request:Request,store:Store,userId:number,vehicleIds:number[]) {
 const recovered:Swap[]=[],pending:PendingSwapRequest[]=[];
 for(const vehicleId of vehicleIds){
  const storageKey=`pending-swap-${userId}-${vehicleId}`,raw=await store.getItemAsync(storageKey);
  if(!raw)continue;
  const record=JSON.parse(raw) as {key?:string;body?:SwapRequestBody};
  if(typeof record.key!=='string'||!record.key.length||record.key.length>100||/\s/.test(record.key)||
     record.body?.vehicleId!==vehicleId||!Number.isSafeInteger(record.body.stationId)||record.body.stationId<=0||
     !Array.isArray(record.body.returnedBatteryIds)||record.body.returnedBatteryIds.length<1||record.body.returnedBatteryIds.length>2||
     record.body.returnedBatteryIds.some(id=>!Number.isSafeInteger(id)||id<=0)||new Set(record.body.returnedBatteryIds).size!==record.body.returnedBatteryIds.length)
   throw new Error('Thông tin yêu cầu đang chờ không hợp lệ. Liên hệ nhân viên để kiểm tra trước khi đổi pin tiếp.');
  try{
   const session=await request<Swap>(`/api/swaps/by-request?key=${encodeURIComponent(record.key)}`);
   if(session.vehicleId!==vehicleId||session.stationId!==record.body.stationId)throw new Error('Phiên khôi phục không khớp yêu cầu. Cần nhân viên kiểm tra.');
   await store.deleteItemAsync(storageKey);recovered.push(session);
  }catch(error){
   if((error as {status?:number})?.status!==404)throw error;
   pending.push({key:record.key,body:record.body,storageKey});
  }
 }
 return {recovered,pending};
}
