import {useState} from 'react';
import {useQuery} from '@tanstack/react-query';
import {Page,label} from '@ebs/shared';
import {RowActions} from './Operations';
type Row=Record<string,unknown>;
export function HandoverHistory({request}:{request:<T>(path:string,options?:RequestInit)=>Promise<T>}){
 const [filters,setFilters]=useState<Record<string,string>>({}),[page,setPage]=useState(1);
 const q=useQuery({queryKey:['table','handover-history',filters,page],queryFn:({signal})=>request<Page<Row>>(`/api/handovers?${new URLSearchParams({...filters,page:String(page),pageSize:'10'})}`,{signal})});
 return <section className="card"><h2>Lịch sử bàn giao ban đầu</h2><form className="table-filters" onSubmit={e=>{e.preventDefault();const data=new FormData(e.currentTarget);setPage(1);setFilters(Object.fromEntries([...data.entries()].filter(([,v])=>String(v).trim()).map(([k,v])=>[k,['from','to'].includes(k)?new Date(String(v)).toISOString():String(v)])));}}>
 {([['vehicleId','ID xe'],['batteryId','ID pin'],['customerId','ID khách'],['recordedByUserId','ID nhân viên ghi nhận']] as const).map(([key,title])=><label key={key}>{title}<input name={key} type="number" min={1}/></label>)}
 <label>Từ thời điểm<input name="from" type="datetime-local"/></label><label>Đến thời điểm<input name="to" type="datetime-local"/></label><button>Lọc bàn giao</button></form>
 {q.error&&<p role="alert" className="error">{q.error.message}</p>}{q.isFetching&&<p role="status">Đang cập nhật…</p>}
 <p className="muted">Chỉ xác nhận về kho khi nhân viên đã nhận lại pin thực tế. Backend tiếp tục kiểm tra phiên đang bận.</p>
 <div className="table-scroll"><table><thead><tr>{['Mã quyền','Pin','Xe','Ghi nhận','Nhân viên','Kết thúc','Thao tác'].map(x=><th key={x}>{x}</th>)}</tr></thead><tbody>{q.data?.items.map(a=><tr key={String(a.assignmentId)}><td>{String(a.assignmentId)}</td><td>{String(a.serialNumber??a.batteryId)}</td><td>{String(a.vehicleId)}</td><td>{new Date(String(a.assignedAt)).toLocaleString('vi-VN')}</td><td>{label(a.recordedByUserId)}</td><td>{a.endedAt?new Date(String(a.endedAt)).toLocaleString('vi-VN'):'Đang sử dụng'}</td><td><RowActions path="/api/assignments" row={a} request={request}/></td></tr>)}</tbody></table></div>
 {q.data&&!q.data.items.length&&<p>Không có bàn giao phù hợp.</p>}
 <div className="pagination"><button disabled={page===1||q.isFetching} onClick={()=>setPage(p=>p-1)}>Bàn giao trang trước</button><span>Trang {page} · {q.data?.totalCount??0} bản ghi</span><button disabled={!q.data||page*10>=q.data.totalCount||q.isFetching} onClick={()=>setPage(p=>p+1)}>Bàn giao trang sau</button></div>
 </section>;
}
