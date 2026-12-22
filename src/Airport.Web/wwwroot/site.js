// страница обновляет карточку билета без перезагрузки, а сервер выполняет регистрацию
const ticketSelect = document.querySelector("[data-ticket-select]");
if (ticketSelect) {
    const number = document.querySelector("[data-ticket-number]");
    const passenger = document.querySelector("[data-ticket-passenger]");
    const route = document.querySelector("[data-ticket-route]");

    ticketSelect.addEventListener("change", () => {
        const selected = ticketSelect.selectedOptions[0];
        number.textContent = selected.dataset.number;
        passenger.textContent = selected.dataset.passenger;
        route.textContent = selected.dataset.route;
    });
}

// страница обновляет расписание и сохраняет фильтры и данные формы
const scheduleSelector = 'table[aria-label="Расписание рейсов"] tbody';
const schedule = document.querySelector(scheduleSelector);
if (schedule) {
    async function refreshSchedule() {
        try {
            if (document.hidden || schedule.contains(document.activeElement)) return;
            const response = await fetch(window.location.href, { cache: "no-store" });
            if (!response.ok) return;
            const page = new DOMParser().parseFromString(await response.text(), "text/html");
            const rows = page.querySelector(scheduleSelector);
            if (rows && rows.textContent !== schedule.textContent) {
                schedule.replaceChildren(...rows.children);
            }
        } catch {
            // если сайт временно недоступен, страница повторяет запрос через 15 секунд
        } finally {
            window.setTimeout(refreshSchedule, 15000);
        }
    }

    window.setTimeout(refreshSchedule, 15000);
}
