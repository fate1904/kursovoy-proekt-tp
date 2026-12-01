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
