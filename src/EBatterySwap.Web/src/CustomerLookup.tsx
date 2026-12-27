import {useState} from 'react';
import {useQuery} from '@tanstack/react-query';
import {Page} from '@ebs/shared';
type Contact={userId:number;fullName:string;email:string;phoneNumber?:string};
export function CustomerLookup({request,onSelect}:{request:<T>(path:string,options?:RequestInit)=>Promise<T>;onSelect:(id:number|null)=>void}){
 const [draft,setDraft]=useState(''),[search,setSearch]=useState<string|null>(null),[page,setPage]=useState(1);
 const q=useQuery({queryKey:['customer-contact',search,page],enabled:search!==null,queryFn:({signal})=>request<Page<Contact>>(`/api/operations/customers?search=${encodeURIComponent(search??'')}&page=${page}&pageSize=10`,{signal})});
 return <section className="card"><h2>Tra cứu khách hàng để bàn giao</h2><p className="muted">Thông tin liên hệ tối thiểu; quyền quản trị tài khoản vẫn dành cho ADMIN.</p>
 <form onSubmit={e=>{e.preventDefault();setPage(1);setSearch(draft.trim());}}><label>Tên, mã khách, email hoặc điện thoại<input value={draft} onChange={e=>setDraft(e.target.value)} maxLength={100}/></label><button>Tìm khách hàng</button></form>
 {q.error&&<p role="alert" className="error">{q.error.message}</p>}{q.isFetching&&<p role="status">Đang tải…</p>}
 {q.data?.items.map(c=><div className="card" key={c.userId}><strong>#{c.userId} · {c.fullName}</strong><p>{c.email} · {c.phoneNumber??'Chưa có điện thoại'}</p><button className="secondary" onClick={()=>onSelect(c.userId)}>Chọn khách #{c.userId}</button></div>)}
 {q.data&&!q.data.items.length&&<p>Không có khách phù hợp.</p>}
 {q.data&&<div className="pagination"><button className="secondary" disabled={page===1||q.isFetching} onClick={()=>setPage(p=>p-1)}>Khách trang trước</button><span>{q.data.totalCount} khách</span><button className="secondary" disabled={page*10>=q.data.totalCount||q.isFetching} onClick={()=>setPage(p=>p+1)}>Khách trang sau</button></div>}
 <button className="secondary" onClick={()=>onSelect(null)}>Hiện xe của tất cả khách</button></section>;
}
