namespace Airport.Core;
public static class DemoData
{
    // тесты создают собственное хранилище с примерами записей
    public static void Initialize(JsonRepository repository, DateTime now)
    {
        var old = repository.Read();
        if (old.Airports.Count != 0)
        {
            PrepareSheremetyevo(repository, old);
            old = repository.Read();
            var cancelledFlights = old.Flights.Where(f => f.Status == FlightStatus.Cancelled).Select(f => f.Id).ToHashSet();
            var cancelledTickets = old.Tickets.Where(t => cancelledFlights.Contains(t.FlightId)).ToArray();
            if (cancelledTickets.Any(t => t.Status != TicketStatus.Cancelled) || old.Registrations.Any(r => cancelledTickets.Any(t => t.Id == r.TicketId)))
            {
                repository.Update(s =>
                {
                    AirportService.CancelFlightTickets(s, cancelledFlights);
                    return true;
                });
            }

            if (old.Airlines.Any(a => a.Name == "Учебные авиалинии") || old.Airplanes.Any(a => a.Model.StartsWith("Учебный самолёт")) || old.Passengers.Any(p => p.Passport == "DEMO000001"))
                repository.Update(s =>
                {
                    s.Airlines = s.Airlines.Select(a => a.Name == "Учебные авиалинии" ? a with { Name = "АэроЛайн" } : a).ToList();
                    s.Airplanes = s.Airplanes.Select(a => a.Model == "Учебный самолёт 120" ? a with { Model = "Airbus A319", Registration = "RA-73101" } : a.Model == "Учебный самолёт 80" ? a with { Model = "Embraer 170", Registration = "RA-73102" } : a).ToList();
                    s.Passengers = s.Passengers.Select(p => p.Passport == "DEMO000001" ? p with { Passport = "4500123456" } : p).ToList();
                    return true;
                });
            return;
        }

        var seed = Create(now);
        repository.Update(state =>
        {
            state.Airports = seed.Airports;
            state.Airlines = seed.Airlines;
            state.Airplanes = seed.Airplanes;
            state.Flights = seed.Flights;
            state.Passengers = seed.Passengers;
            state.NextId = seed.NextId;
            return true;
        });
    }

    private static AirportState Create(DateTime now)
    {
        var s = new AirportState();
        s.Airports = [new(1, "Шереметьево", AirportState.SheremetyevoIata, "Москва"), new(2, "Пулково", "LED", "Санкт-Петербург"), new(3, "Казань", "KZN", "Казань")];
        s.Airlines = [new(4, "АэроЛайн", "UA")];
        s.Airplanes = [new(5, "RA-73101", "Airbus A319", 120, 4), new(6, "RA-73102", "Embraer 170", 80, 4)];
        var departure = now.Date.AddDays(2).AddHours(12);
        var returnDeparture = departure.AddDays(4);
        s.Flights =
        [
            new(7, "UA101", 4, 1, 2, 5, departure, departure.AddHours(2), FlightStatus.Scheduled),
            new(9, "UA301", 4, 2, 1, 5, returnDeparture, returnDeparture.AddHours(2), FlightStatus.Scheduled)
        ];
        s.Passengers = [new(8, "Иванов Иван Иванович", "4500123456", "demo@example.test")];
        s.NextId = 10;
        return s;
    }

    // перед переносом старых данных система сохраняет копию расписания
    private static void PrepareSheremetyevo(JsonRepository repository, AirportState old)
    {
        var airport = old.Airports.SingleOrDefault(a => a.Iata == AirportState.SheremetyevoIata);
        var foreignFlights = old.Flights
            .Where(f => f.OriginId != airport?.Id && f.DestinationId != airport?.Id)
            .Select(f => f.Id).ToHashSet();
        var foreignTickets = old.Tickets.Where(t => foreignFlights.Contains(t.FlightId))
            .Select(t => t.Id).ToHashSet();
        var arrivalFlights = old.Flights.Where(f => f.DestinationId == airport?.Id)
            .Select(f => f.Id).ToHashSet();
        var arrivalTickets = old.Tickets.Where(t => arrivalFlights.Contains(t.FlightId)).ToArray();
        var arrivalsWithCheckIn = old.Registrations.Select(r => r.TicketId).ToHashSet();
        var invalidArrivalTickets = arrivalTickets
            .Where(t => t.Status == TicketStatus.Registered || arrivalsWithCheckIn.Contains(t.Id))
            .Select(t => t.Id).ToHashSet();

        if (airport != null && foreignFlights.Count == 0 && invalidArrivalTickets.Count == 0)
            return;

        repository.Update(state =>
        {
            if (airport == null)
                state.Airports.Add(new(state.NextId++, "Шереметьево", AirportState.SheremetyevoIata, "Москва"));

            state.Flights.RemoveAll(f => foreignFlights.Contains(f.Id));
            state.Tickets.RemoveAll(t => foreignTickets.Contains(t.Id));
            state.Registrations.RemoveAll(r => foreignTickets.Contains(r.TicketId) ||
                                               invalidArrivalTickets.Contains(r.TicketId));

            // система снимает регистрацию на прилёт и возвращает билету активный статус
            for (int i = 0; i < state.Tickets.Count; i++)
            {
                var ticket = state.Tickets[i];
                if (ticket.Status == TicketStatus.Registered && invalidArrivalTickets.Contains(ticket.Id))
                    state.Tickets[i] = ticket with { Status = TicketStatus.Active };
            }

            return true;
        }, archiveOriginal: true);
    }
}
