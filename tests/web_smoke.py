"""End-to-end HTTP tests of login, role permissions and persistent workflows."""
from pathlib import Path
import http.cookiejar
import html
import json
import os
import re
import socket
import subprocess
import tempfile
import time
from datetime import datetime, timedelta
from urllib.request import build_opener, HTTPCookieProcessor, HTTPRedirectHandler, Request
from urllib.parse import urlencode, unquote
from urllib.error import HTTPError, URLError
ROOT = Path(__file__).resolve().parents[1]
DLL = ROOT/'artifacts/web/Airport.Web.dll'
checks = []


class NoRedirect(HTTPRedirectHandler):

    def redirect_request(self, *args, **kwargs):
        return None


class Client:
    def __init__(self, base):
        self.base = base
        self.cookies = http.cookiejar.CookieJar()
        self.opener = build_opener(HTTPCookieProcessor(self.cookies), NoRedirect())

    def request(self, path, fields=None):
        try:
            r = self.opener.open(
                Request(self.base + path, data=urlencode(fields).encode() if fields is not None else None),
                timeout=5
            )
            return r.status, html.unescape(r.read().decode()), r.headers
        except HTTPError as e:
            return e.code, html.unescape(e.read().decode()), e.headers

    def token(self, page):
        return re.search(r'name="__RequestVerificationToken"[^>]*value="([^"]+)"', self.request(page)[1]).group(1)

    def login(self, user, password):
        return self.request(
            '/login',
            {'__RequestVerificationToken': self.token('/login'), 'login': user, 'password': password}
        )

    def post(self, section, operation, **fields):
        return self.request(
            '/operate',
            {
                '__RequestVerificationToken': self.token('/' + section),
                'section': section,
                'operation': operation,
                **fields
            }
        )


def check(name, condition):
    if not condition:
        raise AssertionError(name)
    checks.append({'name': name, 'result': 'Passed'})


def denied(result):
    return result[0] == 403 or result[0] == 302 and '/access-denied' in result[2].get('Location', '')


with tempfile.TemporaryDirectory(prefix='airport-role-tests-') as temp:
    data = Path(temp)/'airport.json'
    with socket.socket() as sock:
        sock.bind(('127.0.0.1', 0))
        port = sock.getsockname()[1]
    base = f'http://127.0.0.1:{port}'
    env = {**os.environ, 'ASPNETCORE_ENVIRONMENT': 'Testing', 'DOTNET_ENVIRONMENT': 'Testing', 'DataPath': str(data)}
    log = open(Path(temp)/'server.log', 'w', encoding='utf-8')

    def start():
        return subprocess.Popen(['dotnet', str(DLL), '--urls', base], cwd=DLL.parent, env=env, stdout=log, stderr=log)
    server = start()
    anonymous = Client(base)

    def ready():
        for _ in range(90):
            try:
                if anonymous.request('/login')[0] == 200:
                    return
            except (URLError, TimeoutError, ConnectionError):
                pass
            if server.poll() is not None:
                raise RuntimeError('Server exited')
            time.sleep(.15)
        raise RuntimeError('Server did not start')
    try:
        ready()
        credentials = dict(re.findall(
            r': (\w+) / ([^\r\n]+)',
            (Path(temp)/'initial-access.txt').read_text(encoding='utf-8')
        ))
        check('Five provisioned staff accounts', len(credentials) == 5)
        check('Anonymous request redirects to login', anonymous.request('/flights')[0] == 302)
        check('Wrong password rejected', anonymous.login('dispatcher', 'wrong')[0] == 400)
        check('CSS public', anonymous.request('/site.css')[0] == 200)
        allowed = {
            'dispatcher': {'flights', 'airplanes'},
            'cashier': {'flights', 'passengers', 'tickets'},
            'registrar': {'flights', 'tickets', 'registrations'},
            'technician': {'airplanes', 'maintenance'},
            'admin': {'references'}
        }
        operations = {
            'save-flight': 'dispatcher',
            'delete-flight': 'dispatcher',
            'save-passenger': 'cashier',
            'delete-passenger': 'cashier',
            'issue-ticket': 'cashier',
            'change-ticket': 'cashier',
            'cancel-ticket': 'cashier',
            'register': 'registrar',
            'save-airplane': 'technician',
            'delete-airplane': 'technician',
            'save-maintenance': 'technician',
            'delete-maintenance': 'technician',
            'save-airport': 'admin',
            'delete-airport': 'admin',
            'save-airline': 'admin',
            'delete-airline': 'admin'
        }
        section_for = {
            'dispatcher': 'flights',
            'cashier': 'tickets',
            'registrar': 'registrations',
            'technician': 'airplanes',
            'admin': 'references'
        }
        clients = {}
        for role, password in credentials.items():
            c = Client(base)
            clients[role] = c
            check('Login ' + role, c.login(role, password)[0] == 302)
            for section in [
                'flights',
                'passengers',
                'tickets',
                'registrations',
                'airplanes',
                'references',
                'maintenance'
            ]:
                r = c.request('/' + section)
                check(f'GET permission {role}/{section}', r[0] == 200 if section in allowed[role] else denied(r))
            home = section_for[role]
            token = c.token('/' + home)
            for op, owner in operations.items():
                if owner == role:
                    continue
                before = data.read_bytes()
                r = c.request(
                    '/operate',
                    {
                        '__RequestVerificationToken': token,
                        'section': (
                            'passengers' if 'passenger' in op
                            else 'maintenance' if 'maintenance' in op
                            else 'references' if 'airport' in op or 'airline' in op
                            else 'airplanes' if 'airplane' in op
                            else 'registrations' if op == 'register'
                            else 'flights' if 'flight' in op
                            else 'tickets'
                        ),
                        'operation': op,
                        'Id': 7,
                    }
                )
                check(f'Forged POST blocked {role}/{op}', denied(r) and data.read_bytes() == before)
        d = clients['dispatcher']
        c = clients['cashier']
        r = clients['registrar']
        t = clients['technician']
        a = clients['admin']
        check('No edit link for dispatcher planes', 'save-airplane' not in d.request('/airplanes')[1])
        check('Read-only schedule for cashier', 'save-flight' not in c.request('/flights')[1])
        check(
            'Read-only tickets for registrar',
            'cancel-ticket' not in r.request('/tickets')[1] and 'issue-ticket' not in r.request('/tickets')[1]
        )
        check('Read-only edit query blocked', denied(c.request('/flights?edit=7')))
        check(
            'Antiforgery required',
            c.request('/operate', {'section': 'passengers', 'operation': 'save-passenger'})[0] == 400
        )
        check(
            'Cashier creates passenger',
            c.post(
                'passengers',
                'save-passenger',
                FullName='<script>alert(1)</script>',
                Passport='WEB-001',
                Contact='test@example.test'
            )[0] == 302
        )
        raw = c.opener.open(base + '/passengers').read().decode()
        check('Output encoding', '&lt;script&gt;' in raw)
        state = json.loads(data.read_text())
        person = next(p for p in state['Passengers'] if p['Passport'] == 'WEB-001')
        check(
            'Seat outside class rejected',
            c.post('tickets', 'issue-ticket', FlightId=7, PassengerId=person['Id'], Seat=12, Class=0)[0] == 400
        )
        check(
            'Cashier issues ticket',
            c.post('tickets', 'issue-ticket', FlightId=7, PassengerId=person['Id'], Seat=31, Class=0)[0] == 302
        )
        ticket = json.loads(data.read_text())['Tickets'][0]
        flight = datetime.fromisoformat(state['Flights'][0]['Departure']) + timedelta(days=1)
        check(
            'Dispatcher creates second flight',
            d.post(
                'flights',
                'save-flight',
                Number='UA202',
                AirlineId=4,
                OriginId=1,
                DestinationId=2,
                AirplaneId=6,
                Departure=flight.strftime('%Y-%m-%dT%H:%M'),
                Arrival=(flight + timedelta(hours=2)).strftime('%Y-%m-%dT%H:%M'),
                Status=0
            )[0] == 302
        )
        other_flight = next(x for x in json.loads(data.read_text())['Flights'] if x['Number'] == 'UA202')
        check(
            'Route must include Sheremetyevo',
            d.post(
                'flights', 'save-flight', Number='UA403', AirlineId=4, OriginId=2,
                DestinationId=3, AirplaneId=6, Departure=flight.strftime('%Y-%m-%dT%H:%M'),
                Arrival=(flight + timedelta(hours=2)).strftime('%Y-%m-%dT%H:%M'), Status=0
            )[0] == 400
        )
        def schedule(client, **query):
            status, body, _ = client.request('/flights?' + urlencode(query))
            return status, re.findall(r'<td class="identifier">([^<]+)</td>', body)
        check(
            'Flight date filter matches the departure date',
            schedule(d, departureDate=flight.date().isoformat()) == (200, ['UA202'])
        )
        check('Flight number filter is case insensitive', schedule(c, flightNumber='ua10') == (200, ['UA101']))
        check('Flight status can filter all rows out', schedule(d, statusFilter='Cancelled') == (200, []))
        check(
            'Flight date, number and status filters work together',
            schedule(
                d,
                departureDate=flight.date().isoformat(),
                flightNumber='ua2',
                statusFilter='Scheduled'
            ) == (
                200,
                ['UA202']
            )
        )
        check(
            'Cashier issues ticket on second flight',
            c.post('tickets', 'issue-ticket', FlightId=other_flight['Id'], PassengerId=8, Seat='', Class=0)[0] == 302
        )
        other_ticket = json.loads(data.read_text())['Tickets'][- 1]
        by_number = r.request('/registrations?' + urlencode({'ticketSearch': ticket['Number'].lower()}))[1]
        check(
            'Search by ticket number is case insensitive',
            ticket['Number'] in by_number and other_ticket['Number'] not in by_number
        )
        by_name = r.request('/registrations?' + urlencode({'ticketSearch': 'иванов'}))[1]
        check(
            'Search finds partial passenger name',
            other_ticket['Number'] in by_name and ticket['Number'] not in by_name
        )
        check(
            'Search has an empty state',
            'Подходящих билетов не найдено.' in r.request('/registrations?ticketSearch=NO-SUCH-TICKET')[1]
        )
        check(
            'Wrong document rejected',
            r.post('registrations', 'register', TicketId=ticket['Id'], Passport='WRONG')[0] == 400
        )
        check(
            'Registrar registers',
            r.post('registrations', 'register', TicketId=ticket['Id'], Passport='WEB-001')[0] == 302
        )
        registration = json.loads(data.read_text())['Registrations'][0]
        url =f"/boarding-pass/{registration['Id']}"
        check(
            'Registrar registers passenger on second flight',
            r.post('registrations', 'register', TicketId=other_ticket['Id'], Passport='4500123456')[0] == 302
        )
        other_registration = next(x for x in json.loads(data.read_text())['Registrations'] if x['TicketId'] == other_ticket['Id'])
        all_flights = r.request('/registrations')[1]
        check(
            'Unfiltered registration list shows both flights',
            all(x['BoardingPass'] in all_flights for x in (registration, other_registration))
        )
        for selected, expected, excluded in (
            (7, registration, other_registration),
            (other_flight['Id'], other_registration, registration)
        ):
            filtered = r.request('/registrations?' + urlencode({'flight': selected}))[1]
            check(
                f'Registration list filtered to flight {selected}',
                expected['BoardingPass'] in filtered and excluded['BoardingPass'] not in filtered
            )
        pass_result = r.request(url + '?download=true')
        check(
            'Registrar downloads pass',
            pass_result[0] == 200 and 'attachment' in pass_result[2].get(
                'Content-Disposition',
                ''
            ) and 'УЧЕБ' not in pass_result[1]
        )
        check('Cashier cannot download pass', denied(c.request(url)))
        check('Cashier cancels ticket', c.post('tickets', 'cancel-ticket', Id=ticket['Id'])[0] == 302)
        check('Cancelled pass unavailable', r.request(url)[0] == 404)
        check(
            'Unassigned ticket reserves economy place',
            c.post('tickets', 'issue-ticket', FlightId=7, PassengerId=person['Id'], Seat='', Class=0)[0] == 302
        )
        state = json.loads(data.read_text())
        second = state['Tickets'][- 1]
        flight = next(f for f in state['Flights'] if f['Id'] == 7)
        flight_fields = {key: flight[key] for key in (
            'Id',
            'Number',
            'AirlineId',
            'OriginId',
            'DestinationId',
            'AirplaneId'
        )}
        departure = datetime.fromisoformat(flight['Departure']) + timedelta(hours=1)
        arrival = datetime.fromisoformat(flight['Arrival']) + timedelta(hours=1)
        times = {'Departure': departure.strftime('%Y-%m-%dT%H:%M'), 'Arrival': arrival.strftime('%Y-%m-%dT%H:%M')}
        check(
            'Future flight cannot be completed',
            d.post('flights', 'save-flight', **flight_fields, **times, Status=4)[0] == 400
        )
        check(
            'Delayed flight with tickets rescheduled',
            d.post('flights', 'save-flight', **flight_fields, **times, Status=1)[0] == 302
        )
        check(
            'Flight status filter returns only delayed flights',
            schedule(d, statusFilter='Delayed') == (200, ['UA101'])
        )
        check(
            'Registrar checks in with baggage on delayed flight',
            r.post(
                'registrations',
                'register',
                TicketId=second['Id'],
                Passport='WEB-001',
                BaggageWeight=20,
                BaggageCount=1
            )[0] == 302
        )
        registration = next(x for x in json.loads(data.read_text())['Registrations'] if x['TicketId'] == second['Id'])
        url =f"/boarding-pass/{registration['Id']}"
        pass_result = r.request(url + '?download=true')
        check(
            'Pass reflects new time, assigned seat and baggage tag',
            pass_result[0] == 200
            and departure.strftime('%d.%m.%Y %H:%M') in pass_result[1]
            and 'Место: 31' in pass_result[1]
            and registration['BaggageTags'][0] in pass_result[1]
        )
        check(
            'Dispatcher cancels delayed flight',
            d.post('flights', 'save-flight', **flight_fields, **times, Status=2)[0] == 302
        )
        check(
            'Cancelled flight pass hidden and cannot be downloaded',
            r.request(url + '?download=true')[0] == 404 and registration['BoardingPass'] not in r.request('/registrations')[1]
        )
        state = json.loads(data.read_text())
        check('Flight cancellation affects only its own tickets and registrations',
              all(ticket['Status'] == 'Cancelled' for ticket in state['Tickets'] if ticket['FlightId'] == 7)
              and state['Registrations'] == [other_registration])
        check(
            'Admin creates airport',
            a.post('references', 'save-airport', Name='Новый аэропорт', Iata='AAA', City='Город')[0] == 302
        )
        airport = next(x for x in json.loads(data.read_text())['Airports'] if x['Iata'] == 'AAA')
        check(
            'Admin edits airport',
            a.post(
                'references',
                'save-airport',
                Id=airport['Id'],
                Name='Изменённый аэропорт',
                Iata='AAA',
                City='Город'
            )[0] == 302
        )
        check('Admin deletes airport', a.post('references', 'delete-airport', Id=airport['Id'])[0] == 302)
        maintenance_start = datetime.now() + timedelta(days=5)
        end = maintenance_start + timedelta(hours=2)
        check(
            'Technician schedules maintenance',
            t.post(
                'maintenance',
                'save-maintenance',
                AirplaneId=6,
                Departure=maintenance_start.strftime('%Y-%m-%dT%H:%M'),
                Arrival=end.strftime('%Y-%m-%dT%H:%M'),
                Type='Проверка',
                Status=0
            )[0] == 302
        )
        availability = d.post(
            'airplanes',
            'availability',
            AirplaneId=6,
            Departure=maintenance_start.strftime('%Y-%m-%dT%H:%M'),
            Arrival=end.strftime('%Y-%m-%dT%H:%M')
        )
        check('Maintenance blocks availability', 'занят' in unquote(availability[2].get('Location', '')))
        work_entry = json.loads(data.read_text())['Maintenance'][0]
        maintenance_fields = {'Id': work_entry['Id'], 'AirplaneId': 6, 'Departure': maintenance_start.strftime('%Y-%m-%dT%H:%M'),
                            'Arrival': end.strftime('%Y-%m-%dT%H:%M'), 'Type': 'Проверка'}
        check(
            'Future maintenance cannot be completed',
            t.post('maintenance', 'save-maintenance', **maintenance_fields, Status=2)[0] == 400
        )
        finished_at = datetime.now() - timedelta(hours=1)
        maintenance_fields['Departure'] = (finished_at - timedelta(hours=2)).strftime('%Y-%m-%dT%H:%M')
        maintenance_fields['Arrival'] = finished_at.strftime('%Y-%m-%dT%H:%M')
        check(
            'Technician completes maintenance',
            t.post('maintenance', 'save-maintenance', **maintenance_fields, Status=2)[0] == 302
        )
        changed_maintenance = {**maintenance_fields, 'Departure': (finished_at - timedelta(hours=3)).strftime('%Y-%m-%dT%H:%M')}
        check(
            'Completed maintenance period cannot change',
            t.post('maintenance', 'save-maintenance', **changed_maintenance, Status=2)[0] == 400
        )
        check(
            'Completed maintenance cannot be made planned',
            t.post('maintenance', 'save-maintenance', **maintenance_fields, Status=0)[0] == 400
        )
        check(
            'Completed maintenance is still protected from deletion',
            t.post('maintenance', 'delete-maintenance', Id=work_entry['Id'])[0] == 400
        )
        check('Completed maintenance is visible in history', 'Завершено' in t.request('/maintenance')[1])
        for role, client in clients.items():
            page = client.request('/' + section_for[role])[1].lower()
            check(
                'No version or study labels ' + role,
                not any(x in page for x in ['учебн', 'веб-версия', 'курсовой проект', 'следующий этап'])
            )
        staff =(Path(temp)/'staff.json').read_text()
        check('Passwords hashed', all(p not in staff for p in credentials.values()))
        check('Credential file not public', anonymous.request('/data/initial-access.txt')[0] == 404)
        arrival_flight = next(f for f in json.loads(data.read_text())['Flights'] if f['Number'] == 'UA301')
        check(
            'Cashier can sell a ticket to Sheremetyevo',
            c.post('tickets', 'issue-ticket', FlightId=arrival_flight['Id'], PassengerId=8, Seat=31, Class=0)[0] == 302
        )
        arrival_ticket = json.loads(data.read_text())['Tickets'][-1]
        registration_page = r.request('/registrations')[1]
        check(
            'Arrival excluded from registration search and filter',
            arrival_ticket['Number'] not in registration_page and 'UA301' not in registration_page
        )
        before_registration = data.read_bytes()
        check(
            'Registration handler rejects arrivals',
            r.post('registrations', 'register', TicketId=arrival_ticket['Id'], Passport='4500123456')[0] == 400
            and data.read_bytes() == before_registration
        )
        check(
            'Logout',
            c.request(
                '/logout',
                {'__RequestVerificationToken': c.token('/tickets')}
            )[0] == 302 and c.request('/tickets')[0] == 302
        )
        server.terminate()
        server.wait(timeout=10)
        server = start()
        ready()
        check('Data persists after restart', json.loads(data.read_text())['Tickets'][0]['Status'] == 'Cancelled')
        (ROOT/'artifacts/web-tests.json').write_text(
            json.dumps({'passed': len(checks), 'failed': 0, 'checks': checks}, ensure_ascii=False, indent=2),
            encoding='utf-8'
        )
        print(f'PASS: {len(checks)} web and role checks')
    finally:
        server.terminate()
        server.wait(timeout=10)
        log.close()
