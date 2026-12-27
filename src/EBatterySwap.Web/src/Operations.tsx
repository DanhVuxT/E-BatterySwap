import {useDialogFocus} from './useDialogFocus';
import {useState,useRef} from 'react';
import {useQuery,useQueryClient} from '@tanstack/react-query';
import {User,label,ApiError} from '@ebs/shared';
type Request=<T>(path:string,options?:RequestInit)=>Promise<T>;
type Row=Record<string,unknown>;
type Field={key:string;name:string;type?:string;options?:string[];optional?:boolean;value?:string|number|null};
type Action={name:string;path:string;method:string;fields:Field[];extra?:Row};
function ActionForm({action,request,onClose}:{action:Action;request:Request;onClose:()=>void}){
 const [busy,setBusy]=useState(false),[error,setError]=useState('');const cache=useQueryClient();const pending=useRef<{key:string;body:string}|null>(null);const dialogRef=useDialogFocus(true,()=>{if(!busy)onClose();});
 return <div className="action-backdrop"><section ref={dialogRef} tabIndex={-1} role="dialog" aria-modal="true" aria-label={action.name} className="card action-dialog"><h2>{action.name}</h2><form onSubmit={async e=>{e.preventDefault();setBusy(true);setError('');const data=new FormData(e.currentTarget),body:Row={...action.extra};for(const field of action.fields){const value=data.get(field.key);body[field.key]=field.type==='number'?(value===''&&field.optional?null:Number(value)):value;}const serialized=JSON.stringify(body);if(pending.current&&pending.current.body!==serialized){setBusy(false);setError('Có yêu cầu chưa xác định kết quả. Thử lại với dữ liệu cũ hoặc kiểm tra kết quả trước.');return;}pending.current??={key:crypto.randomUUID(),body:serialized};try{await request(action.path,{method:action.method,body:serialized,headers:{'Idempotency-Key':pending.current.key}});await cache.invalidateQueries({queryKey:['table']});await cache.invalidateQueries({queryKey:['dashboard']});onClose();}catch(e){if(e instanceof ApiError&&[400,403,404,409,422].includes(e.status))pending.current=null;setError(e instanceof Error?e.message:'Không thực hiện được thao tác.');}finally{setBusy(false);}}}>{action.fields.map(f=><label key={f.key}>{f.name}{f.options?<select name={f.key} required={!f.optional} defaultValue={f.value??undefined}>{f.options.map(o=><option key={o} value={o}>{label(o)}</option>)}</select>:<input name={f.key} type={f.type??'text'} step={f.type==='number'?'any':undefined} defaultValue={f.value??undefined} required={!f.optional} maxLength={f.key==='password'?128:254} minLength={f.key==='password'?8:undefined}/>}</label>)}{error&&<p className="error" role="alert">{error}</p>}<div className="action-buttons"><button disabled={busy}>{busy?'Đang xử lý…':'Xác nhận'}</button><button disabled={busy} type="button" className="secondary" onClick={onClose}>Đóng</button></div></form></section></div>;
}
const reason:Field={key:'reason',name:'Lý do / ghi chú'};
export function CreateResource({path,request}:{path:string;request:Request}){
 const user=useQuery<User>({queryKey:['me'],queryFn:()=>request('/api/auth/me')});const [open,setOpen]=useState(false);if(user.data?.role!=='ADMIN')return null;
 let action:Action|undefined;
 if(path==='/api/batteries')action={name:'Thêm pin',path,method:'POST',fields:[{key:'serialNumber',name:'Số sê-ri'}]};
 if(path==='/api/stations')action={name:'Thêm trạm',path,method:'POST',extra:{latitude:null,longitude:null},fields:[{key:'stationCode',name:'Mã trạm'},{key:'stationName',name:'Tên trạm'},{key:'address',name:'Địa chỉ'},{key:'qrIdentifier',name:'Mã QR định danh (không chứa thông tin bí mật)'}]};
 if(path==='/api/users')action={name:'Tạo tài khoản nhân viên',path:'/api/users/staff',method:'POST',fields:[{key:'fullName',name:'Họ và tên'},{key:'email',name:'Email',type:'email'},{key:'password',name:'Mật khẩu ban đầu',type:'password'},{key:'phoneNumber',name:'Số điện thoại'}]};
 if(!action)return null;return <><button onClick={()=>setOpen(true)}>{action.name}</button>{open&&<ActionForm action={action} request={request} onClose={()=>setOpen(false)}/>}</>;
}
export function RowActions({path,row,request}:{path:string;row:Row;request:Request}){
 const user=useQuery<User>({queryKey:['me'],queryFn:()=>request('/api/auth/me')});const [action,setAction]=useState<Action|null>(null);
 if(!user.data||user.data.role==='CUSTOMER')return null;const admin=user.data.role==='ADMIN';const actions:Action[]=[];
 const status=(p:string,options:string[])=>actions.push({name:'Đổi trạng thái',path:p,method:'PATCH',fields:[{key:'status',name:'Trạng thái',options},reason]});
 if(path==='/api/batteries')status(`/api/batteries/${row.batteryId}/operational-status`,['Normal','Warning','Fault','Maintenance','Retired']);
 if(path==='/api/stations')status(`/api/stations/${row.stationId}/operational-status`,['Active','Inactive','Maintenance']);
 if(path==='/api/stations'&&admin)actions.push({name:'Sửa thông tin trạm',path:`/api/stations/${row.stationId}`,method:'PUT',fields:[{key:'stationName',name:'Tên trạm',value:String(row.stationName)},{key:'address',name:'Địa chỉ',value:String(row.address)},{key:'latitude',name:'Vĩ độ',type:'number',optional:true,value:row.latitude as number|null},{key:'longitude',name:'Kinh độ',type:'number',optional:true,value:row.longitude as number|null}]});
 if(path==='/api/batteries'&&['Storage','Maintenance'].includes(String(row.locationType)))actions.push({name:'Chuyển vị trí kho',path:`/api/batteries/${row.batteryId}/move-stored`,method:'POST',fields:[{key:'destination',name:'Vị trí mới',options:['Storage','Maintenance']},reason]});
 if(path==='/api/operations/vehicles')actions.push({name:'Đổi trạng thái',path:`/api/operations/vehicles/${row.vehicleId}/status`,method:'PATCH',fields:[{key:'status',name:'Trạng thái',options:['Active','Inactive']}]});
 if(path==='/api/users'&&admin&&row.role!=='ADMIN')actions.push({name:'Đổi trạng thái',path:`/api/users/${row.userId}/status`,method:'PATCH',fields:[{key:'status',name:'Trạng thái',options:['Active','Locked','Disabled']}]});
 if(path==='/api/alerts'){
   if(row.status==='Open')actions.push({name:'Tiếp nhận',path:`/api/alerts/${row.alertId}/acknowledge`,method:'POST',fields:[reason],extra:{version:row.version}});
   if(row.status!=='Resolved')actions.push({name:'Xác nhận đã xử lý',path:`/api/alerts/${row.alertId}/resolve`,method:'POST',fields:[reason],extra:{version:row.version}});
 }
 if(path==='/api/assignments'&&!row.endedAt)actions.push({name:'Xác nhận pin đã về kho',path:`/api/operations/assignments/${row.assignmentId}/return-to-storage`,method:'POST',fields:[reason]});
 if(path==='/api/charging-sessions'&&row.status==='Charging')actions.push({name:'Yêu cầu dừng sạc',path:`/api/charging-sessions/${row.chargingSessionId}/stop`,method:'POST',fields:[reason]});
 if(path==='/api/commands'&&['START_CHARGING','STOP_CHARGING'].includes(String(row.commandType))&&['Sent','Acknowledged','Succeeded','Failed','Timeout'].includes(String(row.status)))actions.push({name:'Đối soát sạc',path:`/api/charging-requests/${row.commandId}/reconcile`,method:'POST',fields:[]});
 if(path==='/api/commands'&&row.commandType==='REQUEST_SNAPSHOT')actions.push({name:'Yêu cầu lại snapshot',path:`/api/commands/${row.commandId}/retry`,method:'POST',fields:[]});
 return <><div className="action-buttons">{actions.map(a=><button key={a.name} className="secondary" onClick={()=>setAction(a)}>{a.name}</button>)}</div>{action&&<ActionForm action={action} request={request} onClose={()=>setAction(null)}/>}</>;
}
