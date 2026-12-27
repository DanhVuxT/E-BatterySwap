import {test,expect} from '@playwright/test';
const web='http://127.0.0.1:18173',api='http://127.0.0.1:18180';
async function login(page,email,password){
 await page.goto(web+'/login');await page.getByLabel('Email',{exact:true}).fill(email);await page.getByLabel('Mật khẩu',{exact:true}).fill(password);await page.getByRole('button',{name:'Đăng nhập',exact:true}).click();
}
async function latestCode(request,email,excluded=new Set()){
 let result;
 await expect.poll(async()=>{
  const response=await request.get('http://127.0.0.1:18025/api/v1/messages');const list=await response.json();
  const item=list.messages?.find(m=>!excluded.has(m.ID)&&m.To.some(to=>to.Address.toLowerCase()===email.toLowerCase()));if(!item)return false;
  const detail=await request.get(`http://127.0.0.1:18025/api/v1/message/${item.ID}`);const message=await detail.json();
  result={id:item.ID,code:message.Text.match(/\b\d{8}\b/)?.[0]};return Boolean(result.code);
 },{timeout:20000}).toBe(true);return result;
}
test('customer registers, verifies email, changes and recovers password entirely through Web',async({page,request})=>{
 const tag=crypto.randomUUID(),email=`ui-${tag}@stage7.test`,password=`Initial!${tag}Aa`,changed=`Changed!${tag}Aa`,reset=`Reset!${tag}Aa`;
 await page.goto(web+'/login');await page.getByRole('button',{name:'Chưa có tài khoản? Đăng ký',exact:true}).click();
 await page.getByLabel('Họ và tên',{exact:true}).fill('Khách hàng tài khoản UI');await page.getByLabel('Email',{exact:true}).fill(email);await page.getByLabel('Mật khẩu',{exact:true}).fill(password);await page.getByRole('button',{name:'Đăng ký',exact:true}).click();
 await expect(page.getByRole('heading',{name:/Xin chào/})).toBeVisible();await page.locator('nav a[href="/account"]').click();
 await page.getByRole('button',{name:'Gửi mã xác minh',exact:true}).click();const verify=await latestCode(request,email);
 await page.getByLabel('Mã 8 chữ số',{exact:true}).fill(verify.code);await page.getByRole('button',{name:'Xác minh',exact:true}).click();await expect(page.getByText('✓ Email đã được xác minh.',{exact:true})).toBeVisible();
 await page.reload();await expect(page.getByText('✓ Email đã được xác minh.',{exact:true})).toBeVisible();
 const oldToken=await page.evaluate(()=>sessionStorage.getItem('ebs.token'));
 await page.getByLabel('Mật khẩu hiện tại',{exact:true}).fill(password);await page.getByLabel('Mật khẩu mới',{exact:true}).fill(changed);await page.getByLabel('Nhập lại mật khẩu mới',{exact:true}).fill(changed);await page.getByRole('button',{name:'Đổi mật khẩu',exact:true}).click();
 await expect(page.getByRole('button',{name:'Đăng nhập',exact:true})).toBeVisible();expect((await request.get(api+'/api/auth/me',{headers:{Authorization:`Bearer ${oldToken}`}})).status()).toBe(401);
 await login(page,email,changed);await expect(page.getByRole('heading',{name:/Xin chào/})).toBeVisible();await page.getByRole('button',{name:'Đăng xuất',exact:true}).click();
 await page.getByRole('button',{name:'Quên mật khẩu?',exact:true}).click();await expect(page).toHaveURL(web+'/recover');await expect(page.getByRole('heading',{name:'Quên mật khẩu',exact:true})).toBeVisible();await page.getByLabel('Email',{exact:true}).fill(email);await expect(page.getByLabel('Email',{exact:true})).toHaveValue(email);await page.getByRole('button',{name:'Gửi mã xác nhận',exact:true}).click();await expect(page.getByLabel('Mã 8 chữ số',{exact:true})).toBeVisible();
 const recovery=await latestCode(request,email,new Set([verify.id]));await page.getByLabel('Mã 8 chữ số',{exact:true}).fill(recovery.code);await page.getByLabel('Mật khẩu mới',{exact:true}).fill(reset);await page.getByLabel('Nhập lại mật khẩu',{exact:true}).fill(reset);await page.getByRole('button',{name:'Đặt lại mật khẩu',exact:true}).click();await expect(page.getByRole('heading',{name:'Đã đặt lại mật khẩu',exact:true})).toBeVisible();
 await login(page,email,reset);await expect(page.getByRole('heading',{name:/Xin chào/})).toBeVisible();
 expect((await request.post(api+'/api/auth/login',{data:{email,password:changed}})).status()).toBe(401);
});

test('Admin provisions Staff through Web; Staff has operational access and no user administration',async({page,request})=>{
 const tag=crypto.randomUUID(),email=`staff-ui-${tag}@stage7.test`,password=`Staff!${tag}Aa`;
 await login(page,process.env.BootstrapAdmin__Email,process.env.BootstrapAdmin__Password);await expect(page.getByRole('heading',{name:'Tổng quan vận hành',exact:true})).toBeVisible();
 await page.locator('nav a[href="/users"]').click();await page.getByRole('button',{name:'Tạo tài khoản nhân viên',exact:true}).click();const dialog=page.getByRole('dialog');
 await dialog.getByLabel('Họ và tên',{exact:true}).fill('Nhân viên UI');await dialog.getByLabel('Email',{exact:true}).fill(email);await dialog.getByLabel('Mật khẩu ban đầu',{exact:true}).fill(password);await dialog.getByLabel('Số điện thoại',{exact:true}).fill('0901234567');await dialog.getByRole('button',{name:'Xác nhận',exact:true}).click();await expect(dialog).toBeHidden();
 await page.getByRole('button',{name:'Đăng xuất',exact:true}).click();await login(page,email,password);await expect(page.getByRole('heading',{name:'Tổng quan vận hành',exact:true})).toBeVisible();
 await expect(page.locator('nav a[href="/users"]')).toHaveCount(0);await page.locator('nav a[href="/batteries"]').click();await expect(page.getByRole('heading',{name:'Quản lý pin',exact:true})).toBeVisible();await expect(page.getByRole('button',{name:'Thêm pin',exact:true})).toHaveCount(0);
 const token=await page.evaluate(()=>sessionStorage.getItem('ebs.token'));expect((await request.get(api+'/api/users',{headers:{Authorization:`Bearer ${token}`}})).status()).toBe(403);
 await page.reload();await expect(page.getByRole('heading',{name:'Quản lý pin',exact:true})).toBeVisible();
});
