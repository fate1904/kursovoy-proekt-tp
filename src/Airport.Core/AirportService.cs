namespace Airport.Core;
public sealed class AirportService(IAirportRepository repository, Func<DateTime>? clock = null)
{
    // приложение берёт системное время, а тесты задают фиксированное
    private DateTime Now => (clock ?? (() => DateTime.Now))();

    public AirportState Snapshot() => repository.Read();

    // диспетчер сам меняет статус задержанного рейса
    public void UpdateFlightStatuses()
    {
        var now = Now;
        if (!repository.Read().Flights.Any(flight => StatusAt(flight, now) != flight.Status))
            return;

        repository.Update(state =>
        {
            for (int i = 0; i < state.Flights.Count; i++)
            {
                var flight = state.Flights[i];
                var status = StatusAt(flight, now);
                if (status != flight.Status)
                    state.Flights[i] = flight with { Status = status };
            }

            return true;
        });
    }

    private static FlightStatus StatusAt(Flight flight, DateTime now) => flight.Status switch
    {
        FlightStatus.Scheduled when flight.Arrival <= now => FlightStatus.Completed,
        FlightStatus.Scheduled when flight.Departure <= now => FlightStatus.InProgress,
        FlightStatus.InProgress when flight.Arrival <= now => FlightStatus.Completed,
        _ => flight.Status
    };

    private static void Require(bool ok, string message)
    {
        if (!ok)
            throw new BusinessException(message);
    }

    private static T Find<T>(IEnumerable<T> items, Func<T, bool> predicate, string name)
        where T : class => items.FirstOrDefault(predicate) ?? throw new BusinessException(name + " не найден(а).");
    private static string Text(string value, string name)
    {
        value = value.Trim();
        Require(value.Length is> 0 and <= 150, name + ": введите от 1 до 150 символов.");
        return value;
    }

    private static bool Live(Ticket t) => t.Status != TicketStatus.Cancelled;
    public static bool IsUpcoming(Flight flight, DateTime now) => flight.Departure > now && flight.Status is FlightStatus.Scheduled or FlightStatus.Delayed;
    public static bool CanRegister(AirportState state, Flight flight, DateTime now) =>
        flight.OriginId == state.SheremetyevoId && IsUpcoming(flight, now);
    private void Upcoming(Flight f) => Require(IsUpcoming(f, Now), "Рейс уже начался, завершён или отменён.");
    // система нумерует места по порядку от первого класса до эконома
    private static ServiceClass SeatClass(int seat, int capacity)
    {
        int first = capacity < 2 ? 0 : Math.Max(1, capacity / 10);
        int business = capacity < 3 ? first : Math.Max(first + 1, capacity / 4);
        return seat <= first ? ServiceClass.First : seat <= business ? ServiceClass.Business : ServiceClass.Economy;
    }

    // система резервирует кресло в выбранном классе даже для билета без места
    private static bool HasClassCapacity(IEnumerable<Ticket> tickets, int capacity, ServiceClass cls)
    {
        var occupied = tickets.Where(t => t.Seat > 0).Select(t => t.Seat).ToHashSet();
        int free = Enumerable.Range(1, capacity).Count(seat => !occupied.Contains(seat) && SeatClass(seat, capacity) == cls);
        return tickets.Count(t => t.Seat == 0 && t.Class == cls) <= free;
    }

    private static bool HasCapacity(IReadOnlyCollection<Ticket> tickets, int capacity)
    {
        if (tickets.Count > capacity || tickets.Any(t => t.Seat > capacity))
            return false;
        return Enum.GetValues<ServiceClass>().All(cls => HasClassCapacity(tickets, capacity, cls));
    }

    // при отмене рейса система аннулирует билеты и удаляет связанные регистрации
    internal static void CancelFlightTickets(AirportState state, IReadOnlySet<int> flightIds)
    {
        var ticketIds = new HashSet<int>();
        for (int i = 0; i < state.Tickets.Count; i++)
        {
            var ticket = state.Tickets[i];
            if (!flightIds.Contains(ticket.FlightId))
                continue;
            ticketIds.Add(ticket.Id);
            state.Tickets[i] = ticket with
            {
                Status = TicketStatus.Cancelled
            };
        }

        state.Registrations.RemoveAll(r => ticketIds.Contains(r.TicketId));
    }

    // система допускает соседние интервалы и исключает изменяемый рейс из проверки
    private static bool Available(AirportState s, int plane, DateTime from, DateTime to, int? except = null) => !s.Flights.Any(f => f.Id != except && f.AirplaneId == plane && f.Status != FlightStatus.Cancelled && from < f.Arrival && to > f.Departure) && !s.Maintenance.Any(m => m.AirplaneId == plane && m.Status is MaintenanceStatus.Planned or MaintenanceStatus.InProgress && from < m.End && to > m.Start);
    public bool IsAirplaneAvailable(int id, DateTime from, DateTime to)
    {
        var s = Snapshot();
        Find(s.Airplanes, a => a.Id == id, "Самолёт");
        Require(to > from, "Время окончания должно быть позже начала.");
        return Available(s, id, from, to);
    }

    // при изменении вместимости система проверяет класс каждого занятого места и количество проданных билетов
    public Airplane SaveAirplane(int? id, string registration, string model, int capacity, int airlineId) => repository.Update(s =>
    {
        registration = Text(registration, "Бортовой номер").ToUpperInvariant();
        model = Text(model, "Модель");
        Require(capacity is> 0 and <= 1000, "Вместимость должна быть от 1 до 1000.");
        Find(s.Airlines, a => a.Id == airlineId, "Авиакомпания");
        if (id.HasValue)
        {
            var current = Find(s.Airplanes, a => a.Id == id, "Самолёт");
            if (capacity != current.Capacity)
            {
                var flightIds = s.Flights.Where(f => f.AirplaneId == id).Select(f => f.Id).ToHashSet();
                var ticketsByFlight = s.Tickets.Where(t => flightIds.Contains(t.FlightId) && Live(t)).GroupBy(t => t.FlightId);
                Require(ticketsByFlight.All(group => HasCapacity(group.ToArray(), capacity) && group.All(t => t.Seat == 0 || SeatClass(t.Seat, current.Capacity) == SeatClass(t.Seat, capacity))), "Новая вместимость не сохраняет места и классы действующих билетов.");
            }
        }

        Require(!s.Airplanes.Any(a => a.Id != id && a.Registration == registration), "Бортовой номер уже используется.");
        Require(!s.Flights.Any(f => f.AirplaneId == id && f.AirlineId != airlineId), "У самолёта есть рейсы другой авиакомпании.");
        var a = new Airplane(id ?? s.NextId++, registration, model, capacity, airlineId);
        s.Airplanes.RemoveAll(x => x.Id == a.Id);
        s.Airplanes.Add(a);
        return a;
    });
    public void DeleteAirplane(int id) => repository.Update(s =>
    {
        Find(s.Airplanes, a => a.Id == id, "Самолёт");
        Require(!s.Flights.Any(f => f.AirplaneId == id), "Нельзя удалить самолёт, связанный с рейсами.");
        Require(!s.Maintenance.Any(m => m.AirplaneId == id), "У самолёта есть записи технического обслуживания.");
        return s.Airplanes.RemoveAll(a => a.Id == id);
    });
    public Flight SaveFlight(int? id, string number, int airline, int origin, int destination, int plane, DateTime departure, DateTime arrival, FlightStatus status) => repository.Update(s =>
    {
        number = Text(number, "Номер рейса").ToUpperInvariant();
        Require(Enum.IsDefined(status), "Неизвестный статус рейса.");
        Find(s.Airlines, a => a.Id == airline, "Авиакомпания");
        Find(s.Airports, a => a.Id == origin, "Аэропорт отправления");
        Find(s.Airports, a => a.Id == destination, "Аэропорт назначения");
        var airplane = Find(s.Airplanes, a => a.Id == plane, "Самолёт");
        Require(airplane.AirlineId == airline, "Самолёт принадлежит другой авиакомпании.");
        Require(origin != destination, "Аэропорты отправления и назначения должны различаться.");
        Require(origin == s.SheremetyevoId || destination == s.SheremetyevoId,
            "Рейс должен вылетать из Шереметьево или прилетать в Шереметьево.");
        Require(arrival > departure, "Прилёт должен быть позже вылета.");
        var now = Now;
        Require(status != FlightStatus.Scheduled || departure > now, "Вылет рейса по расписанию должен быть в будущем.");
        Require(status != FlightStatus.InProgress || departure <= now, "Рейс ещё не вылетел.");
        Require(status != FlightStatus.InProgress || now < arrival, "Время прилёта уже наступило.");
        Require(status != FlightStatus.Completed || arrival <= now, "Время прилёта ещё не наступило.");
        if (id.HasValue)
        {
            var old = Find(s.Flights, f => f.Id == id, "Рейс");
            // после продажи билетов диспетчер может перенести время вылета при задержке рейса
            bool scheduleChanged = old.Departure != departure || old.Arrival != arrival;
            if (s.Tickets.Any(t => t.FlightId == id && Live(t)))
            {
                Require(old.AirplaneId == plane && old.OriginId == origin && old.DestinationId == destination && old.Number == number && old.AirlineId == airline, "Номер, маршрут, авиакомпанию и самолёт рейса с действующими билетами менять нельзя.");
                Require(!scheduleChanged || (status == FlightStatus.Delayed && old.Status is FlightStatus.Scheduled or FlightStatus.Delayed && departure > now), "Чтобы перенести рейс с действующими билетами, выберите статус «Задержан» и укажите будущее время вылета.");
            }

            Require(old.Status != FlightStatus.Cancelled || status == FlightStatus.Cancelled || (status is FlightStatus.Scheduled or FlightStatus.Delayed && departure > now), "Отменённый рейс можно вернуть только в предстоящее расписание.");
            Require(old.Status != FlightStatus.Completed || old.Arrival > now || status == FlightStatus.Completed, "Нельзя изменить статус завершённого рейса.");
            Require(old.Status != FlightStatus.InProgress || old.Departure > now || status is FlightStatus.InProgress or FlightStatus.Completed, "Рейс уже выполняется. Его можно только завершить.");
        }
        else
            Require(departure > now, "Новый рейс должен быть предстоящим.");
        Require(!s.Flights.Any(f => f.Id != id && f.Number == number && f.Departure.Date == departure.Date), "Рейс с таким номером на эту дату уже существует.");
        Require(status == FlightStatus.Cancelled || Available(s, plane, departure, arrival, id), "Самолёт занят другим рейсом в этот период.");
        var flight = new Flight(id ?? s.NextId++, number, airline, origin, destination, plane, departure, arrival, status);
        s.Flights.RemoveAll(f => f.Id == flight.Id);
        s.Flights.Add(flight);
        // система сохраняет изменения рейса, билетов и регистраций одной операцией
        if (status == FlightStatus.Cancelled)
            CancelFlightTickets(s, new HashSet<int> { flight.Id });
        return flight;
    });
    public void DeleteFlight(int id) => repository.Update(s =>
    {
        Find(s.Flights, f => f.Id == id, "Рейс");
        Require(!s.Tickets.Any(t => t.FlightId == id), "У рейса есть билеты. Измените статус вместо удаления.");
        return s.Flights.RemoveAll(f => f.Id == id);
    });
    private static void ValidatePassport(string passport)
    {
        Require(passport is { Length: 10 } && passport.All(char.IsAsciiDigit),
            "Введите серию и номер паспорта РФ: 10 цифр без пробелов.");
    }

    public Passenger SavePassenger(int? id, string name, string passport, string contact) => repository.Update(s =>
    {
        name = Text(name, "ФИО");
        ValidatePassport(passport);
        contact = contact.Trim();
        Require(contact.Length <= 150, "Контакт слишком длинный.");
        if (id.HasValue)
            Find(s.Passengers, p => p.Id == id, "Пассажир");
        Require(!s.Passengers.Any(p => p.Id != id && p.Passport == passport), "Пассажир с таким документом уже существует.");
        Require(!s.Tickets.Any(t => t.PassengerId == id && t.Status == TicketStatus.Registered), "Данные зарегистрированного пассажира менять нельзя.");
        var passenger = new Passenger(id ?? s.NextId++, name, passport, contact);
        s.Passengers.RemoveAll(p => p.Id == passenger.Id);
        s.Passengers.Add(passenger);
        return passenger;
    });
    public void DeletePassenger(int id) => repository.Update(s =>
    {
        Find(s.Passengers, p => p.Id == id, "Пассажир");
        Require(!s.Tickets.Any(t => t.PassengerId == id), "У пассажира есть билеты; удаление запрещено.");
        return s.Passengers.RemoveAll(p => p.Id == id);
    });
    // при продаже и изменении билета система проверяет класс, место и другие билеты пассажира на этот рейс
    private void CheckTicket(AirportState s, Ticket candidate, bool issuing)
    {
        var flight = Find(s.Flights, f => f.Id == candidate.FlightId, "Рейс");
        var(seat, cls) = (candidate.Seat, candidate.Class);
        Upcoming(flight);
        Find(s.Passengers, p => p.Id == candidate.PassengerId, "Пассажир");
        var plane = Find(s.Airplanes, a => a.Id == flight.AirplaneId, "Самолёт");
        Require(Enum.IsDefined(cls), "Неизвестный класс обслуживания.");
        Require(seat >= 0 && seat <= plane.Capacity, "Номер места выходит за вместимость самолёта.");
        Require(seat == 0 || SeatClass(seat, plane.Capacity) == cls, "Выбранное место не относится к указанному классу.");
        var tickets = s.Tickets.Where(t => t.Id != candidate.Id && t.FlightId == flight.Id && Live(t)).ToList();
        Require(seat == 0 || tickets.All(t => t.Seat != seat), "Выбранное место занято.");
        Require(tickets.All(t => t.PassengerId != candidate.PassengerId), "У пассажира уже есть действующий билет на этот рейс.");
        tickets.Add(candidate);
        Require(!issuing || tickets.Count <= plane.Capacity, "На рейсе нет свободных мест.");
        Require(HasClassCapacity(tickets, plane.Capacity, cls), "Нет свободных мест для билетов выбранного класса.");
    }

    // система хранит ноль вместо номера места, пока пассажиру не назначили кресло
    public Ticket IssueTicket(int flightId, int passengerId, int? seat, ServiceClass cls) => repository.Update(s =>
    {
        Require(seat != 0, "Номер места должен быть положительным.");
        int id = s.NextId++;
        var ticket = new Ticket(id, $"T{id:000000}", flightId, passengerId, seat ?? 0, cls, TicketStatus.Active);
        CheckTicket(s, ticket, issuing: true);
        s.Tickets.Add(ticket);
        return ticket;
    });
    public Ticket ChangeTicket(int id, int? seat, ServiceClass cls) => repository.Update(s =>
    {
        var ticket = Find(s.Tickets, t => t.Id == id, "Билет");
        Require(ticket.Status == TicketStatus.Active, "Можно изменить только активный незарегистрированный билет.");
        Require(seat != 0, "Номер места должен быть положительным.");
        var changed = ticket with
        {
            Seat = seat ?? 0,
            Class = cls
        };
        CheckTicket(s, changed, issuing: false);
        s.Tickets[s.Tickets.IndexOf(ticket)] = changed;
        return changed;
    });
    public void CancelTicket(int id) => repository.Update(s =>
    {
        var ticket = Find(s.Tickets, t => t.Id == id, "Билет");
        var flight = Find(s.Flights, f => f.Id == ticket.FlightId, "Рейс");
        Require(ticket.Status != TicketStatus.Cancelled, "Билет уже отменён.");
        Upcoming(flight);
        s.Tickets[s.Tickets.IndexOf(ticket)] = ticket with
        {
            Status = TicketStatus.Cancelled
        };
        // при отмене билета система удаляет регистрацию, и посадочный талон теряет силу
        return s.Registrations.RemoveAll(r => r.TicketId == id);
    });
    public FlightRegistration Register(int ticketId, string passport, decimal weight = 0, int count = 0) => repository.Update(s =>
    {
        var ticket = Find(s.Tickets, t => t.Id == ticketId, "Билет");
        Require(ticket.Status == TicketStatus.Active, "Регистрация разрешена только для активного билета.");
        var flight = Find(s.Flights, f => f.Id == ticket.FlightId, "Рейс");
        Require(flight.OriginId == s.SheremetyevoId,
            "Регистрация доступна только на рейсы из Шереметьево.");
        Upcoming(flight);
        var passenger = Find(s.Passengers, p => p.Id == ticket.PassengerId, "Пассажир");
        ValidatePassport(passport);
        Require(passenger.Passport == passport, "Документ не совпадает с данными пассажира.");
        Require(!s.Registrations.Any(r => r.TicketId == ticketId), "Пассажир уже зарегистрирован.");
        var plane = Find(s.Airplanes, a => a.Id == flight.AirplaneId, "Самолёт");
        var(limit, pieces) = ticket.Class switch
        {
            ServiceClass.Economy => (23, 1),
            ServiceClass.Business => (32, 2),
            _ => (40, 2)};
        Require(weight >= 0 && count >= 0 && (count == 0) == (weight == 0), "Укажите вес и количество мест багажа.");
        Require(weight <= limit && count <= pieces, "Превышена норма багажа выбранного класса.");
        int seat = ticket.Seat;
        // если пассажир не выбрал место, система назначает первое свободное кресло в его классе
        if (seat == 0)
        {
            var occupied = s.Tickets.Where(t => t.FlightId == flight.Id && Live(t)).Select(t => t.Seat).ToHashSet();
            seat = Enumerable.Range(1, plane.Capacity).FirstOrDefault(n => !occupied.Contains(n) && SeatClass(n, plane.Capacity) == ticket.Class);
            Require(seat > 0, "Нет свободных мест в выбранном классе.");
        }

        int id = s.NextId++;
        // система сохраняет багажные бирки и посадочный талон вместе с новым статусом билета
        var tags = Enumerable.Range(1, count).Select(n => $"BG{id:000000}-{n:00}").ToArray();
        var registration = new FlightRegistration(id, ticketId, Now, $"BP{id:000000}", weight, count, tags);
        s.Registrations.Add(registration);
        s.Tickets[s.Tickets.IndexOf(ticket)] = ticket with
        {
            Status = TicketStatus.Registered,
            Seat = seat
        };
        return registration;
    });
}
