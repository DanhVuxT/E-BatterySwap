import {test,expect} from '@playwright/test';
const web='http://127.0.0.1:18173',api='http://127.0.0.1:18180';
async function login(page,email=process.env.BootstrapAdmin__Email,password=process.env.BootstrapAdmin__Password){
 await page.goto(web+'/login');await page.getByLabel('Email',{exact:true}).fill(email);await page.getByLabel('Mật khẩu',{exact:true}).fill(password);await page.getByRole('button',{name:'Đăng nhập',exact:true}).click();await expect(page.locator('nav')).toBeVisible();
}
test('completion registration blocks seven characters and accepts eight with automatic email notice',async({page})=>{
 let posts=0;page.on('request',r=>{if(r.url().endsWith('/api/auth/register')&&r.method()==='POST')posts++;});
 await page.goto(web+'/login');await page.getByRole('button',{name:'Chưa có tài khoản? Đăng ký',exact:true}).click();
 await page.getByLabel('Họ và tên',{exact:true}).fill('Khách tám ký tự');await page.getByLabel('Email',{exact:true}).fill(`eight-${crypto.randomUUID()}@stage7.test`);
 const password=page.getByLabel('Mật khẩu',{exact:true});await password.fill('1234567');await page.getByRole('button',{name:'Đăng ký',exact:true}).click();expect(posts).toBe(0);
 await password.fill('12345678');await page.getByRole('button',{name:'Đăng ký',exact:true}).click();await expect(page.getByRole('heading',{name:/Xin chào/})).toBeVisible();expect(posts).toBe(1);await expect(page.getByText(/Email chưa xác minh/)).toBeVisible();
 for(const width of [1440,1024,390]){await page.setViewportSize({width,height:900});for(const path of ['/','/vehicles','/stations','/swaps','/account']){await page.goto(web+path);await expect(page.locator('nav')).toBeVisible();expect(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth)).toBe(true);}}
 await page.goto(web+'/batteries');await expect(page).toHaveURL(web+'/');
});
test('completion operator pages fit three widths and production deep links survive reload',async({page})=>{
 await login(page);
 for(const width of [1440,1024,390]){await page.setViewportSize({width,height:900});for(const path of ['/','/batteries','/stations','/handovers','/charging','/alerts','/commands','/events','/users']){
 await page.goto(web+path);await expect(page.locator('nav')).toBeVisible();await expect(page.locator('main h1,main h2').first()).toBeVisible();expect(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth),`${path} at ${width}`).toBe(true);
 }}
});
test('completion stale data survives 503 and 429, then 401 clears the session',async({page})=>{
 await login(page);await page.goto(web+'/batteries');await expect(page.getByText(/^Cập nhật:/)).toBeVisible();
 await page.route('**/api/batteries?**',r=>r.fulfill({status:503,contentType:'application/json',body:JSON.stringify({message:'API tạm mất kết nối'})}));
 await page.getByRole('button',{name:'Làm mới',exact:true}).click();await expect(page.getByText(/Dữ liệu cũ/)).toBeVisible({timeout:20000});await expect(page.locator('tbody tr').first()).toBeVisible();await page.unroute('**/api/batteries?**');
 let requests=0;await page.route('**/api/batteries?**',r=>{requests++;return r.fulfill({status:429,headers:{'Retry-After':'60'},contentType:'application/json',body:JSON.stringify({message:'Chờ quota'})});});
 await page.getByRole('button',{name:'Làm mới',exact:true}).click();await expect.poll(()=>requests).toBe(1);await page.waitForTimeout(1500);expect(requests).toBe(1);await page.unroute('**/api/batteries?**');
 await page.route('**/api/auth/me',r=>r.fulfill({status:401,contentType:'application/json',body:JSON.stringify({message:'Session expired'})}));await page.reload();await expect(page).toHaveURL(web+'/login');expect(await page.evaluate(()=>sessionStorage.getItem('ebs.token'))).toBeNull();
});
test('completion station distance filters and manual telemetry persist through Web',async({page,request})=>{
 const tag=crypto.randomUUID().slice(0,8);let r=await request.post(api+'/api/auth/login',{data:{email:process.env.BootstrapAdmin__Email,password:process.env.BootstrapAdmin__Password}});expect(r.status()).toBe(200);const headers={Authorization:`Bearer ${(await r.json()).data.accessToken}`};
 r=await request.post(api+'/api/stations',{headers,data:{stationCode:`FINAL-${tag}`,stationName:`Trạm cuối ${tag}`,address:'Local',qrIdentifier:`FINAL-QR-${tag}`,latitude:10,longitude:106}});expect(r.status()).toBe(201);
 r=await request.post(api+'/api/batteries',{headers,data:{serialNumber:`FINAL-${tag}`}});expect(r.status()).toBe(201);const battery=(await r.json()).data;
 await login(page);await page.goto(web+'/stations');await page.getByLabel('Tìm kiếm',{exact:true}).fill(tag);await page.getByRole('combobox',{name:/^Kết nối/}).selectOption('Offline');await page.getByRole('combobox',{name:/^Pin sẵn sàng/}).selectOption('false');await page.getByLabel('Vĩ độ tìm gần').fill('10');await page.getByLabel('Kinh độ tìm gần').fill('106');await page.getByLabel('Bán kính (km)').fill('1');await page.getByRole('button',{name:'Áp dụng tìm kiếm',exact:true}).click();await expect(page.getByRole('row').filter({hasText:`Trạm cuối ${tag}`})).toContainText('0.00');
 await page.goto(web+'/batteries');await page.getByLabel('Tìm kiếm',{exact:true}).fill(battery.serialNumber);await page.getByRole('button',{name:'Áp dụng tìm kiếm',exact:true}).click();await page.getByRole('row').filter({hasText:battery.serialNumber}).getByRole('button',{name:'Chi tiết',exact:true}).click();const dialog=page.getByRole('dialog');await dialog.getByLabel('SOC đo (%)').fill('45');await dialog.getByLabel('SOH đo (%)').fill('90');await dialog.getByLabel('Nhiệt độ đo (°C)').fill('25');await dialog.getByRole('button',{name:'Ghi thông số thủ công',exact:true}).click();await expect(dialog.getByText('Đã ghi nhận thông số thủ công.',{exact:true})).toBeVisible();r=await request.get(`${api}/api/batteries/${battery.batteryId}`,{headers});expect((await r.json()).data.soc).toBe(45);
});
