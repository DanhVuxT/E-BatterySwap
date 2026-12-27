import {test,expect} from '@playwright/test';
import {readFile} from 'node:fs/promises';
const api='http://127.0.0.1:18180',web='http://127.0.0.1:18173',sim='http://127.0.0.1:18150';
const fixture=async(count=1)=>JSON.parse(await readFile(`.stage7/${process.env.STAGE7_RUN_ID}/browser-fixture.json`,'utf8')).find(f=>f.count===count);
test('login and recovery have no horizontal overflow at desktop and mobile widths',async({page})=>{
 for(const width of [1440,1024,390]){await page.setViewportSize({width,height:900});for(const path of ['/login','/recover']){await page.goto(web+path);expect(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth)).toBe(true);await expect(page.getByLabel('Email',{exact:true})).toBeVisible();}}
});
test('admin creates inventory and station slot through Web; reload preserves data',async({page})=>{
 async function findInPages(text){const prev=page.getByRole('button',{name:'Trước',exact:true});while(await prev.isEnabled()){await prev.click();await expect(page.getByRole('button',{name:'Sau',exact:true})).toBeVisible();}for(let i=0;i<30;i++){const target=page.getByText(text,{exact:true});try{await expect(target).toBeVisible({timeout:1000});return;}catch{}const next=page.getByRole('button',{name:'Sau',exact:true});await expect(next).toBeEnabled();await next.click();}throw Error('Created resource not found across pages');}
 const tag=crypto.randomUUID().slice(0,8).toUpperCase(),serial=`A0-UI-${tag}`,name=`Trạm UI ${tag}`;
 await page.goto(web);await page.getByLabel('Email',{exact:true}).fill(process.env.BootstrapAdmin__Email);await page.getByLabel('Mật khẩu',{exact:true}).fill(process.env.BootstrapAdmin__Password);await page.getByRole('button',{name:'Đăng nhập',exact:true}).click();await expect(page.getByRole('heading',{name:'Tổng quan vận hành',exact:true})).toBeVisible();
 await page.locator('nav a[href="/batteries"]').click();await page.getByRole('button',{name:'Thêm pin',exact:true}).click();let dialog=page.getByRole('dialog');await dialog.getByLabel('Số sê-ri',{exact:true}).fill(serial);await dialog.getByRole('button',{name:'Xác nhận',exact:true}).click();await expect(dialog).toBeHidden();await findInPages(serial);await page.reload();await findInPages(serial);
 await page.locator('nav a[href="/stations"]').click();await page.getByRole('button',{name:'Thêm trạm',exact:true}).click();dialog=page.getByRole('dialog');await dialog.getByLabel('Mã trạm',{exact:true}).fill(`A0-${tag}`);await dialog.getByLabel('Tên trạm',{exact:true}).fill(name);await dialog.getByLabel('Địa chỉ',{exact:true}).fill('Địa chỉ kiểm thử riêng');await dialog.getByLabel(/Mã QR định danh/).fill(`UI-${tag}`);await dialog.getByRole('button',{name:'Xác nhận',exact:true}).click();await expect(dialog).toBeHidden();await findInPages(name);await page.getByRole('row').filter({hasText:name}).getByRole('button',{name:'Chi tiết',exact:true}).click();dialog=page.getByRole('dialog');await expect(dialog.locator('.station-qr svg')).toBeVisible();await dialog.getByLabel('Số thứ tự ô mới',{exact:true}).fill('1');await dialog.getByRole('button',{name:'Thêm ô chứa',exact:true}).click();await expect(dialog.getByText('Ô 1',{exact:true})).toBeVisible();await dialog.getByRole('button',{name:'Đóng',exact:true}).click();await page.reload();await findInPages(name);
});
test('customer Web persists profile, shows own vehicle and logs out against deployed API',async({page})=>{
 const f=await fixture();await page.goto(web);await page.getByLabel('Email',{exact:true}).fill(f.customer.email);await page.getByLabel('Mật khẩu',{exact:true}).fill(f.customer.password);await page.getByRole('button',{name:'Đăng nhập',exact:true}).click();await expect(page.getByRole('heading',{name:/Xin chào/})).toBeVisible();
 await page.getByRole('link',{name:/Phương tiện/}).click();await expect(page.getByText(f.vehicle.licensePlate,{exact:true})).toBeVisible();
 await page.getByRole('link',{name:/Tài khoản/}).click();await page.getByLabel('Họ và tên',{exact:true}).fill('Khách hàng kiểm thử trình duyệt');await page.getByRole('button',{name:'Lưu thay đổi',exact:true}).click();await expect(page.getByText('Đã lưu thông tin.',{exact:true})).toBeVisible();await page.reload();await expect(page.getByLabel('Họ và tên',{exact:true})).toHaveValue('Khách hàng kiểm thử trình duyệt');
 await page.getByRole('button',{name:'Đăng xuất',exact:true}).click();await expect(page.getByRole('button',{name:'Đăng nhập',exact:true})).toBeVisible();
});
for(const count of [1,2])test(`real Simulator browser exchanges ${count} batteries; Web history observes the result`,async({page,request,context})=>{
 test.setTimeout(180000);
 const f=await fixture(count);await page.goto(sim);await page.locator('details.setup > summary').click();await page.locator('input[value=backend]').check();await page.locator('#apiUrl').fill(api);await page.locator('#keyId').fill(f.headers['X-Station-Key-Id']);await page.locator('#secret').fill(f.headers['X-Station-Secret']);await page.locator('#configFile').setInputFiles({name:'station.json',mimeType:'application/json',buffer:Buffer.from(JSON.stringify(f.config))});await page.locator('#runBtn').click();await expect(page.locator('#connectionBadge')).toContainText('Online');
 await expect.poll(async()=>{const r=await request.get(`${api}/api/stations/${f.station.stationId}`,{headers:{Authorization:`Bearer ${f.customer.token}`}});return(await r.json()).data.availableBatteryCount;}).toBe(count);
 const created=await request.post(api+'/api/swaps',{headers:{Authorization:`Bearer ${f.customer.token}`,'Idempotency-Key':crypto.randomUUID()},data:{vehicleId:f.vehicle.vehicleId,stationId:f.station.stationId,returnedBatteryIds:f.returned.map(b=>b.batteryId)}});expect(created.status()).toBe(202);const session=(await created.json()).data;
 const auth={Authorization:`Bearer ${f.customer.token}`};
 for(let i=0;i<count;i++)for(const [slot,battery] of [[f.slots[i],f.returned[i]],[f.slots[count+i],f.issued[i]]]){
  await page.locator(`[data-slot-id="${slot.slotId}"]`).click();await page.locator('#serial').fill(battery.serialNumber);
  // Only use exposed UI controls; the driver never writes Simulator state or sends physical events.
  for(let step=0;step<12;step++){
   try{await expect(page.locator('#nextBtn')).toBeEnabled({timeout:20000});}catch{throw Error(`Simulator UI stalled: ${await page.locator('#log').innerText()}`);}
   const caption=await page.locator('#nextBtn').innerText();
   if(/Chờ/.test(caption)){await expect(page.locator('#nextBtn')).not.toHaveText(caption,{timeout:20000});continue;}
   await page.locator('#nextBtn').click();
   if(/Khóa/.test(caption))break;
  }
 }
 await expect.poll(async()=>{const r=await request.get(`${api}/api/swaps/${session.swapSessionId}`,{headers:auth});return(await r.json()).data.status;},{timeout:30000}).toBe('Completed');
 const assignments=await request.get(`${api}/api/vehicles/${f.vehicle.vehicleId}/assignments?pageSize=100`,{headers:auth});expect((await assignments.json()).data.items.filter(x=>!x.endedAt).map(x=>x.batteryId).sort()).toEqual(f.issued.map(x=>x.batteryId).sort());
 if(count===2){
  await page.locator('#offlineBtn').click();
  await expect.poll(async()=>{const r=await request.get(`${api}/api/stations/${f.station.stationId}`,{headers:auth});return(await r.json()).data.connectionStatus;},{timeout:65000}).toBe('Offline');
  await page.locator('#offlineBtn').click();
  await expect.poll(async()=>{const r=await request.get(`${api}/api/stations/${f.station.stationId}`,{headers:auth});return(await r.json()).data.connectionStatus;}).toBe('Online');
 }
 await page.locator('#runBtn').click();
 const observer=await context.newPage();await observer.goto(web);await observer.getByLabel('Email',{exact:true}).fill(f.customer.email);await observer.getByLabel('Mật khẩu',{exact:true}).fill(f.customer.password);await observer.getByRole('button',{name:'Đăng nhập',exact:true}).click();await observer.getByRole('link',{name:/Lịch sử đổi pin/}).click();await expect(observer.getByText('Hoàn tất',{exact:true})).toBeVisible();
});
