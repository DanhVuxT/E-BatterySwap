import {useRef,useState} from 'react';
import {useQueryClient} from '@tanstack/react-query';
import {ApiError} from '@ebs/shared';
export function ManualTelemetryForm({batteryId,request}:{batteryId:number;request:<T>(path:string,options?:RequestInit)=>Promise<T>}){
 const initial=new Date(Date.now()-new Date().getTimezoneOffset()*60000).toISOString().slice(0,16);
 const [time,setTime]=useState(initial),[busy,setBusy]=useState(false),[error,setError]=useState(''),[message,setMessage]=useState('');
 const pending=useRef<{key:string;body:string}|null>(null),cache=useQueryClient();
 return <form onSubmit={async e=>{e.preventDefault();setBusy(true);setError('');setMessage('');try{const data=new FormData(e.currentTarget),optional=(key:string)=>data.get(key)===''?null:Number(data.get(key));const body=JSON.stringify({soc:Number(data.get('soc')),soh:optional('soh'),temperature:optional('temperature'),measuredAt:new Date(time).toISOString()});if(pending.current&&pending.current.body!==body)throw Error('Có yêu cầu chưa rõ kết quả. Thử lại dữ liệu cũ trước khi đổi thông số.');pending.current??={key:crypto.randomUUID(),body};await request(`/api/operations/batteries/${batteryId}/telemetry`,{method:'POST',body,headers:{'Idempotency-Key':pending.current.key}});pending.current=null;setMessage('Đã ghi nhận thông số thủ công.');await cache.invalidateQueries({queryKey:['details']});await cache.invalidateQueries({queryKey:['table']});}catch(e){if(e instanceof ApiError&&[400,403,404,409,422].includes(e.status))pending.current=null;setError(e instanceof Error?e.message:'Không ghi được thông số.');}finally{setBusy(false);}}}>
 <h3>Ghi thông số đo thủ công</h3><p className="muted">Lưu nguồn MANUAL và nhân viên thực hiện; không thay thế bằng chứng vị trí pin hoặc sự kiện trạm.</p>
 <label>SOC đo (%)<input name="soc" type="number" required min={0} max={100} step="any"/></label>
 <label>SOH đo (%)<input name="soh" type="number" min={0} max={100} step="any"/></label>
 <label>Nhiệt độ đo (°C)<input name="temperature" type="number" step="any"/></label>
 <label>Thời điểm đo (giờ địa phương)<input type="datetime-local" required value={time} onChange={e=>setTime(e.target.value)}/></label>
 {error&&<p role="alert" className="error">{error}</p>}{message&&<p role="status">{message}</p>}<button disabled={busy}>Ghi thông số thủ công</button></form>;
}
