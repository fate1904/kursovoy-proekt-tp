// End-to-end browser check of the local application, with a separate test dataset.
const {chromium}=require('playwright');
const fs=require('fs');const path=require('path');const {spawn}=require('child_process');
const root=path.resolve(__dirname,'..');const output=path.join(root,'artifacts/web-screens');fs.mkdirSync(output,{recursive:true});
const data=path.join(output,'browser-test-data.json');if(fs.existsSync(data))fs.unlinkSync(data);
const server=spawn('dotnet',['Airport.Web.dll','--urls','http://127.0.0.1:5083'],{cwd:path.join(root,'artifacts/web'),env:{...process.env,DataPath:data},windowsHide:true,stdio:'ignore'});
(async()=>{
 let browser;
 try {
  for(let i=0;i<60;i++){try{if((await fetch('http://127.0.0.1:5083/login')).status===200)break;}catch{}await new Promise(r=>setTimeout(r,150));}
  browser=await chromium.launch({executablePath:'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe',headless:true});
  const page=await browser.newPage({viewport:{width:1280,height:900},locale:'ru-RU'});const errors=[];page.on('pageerror',e=>errors.push(e.message));
  const access=fs.readFileSync(path.join(output,'initial-access.txt'),'utf8');const credentials=Object.fromEntries([...access.matchAll(/: (\w+) \/ ([^\r\n]+)/g)].map(m=>[m[1],m[2]]));
  async function login(role){await page.goto('http://127.0.0.1:5083/login');await page.getByLabel('Логин',{exact:true}).fill(role);await page.getByLabel('Пароль',{exact:true}).fill(credentials[role]);await page.getByRole('button',{name:'Войти',exact:true}).click();}
  async function logout(){await page.getByRole('button',{name:'Выйти',exact:true}).click();}
  await page.goto('http://127.0.0.1:5083/login');await page.screenshot({path:path.join(output,'login.png')});
  await login('dispatcher');await page.screenshot({path:path.join(output,'flights.png')});await page.getByRole('link',{name:'Самолёты',exact:true}).click();if(await page.getByRole('button',{name:'Сохранить самолёт'}).count())throw new Error('Dispatcher can edit planes');await logout();
  await login('cashier');await page.getByLabel('Место (необязательно)',{exact:true}).fill('');await page.getByRole('button',{name:'Оформить билет',exact:true}).click();await page.screenshot({path:path.join(output,'tickets.png')});await logout();
  await login('registrar');await page.getByLabel('Документ пассажира',{exact:true}).fill('WRONG');await page.getByRole('button',{name:'Подтвердить регистрацию'}).click();if(!await page.getByRole('alert').count())throw new Error('Missing validation');await page.getByLabel('Документ пассажира',{exact:true}).fill('4500123456');await page.getByLabel('Вес багажа, кг').fill('20');await page.getByLabel('Количество мест багажа').fill('1');await page.getByRole('button',{name:'Подтвердить регистрацию'}).click();await page.screenshot({path:path.join(output,'registrations.png')});await page.getByRole('link',{name:'Билеты',exact:true}).click();if(await page.getByRole('button',{name:'Отменить',exact:true}).count())throw new Error('Registrar can cancel');await page.screenshot({path:path.join(output,'tickets-registered.png')});await logout();
  await login('technician');await page.getByRole('link',{name:'Техническое обслуживание',exact:true}).click();await page.screenshot({path:path.join(output,'maintenance.png')});await logout();
  await login('admin');await page.screenshot({path:path.join(output,'references.png')});await page.setViewportSize({width:390,height:844});if(await page.evaluate(()=>document.documentElement.scrollWidth>window.innerWidth))throw new Error('Mobile overflow');await page.screenshot({path:path.join(output,'mobile.png'),fullPage:true});
  if(errors.length)throw new Error(errors.join('\n'));fs.writeFileSync(path.join(output,'result.json'),JSON.stringify({result:'Passed',roles:5},null,2));console.log('PASS: five roles and browser workflow');
 } finally {if(browser)await browser.close();server.kill();}
})().catch(e=>{console.error(e);process.exitCode=1;});
