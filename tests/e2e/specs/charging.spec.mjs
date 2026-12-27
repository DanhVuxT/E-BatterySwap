import {test,expect} from '@playwright/test';
import {readFile} from 'node:fs/promises';
const api='http://127.0.0.1:18180',web='http://127.0.0.1:18173',sim='http://127.0.0.1:18150';
for(const fault of [false,true])test(`Web charging with real Simulator ${fault?'fault interruption':'operator start and stop'}`,async({page,context,request})=>{
 const f=JSON.parse(await readFile(`.stage7/${process.env.STAGE7_RUN_ID}/browser-fixture.json`,'utf8')).find(f=>f.scenario===(fault?'charge-fault-ui':'charge-ui'));
 const login=await request.post(api+'/api/auth/login',{data:{email:process.env.BootstrapAdmin__Email,password:process.env.BootstrapAdmin__Password}});expect(login.status()).toBe(200);const headers={Authorization:`Bearer ${(await login.json()).data.accessToken}`};
 await page.goto(sim);await page.locator('details.setup > summary').click();await page.locator('input[value=backend]').check();await page.locator('#apiUrl').fill(api);await page.locator('#keyId').fill(f.headers['X-Station-Key-Id']);await page.locator('#secret').fill(f.headers['X-Station-Secret']);await page.locator('#configFile').setInputFiles({name:'station.json',mimeType:'application/json',buffer:Buffer.from(JSON.stringify(f.config))});await page.locator('#runBtn').click();await expect(page.locator('#connectionBadge')).toContainText('Online');await page.locator(`[data-slot-id="${f.slots[1].slotId}"]`).click();
 await expect.poll(async()=>{const r=await request.get(`${api}/api/batteries/${f.issued[0].batteryId}`,{headers});return(await r.json()).data.soc;}).toBe(60);
 const operator=await context.newPage();await operator.goto(web+'/login');await operator.getByLabel('Email',{exact:true}).fill(process.env.BootstrapAdmin__Email);await operator.getByLabel('Mật khẩu',{exact:true}).fill(process.env.BootstrapAdmin__Password);await operator.getByRole('button',{name:'Đăng nhập',exact:true}).click();await operator.locator('nav a[href="/charging"]').click();await operator.getByRole('combobox',{name:/^Pin trong trạm/}).selectOption(String(f.issued[0].batteryId));await operator.getByRole('button',{name:'Yêu cầu sạc',exact:true}).click();await expect(operator.getByText('Đã tiếp nhận yêu cầu. Theo dõi phiên sạc để biết kết quả.',{exact:true})).toBeVisible();
 let charge;async function readCharge(){const r=await request.get(api+'/api/charging-sessions?pageSize=100',{headers});charge=(await r.json()).data.items.find(x=>x.batteryId===f.issued[0].batteryId);return charge?.status;}
 await expect.poll(readCharge,{timeout:20000}).toBe('Charging');await expect(page.locator('#chargeState')).toHaveText('Đang sạc');
 if(fault){await page.locator('details.faults > summary').click();await page.locator('#doorFaultBtn').click();}
 else{
  const row=operator.locator('tbody tr').filter({has:operator.locator('td:first-child').filter({hasText:new RegExp(`^${charge.chargingSessionId}$`)})});
  await row.getByRole('button',{name:'Yêu cầu dừng sạc',exact:true}).click();const dialog=operator.getByRole('dialog');await dialog.getByLabel('Lý do / ghi chú',{exact:true}).fill('Nhân viên dừng sạc từ Web');await dialog.getByRole('button',{name:'Xác nhận',exact:true}).click();await expect(dialog).toBeHidden();
 }
 await expect.poll(readCharge,{timeout:25000}).toBe(fault?'Interrupted':'Completed');await expect(page.locator('#chargeState')).toHaveText('Dừng');
 await operator.reload();const row=operator.locator('tbody tr').filter({has:operator.locator('td:first-child').filter({hasText:new RegExp(`^${charge.chargingSessionId}$`)})});await row.getByRole('button',{name:'Chi tiết',exact:true}).click();const dialog=operator.getByRole('dialog');await expect(dialog.getByText(`Pin: ${f.issued[0].serialNumber}`,{exact:true})).toBeVisible();await expect(dialog.getByRole('heading',{name:'Thông số trong phiên sạc',exact:true})).toBeVisible();
 await dialog.getByRole('button',{name:'Đóng',exact:true}).click();await page.locator('#runBtn').click();
});

test('keyboard focus remains in modal and Escape restores the triggering control',async({page})=>{
 await page.goto(web+'/login');await page.getByLabel('Email',{exact:true}).fill(process.env.BootstrapAdmin__Email);await page.getByLabel('Mật khẩu',{exact:true}).fill(process.env.BootstrapAdmin__Password);await page.getByRole('button',{name:'Đăng nhập',exact:true}).click();await page.locator('nav a[href="/batteries"]').click();const trigger=page.getByRole('button',{name:'Thêm pin',exact:true});await trigger.click();
 const dialog=page.getByRole('dialog');await expect(dialog.getByLabel('Số sê-ri',{exact:true})).toBeFocused();
 for(let i=0;i<7;i++){await page.keyboard.press('Tab');expect(await dialog.evaluate(el=>el.contains(document.activeElement))).toBe(true);}
 await page.keyboard.press('Escape');await expect(dialog).toBeHidden();await expect(trigger).toBeFocused();
});
