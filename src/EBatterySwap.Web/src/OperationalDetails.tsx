import {useState} from 'react';
import {useQuery} from '@tanstack/react-query';
import {label,Page} from '@ebs/shared';
import {ResponsiveContainer,LineChart,Line,XAxis,YAxis,Tooltip,Legend} from 'recharts';
import {useDialogFocus} from './useDialogFocus';
type Row=Record<string,unknown>;
type Request=<T>(path:string,options?:RequestInit)=>Promise<T>;
export function OperationalDetails({path,row,request}:{path:string;row:Row;request:Request}){
 const [open,setOpen]=useState(false),ref=useDialogFocus(open,()=>setOpen(false));
 const charge=path==='/api/charging-sessions',command=path==='/api/commands',id=row[charge?'chargingSessionId':command?'commandId':'eventId'];
 const q=useQuery({queryKey:['operation-details',path,id],enabled:open,queryFn:()=>request<Row>(`${path}/${id}`),refetchInterval:open?5000:false});
 const telemetry=useQuery({queryKey:['charge-telemetry',id],enabled:open&&charge,queryFn:()=>request<Page<Row>>(`${path}/${id}/telemetry?pageSize=100`),refetchInterval:open?5000:false});
 const battery=useQuery({queryKey:['operation-battery',row.batteryId],enabled:open&&charge,queryFn:()=>request<Row>(`/api/batteries/${row.batteryId}`)});
 const fields=charge?[['status','Trạng thái'],['startedAt','Bắt đầu'],['endedAt','Kết thúc'],['startSoc','SOC đầu (%)'],['endSoc','SOC cuối (%)'],['stopReason','Lý do dừng']]:command?[['commandType','Loại lệnh'],['status','Trạng thái'],['stationId','ID trạm'],['slotId','ID ô'],['retryCount','Số lần giao lại'],['createdAt','Tạo lúc'],['sentAt','Gửi lúc'],['completedAt','Kết thúc']]:[['eventType','Loại sự kiện'],['processingStatus','Xử lý'],['stationId','ID trạm'],['slotId','ID ô'],['commandId','Mã lệnh'],['occurredAt','Xảy ra lúc'],['receivedAt','Nhận lúc'],['processedAt','Xử lý lúc'],['processingError','Lỗi xử lý']];
 const format=(key:string,value:unknown)=>value==null?'—':key.endsWith('At')?new Date(String(value)).toLocaleString('vi-VN'):label(value);
 return <><button className="secondary" onClick={()=>setOpen(true)}>Chi tiết</button>{open&&<div className="action-backdrop"><section ref={ref} tabIndex={-1} className="card action-dialog" style={{maxWidth:900}} role="dialog" aria-modal="true" aria-label="Chi tiết vận hành"><div className="section-head"><h2>{charge?'Phiên sạc':command?'Lệnh điều khiển':'Sự kiện trạm'} #{String(id)}</h2><button className="secondary" onClick={()=>setOpen(false)}>Đóng</button></div>{charge&&<p>Pin: {String(battery.data?.serialNumber??'Đang tải…')}</p>}{q.isPending&&<p role="status">Đang tải…</p>}{(q.error||telemetry.error||battery.error)&&<p role="alert" className="error">{q.error?.message||telemetry.error?.message||battery.error?.message}</p>}{q.data&&<dl className="record-details">{fields.map(([key,name])=><div key={key}><dt>{name}</dt><dd>{format(key,q.data[key])}</dd></div>)}</dl>}{charge&&<><h3>Thông số trong phiên sạc</h3>{telemetry.data?.items.length?<div style={{height:280}}><ResponsiveContainer><LineChart data={[...telemetry.data.items].reverse()}><XAxis dataKey="measuredAt" tickFormatter={x=>new Date(x).toLocaleTimeString('vi-VN')}/><YAxis/><Tooltip/><Legend/><Line dataKey="soc" name="SOC (%)" stroke="#2c7be5"/><Line dataKey="temperature" name="Nhiệt độ (°C)" stroke="#e63757"/></LineChart></ResponsiveContainer></div>:<p>Chưa có thông số trong khoảng thời gian của phiên.</p>}</>}</section></div>}</>;
}
