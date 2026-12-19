// Browser checks use a separate local server and test dataset.
const { chromium } = require('playwright');
const fs = require('fs');
const path = require('path');
const { spawn } = require('child_process');

const root = path.resolve(__dirname, '..');
const output = path.join(root, 'artifacts/web-screens');
fs.mkdirSync(output, { recursive: true });
const data = path.join(output, 'browser-test-data.json');
if (fs.existsSync(data)) fs.unlinkSync(data);

const base = 'http://127.0.0.1:5083';
const server = spawn('dotnet', ['Airport.Web.dll', '--urls', base], {
    cwd: path.join(root, 'artifacts/web'),
    env: { ...process.env, ASPNETCORE_ENVIRONMENT: 'Testing', DOTNET_ENVIRONMENT: 'Testing', DataPath: data },
    windowsHide: true,
    stdio: 'ignore'
});

async function run() {
    let browser;
    try {
        for (let i = 0; i < 60; i++) {
            try {
                if ((await fetch(base + '/login')).status === 200) break;
            } catch {}
            await new Promise(resolve => setTimeout(resolve, 150));
        }

        browser = await chromium.launch({ executablePath: 'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe', headless: true });
        const page = await browser.newPage({ viewport: { width: 1366, height: 960 }, locale: 'ru-RU' });
        const errors = [];
        page.on('pageerror', error => errors.push(error.message));
        const access = fs.readFileSync(path.join(output, 'initial-access.txt'), 'utf8');
        const credentials = Object.fromEntries([...access.matchAll(/: (\w+) \/ ([^\r\n]+)/g)].map(match => [match[1], match[2]]));
        const readData = () => JSON.parse(fs.readFileSync(data, 'utf8'));

        async function login(role) {
            await page.goto(base + '/login');
            await page.getByLabel('Логин', { exact: true }).fill(role);
            await page.getByLabel('Пароль', { exact: true }).fill(credentials[role]);
            await page.getByRole('button', { name: 'Войти', exact: true }).click();
        }
        const logout = () => page.getByRole('button', { name: 'Выйти', exact: true }).click();
        const screen = name => page.screenshot({ path: path.join(output, name + '.png'), fullPage: true });

        async function checkMobile(name) {
            await page.setViewportSize({ width: 390, height: 844 });
            if (await page.evaluate(() => document.documentElement.scrollWidth > window.innerWidth)) {
                throw new Error('Horizontal overflow on ' + name);
            }
            await screen(name);
            await page.setViewportSize({ width: 1366, height: 960 });
        }

        await page.goto(base + '/login');
        await screen('login');
        await checkMobile('mobile-login');

        await login('dispatcher');
        for (const [number, status] of [['UA202', '1'], ['UA308', '2']]) {
            await page.getByRole('link', { name: 'Добавить рейс' }).click();
            await page.locator('#editor input[name=Number]').fill(number);
            await page.locator('#editor select[name=Status]').selectOption(status);
            await page.getByRole('button', { name: 'Сохранить рейс' }).click();
            await page.getByRole('status').waitFor();
        }
        await page.getByRole('searchbox', { name: 'Номер рейса' }).fill('ua20');
        await page.getByRole('button', { name: 'Показать', exact: true }).click();
        if (await page.getByRole('table', { name: 'Расписание рейсов' }).locator('tbody tr').count() !== 1) {
            throw new Error('Flight filter did not narrow the schedule');
        }
        await page.goto(base + '/flights?edit=' + readData().Flights.find(f => f.Number === 'UA202').Id);
        await screen('flights');
        await checkMobile('mobile-flights');
        await page.getByRole('link', { name: 'Самолёты', exact: true }).click();
        if (await page.getByRole('button', { name: 'Сохранить самолёт' }).count()) throw new Error('Dispatcher can edit planes');
        await screen('airplanes-dispatcher');
        await logout();

        await login('cashier');
        await page.getByLabel('Место (необязательно)', { exact: true }).fill('');
        await page.getByRole('button', { name: 'Оформить билет', exact: true }).click();
        await page.getByRole('status').waitFor();
        const firstTicket = readData().Tickets[0];
        const secondFlight = readData().Flights.find(f => f.Number === 'UA202');
        await page.locator('select[name=FlightId]').selectOption(String(secondFlight.Id));
        await page.getByRole('button', { name: 'Оформить билет', exact: true }).click();
        await page.getByRole('status').waitFor();
        const secondTicket = readData().Tickets[1];
        await screen('tickets');
        await page.getByRole('link', { name: 'Пассажиры', exact: true }).click();
        await screen('passengers');
        await logout();

        await login('registrar');
        const ticketSelect = page.locator('select[name=TicketId]');
        await ticketSelect.selectOption(String(secondTicket.Id));
        if (await page.locator('[data-ticket-number]').textContent() !== secondTicket.Number) {
            throw new Error('The preview did not follow the selected ticket');
        }
        await page.getByLabel('Номер билета или ФИО').fill(firstTicket.Number.toLowerCase());
        await page.getByRole('button', { name: 'Найти билет', exact: true }).click();
        if (await ticketSelect.locator('option').count() !== 1) throw new Error('Ticket search did not narrow the choices');
        await page.getByLabel('Документ пассажира', { exact: true }).fill('WRONG');
        await page.getByRole('button', { name: 'Подтвердить регистрацию' }).click();
        await page.getByRole('alert').waitFor();
        await page.getByLabel('Документ пассажира', { exact: true }).fill('4500123456');
        await page.getByLabel('Вес багажа, кг').fill('20');
        await page.getByLabel('Количество мест багажа').fill('1');
        await page.getByRole('button', { name: 'Подтвердить регистрацию' }).click();
        await page.getByRole('status').waitFor();
        await page.goto(base + '/registrations');
        await screen('registrations');
        await checkMobile('mobile-registrations');
        await page.getByRole('link', { name: 'Билеты', exact: true }).click();
        if (await page.getByRole('button', { name: 'Отменить', exact: true }).count()) throw new Error('Registrar can cancel');
        await screen('tickets-registered');
        await logout();

        await login('technician');
        await screen('airplanes');
        await page.getByRole('link', { name: 'Техническое обслуживание', exact: true }).click();
        await screen('maintenance');
        await logout();

        await login('admin');
        await screen('references');
        await checkMobile('mobile-references');
        if (errors.length) throw new Error(errors.join('\n'));
        fs.writeFileSync(path.join(output, 'result.json'), JSON.stringify({ result: 'Passed', roles: 5 }, null, 2));
        console.log('PASS: five roles, flight filters, ticket preview and mobile layouts');
    } finally {
        if (browser) await browser.close();
        server.kill();
    }
}

run().catch(error => {
    console.error(error);
    process.exitCode = 1;
});
