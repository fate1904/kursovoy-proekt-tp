"""End-to-end HTTP tests of login, role permissions and persistent workflows."""
from pathlib import Path
import http.cookiejar,html,json,os,re,socket,subprocess,tempfile,time
from datetime import datetime,timedelta
from urllib.request import build_opener,HTTPCookieProcessor,HTTPRedirectHandler,Request
from urllib.parse import urlencode,unquote
from urllib.error import HTTPError,URLError
ROOT=Path(__file__).resolve().parents[1];DLL=ROOT/'artifacts/web/Airport.Web.dll';checks=[]
class NoRedirect(HTTPRedirectHandler):
    def redirect_request(self,*args,**kwargs):return None
class Client:
    def __init__(self,base):self.base=base;self.cookies=http.cookiejar.CookieJar();self.opener=build_opener(HTTPCookieProcessor(self.cookies),NoRedirect())
    def request(self,path,fields=None):
        try:
            r=self.opener.open(Request(self.base+path,data=urlencode(fields).encode() if fields is not None else None),timeout=5)
            return r.status,html.unescape(r.read().decode()),r.headers
        except HTTPError as e:return e.code,html.unescape(e.read().decode()),e.headers
    def token(self,page):return re.search(r'name="__RequestVerificationToken"[^>]*value="([^"]+)"',self.request(page)[1]).group(1)
    def login(self,user,password):return self.request('/login',{'__RequestVerificationToken':self.token('/login'),'login':user,'password':password})
    def post(self,section,operation,**fields):return self.request('/operate',{'__RequestVerificationToken':self.token('/'+section),'section':section,'operation':operation,**fields})
def check(name,condition):
    if not condition:raise AssertionError(name)
    checks.append({'name':name,'result':'Passed'})
def denied(result):return result[0]==403 or result[0]==302 and '/access-denied' in result[2].get('Location','')
with tempfile.TemporaryDirectory(prefix='airport-role-tests-') as temp:
    data=Path(temp)/'airport.json'
    with socket.socket() as sock:sock.bind(('127.0.0.1',0));port=sock.getsockname()[1]
    base=f'http://127.0.0.1:{port}';env={**os.environ,'DataPath':str(data)}
    log=open(Path(temp)/'server.log','w',encoding='utf-8')
    def start():return subprocess.Popen(['dotnet',str(DLL),'--urls',base],cwd=DLL.parent,env=env,stdout=log,stderr=log)
    server=start();anonymous=Client(base)
    def ready():
        for _ in range(90):
            try:
                if anonymous.request('/login')[0]==200:return
            except (URLError,TimeoutError,ConnectionError):pass
            if server.poll() is not None:raise RuntimeError('Server exited')
            time.sleep(.15)
        raise RuntimeError('Server did not start')
    try:
        ready();credentials=dict(re.findall(r': (\w+) / ([^\r\n]+)',(Path(temp)/'initial-access.txt').read_text(encoding='utf-8')))
        check('Five provisioned staff accounts',len(credentials)==5)
        check('Anonymous request redirects to login',anonymous.request('/flights')[0]==302)
        check('Wrong password rejected',anonymous.login('dispatcher','wrong')[0]==400)
        check('CSS public',anonymous.request('/site.css')[0]==200)
        allowed={'dispatcher':{'flights','airplanes'},'cashier':{'flights','passengers','tickets'},'registrar':{'flights','tickets','registrations'},'technician':{'airplanes','maintenance'},'admin':{'references'}}
        operations={'save-flight':'dispatcher','delete-flight':'dispatcher','save-passenger':'cashier','delete-passenger':'cashier','issue-ticket':'cashier','change-ticket':'cashier','cancel-ticket':'cashier','register':'registrar','save-airplane':'technician','delete-airplane':'technician','save-maintenance':'technician','delete-maintenance':'technician','save-airport':'admin','delete-airport':'admin','save-airline':'admin','delete-airline':'admin'}
        section_for={'dispatcher':'flights','cashier':'tickets','registrar':'registrations','technician':'airplanes','admin':'references'}
        clients={}
        for role,password in credentials.items():
            c=Client(base);clients[role]=c;check('Login '+role,c.login(role,password)[0]==302)
            for section in ['flights','passengers','tickets','registrations','airplanes','references','maintenance']:
                r=c.request('/'+section);check(f'GET permission {role}/{section}',r[0]==200 if section in allowed[role] else denied(r))
            home=section_for[role];token=c.token('/'+home)
            for op,owner in operations.items():
                if owner==role:continue
                before=data.read_bytes();r=c.request('/operate',{'__RequestVerificationToken':token,'section':('passengers' if 'passenger' in op else 'maintenance' if 'maintenance' in op else 'references' if 'airport' in op or 'airline' in op else 'airplanes' if 'airplane' in op else 'registrations' if op=='register' else 'flights' if 'flight' in op else 'tickets'),'operation':op,'Id':7})
                check(f'Forged POST blocked {role}/{op}',denied(r) and data.read_bytes()==before)
        d=clients['dispatcher'];c=clients['cashier'];r=clients['registrar'];t=clients['technician'];a=clients['admin']
        check('No edit link for dispatcher planes','save-airplane' not in d.request('/airplanes')[1])
        check('Read-only schedule for cashier','save-flight' not in c.request('/flights')[1])
        check('Read-only tickets for registrar','cancel-ticket' not in r.request('/tickets')[1] and 'issue-ticket' not in r.request('/tickets')[1])
        check('Read-only edit query blocked',denied(c.request('/flights?edit=7')))
        check('Antiforgery required',c.request('/operate',{'section':'passengers','operation':'save-passenger'})[0]==400)
        check('Cashier creates passenger',c.post('passengers','save-passenger',FullName='<script>alert(1)</script>',Passport='WEB-001',Contact='test@example.test')[0]==302)
        raw=c.opener.open(base+'/passengers').read().decode();check('Output encoding','&lt;script&gt;' in raw)
        state=json.loads(data.read_text());person=next(p for p in state['Passengers'] if p['Passport']=='WEB-001')
        check('Cashier issues ticket',c.post('tickets','issue-ticket',FlightId=7,PassengerId=person['Id'],Seat=12,Class=0)[0]==302)
        ticket=json.loads(data.read_text())['Tickets'][0]
        check('Wrong document rejected',r.post('registrations','register',TicketId=ticket['Id'],Passport='WRONG')[0]==400)
        check('Registrar registers',r.post('registrations','register',TicketId=ticket['Id'],Passport='WEB-001')[0]==302)
        registration=json.loads(data.read_text())['Registrations'][0];url=f"/boarding-pass/{registration['Id']}"
        pass_result=r.request(url+'?download=true');check('Registrar downloads pass',pass_result[0]==200 and 'attachment' in pass_result[2].get('Content-Disposition','') and 'УЧЕБ' not in pass_result[1])
        check('Cashier cannot download pass',denied(c.request(url)))
        check('Cashier cancels ticket',c.post('tickets','cancel-ticket',Id=ticket['Id'])[0]==302)
        check('Cancelled pass unavailable',r.request(url)[0]==404)
        check('Admin creates airport',a.post('references','save-airport',Name='Новый аэропорт',Iata='AAA',City='Город')[0]==302)
        airport=next(x for x in json.loads(data.read_text())['Airports'] if x['Iata']=='AAA')
        check('Admin edits airport',a.post('references','save-airport',Id=airport['Id'],Name='Изменённый аэропорт',Iata='AAA',City='Город')[0]==302)
        check('Admin deletes airport',a.post('references','delete-airport',Id=airport['Id'])[0]==302)
        maintenance_start=datetime.now()+timedelta(days=5);end=maintenance_start+timedelta(hours=2)
        check('Technician schedules maintenance',t.post('maintenance','save-maintenance',AirplaneId=6,Departure=maintenance_start.strftime('%Y-%m-%dT%H:%M'),Arrival=end.strftime('%Y-%m-%dT%H:%M'),Type='Проверка',Status=0)[0]==302)
        availability=d.post('airplanes','availability',AirplaneId=6,Departure=maintenance_start.strftime('%Y-%m-%dT%H:%M'),Arrival=end.strftime('%Y-%m-%dT%H:%M'))
        check('Maintenance blocks availability','занят' in unquote(availability[2].get('Location','')))
        for role,client in clients.items():
            page=client.request('/'+section_for[role])[1].lower()
            check('No version or study labels '+role,not any(x in page for x in ['учебн','веб-версия','курсовой проект','следующий этап']))
        staff=(Path(temp)/'staff.json').read_text();check('Passwords hashed',all(p not in staff for p in credentials.values()))
        check('Credential file not public',anonymous.request('/data/initial-access.txt')[0]==404)
        check('Logout',c.request('/logout',{'__RequestVerificationToken':c.token('/tickets')})[0]==302 and c.request('/tickets')[0]==302)
        server.terminate();server.wait(timeout=10);server=start();ready();check('Data persists after restart',json.loads(data.read_text())['Tickets'][0]['Status']=='Cancelled')
        (ROOT/'artifacts/web-tests.json').write_text(json.dumps({'passed':len(checks),'failed':0,'checks':checks},ensure_ascii=False,indent=2),encoding='utf-8');print(f'PASS: {len(checks)} web and role checks')
    finally:server.terminate();server.wait(timeout=10);log.close()
