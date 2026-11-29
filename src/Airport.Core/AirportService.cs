namespace Airport.Core;

public sealed class AirportService(JsonRepository repository, Func<DateTime>? clock = null)
{
    private DateTime Now => (clock ?? (() => DateTime.Now))();
    public AirportState Snapshot() => repository.Read();
    private static void Require(bool ok, string message) { if (!ok) throw new BusinessException(message); }
    private static T Find<T>(IEnumerable<T> items, Func<T,bool> predicate, string name) where T:class =>
        items.FirstOrDefault(predicate) ?? throw new BusinessException(name + " не найден(а).");
    private static string Text(string value, string name)
    {
        value = value.Trim();
        Require(value.Length is > 0 and <= 150, name + ": введите от 1 до 150 символов.");
        return value;
    }
    private static bool Live(Ticket t) => t.Status != TicketStatus.Cancelled;
    private void Upcoming(Flight f) => Require(f.Departure > Now &&
        f.Status is FlightStatus.Scheduled or FlightStatus.Delayed, "Рейс уже начался, завершён или отменён.");
    private static bool Available(AirportState s, int plane, DateTime from, DateTime to, int? except = null) =>
        !s.Flights.Any(f => f.Id != except && f.AirplaneId == plane && f.Status != FlightStatus.Cancelled &&
            from < f.Arrival && to > f.Departure) && !s.Maintenance.Any(m=>m.AirplaneId==plane &&
                m.Status is MaintenanceStatus.Planned or MaintenanceStatus.InProgress && from<m.End && to>m.Start);
    public bool IsAirplaneAvailable(int id, DateTime from, DateTime to)
    {
        var s = Snapshot();
        Find(s.Airplanes,a => a.Id == id,"Самолёт");
        Require(to > from,"Время окончания должно быть позже начала.");
        return Available(s,id,from,to);
    }
    public Airplane SaveAirplane(int? id, string registration, string model, int capacity, int airlineId) => repository.Update(s =>
    {
        registration = Text(registration,"Бортовой номер").ToUpperInvariant(); model = Text(model,"Модель");
        Require(capacity is > 0 and <= 1000,"Вместимость должна быть от 1 до 1000.");
        Find(s.Airlines,a=>a.Id==airlineId,"Авиакомпания");
        if (id.HasValue) Find(s.Airplanes,a=>a.Id==id,"Самолёт");
        Require(!s.Airplanes.Any(a=>a.Id!=id && a.Registration==registration),"Бортовой номер уже используется.");
        Require(!s.Flights.Any(f=>f.AirplaneId==id && f.AirlineId!=airlineId),"У самолёта есть рейсы другой авиакомпании.");
        var flightIds = s.Flights.Where(f=>f.AirplaneId==id).Select(f=>f.Id).ToHashSet();
        Require(!s.Tickets.Any(t=>flightIds.Contains(t.FlightId)&&Live(t)&&t.Seat>capacity),"Новая вместимость исключает уже проданные места.");
        var a = new Airplane(id ?? s.NextId++,registration,model,capacity,airlineId);
        s.Airplanes.RemoveAll(x=>x.Id==a.Id);s.Airplanes.Add(a);return a;
    });
    public void DeleteAirplane(int id) => repository.Update(s =>
    {
        Find(s.Airplanes,a=>a.Id==id,"Самолёт");
        Require(!s.Flights.Any(f=>f.AirplaneId==id),"Нельзя удалить самолёт, связанный с рейсами.");
        Require(!s.Maintenance.Any(m=>m.AirplaneId==id),"У самолёта есть записи технического обслуживания.");
        return s.Airplanes.RemoveAll(a=>a.Id==id);
    });
    public Flight SaveFlight(int? id, string number, int airline, int origin, int destination, int plane,
        DateTime departure, DateTime arrival, FlightStatus status) => repository.Update(s =>
    {
        number = Text(number,"Номер рейса").ToUpperInvariant();
        Require(Enum.IsDefined(status),"Неизвестный статус рейса.");
        Find(s.Airlines,a=>a.Id==airline,"Авиакомпания");
        Find(s.Airports,a=>a.Id==origin,"Аэропорт отправления");Find(s.Airports,a=>a.Id==destination,"Аэропорт назначения");
        var airplane=Find(s.Airplanes,a=>a.Id==plane,"Самолёт");
        Require(airplane.AirlineId==airline,"Самолёт принадлежит другой авиакомпании.");
        Require(origin!=destination,"Аэропорты отправления и назначения должны различаться.");
        Require(arrival>departure,"Прилёт должен быть позже вылета.");
        if (id.HasValue)
        {
            var old=Find(s.Flights,f=>f.Id==id,"Рейс");
            bool structural=old.AirplaneId!=plane || old.OriginId!=origin || old.DestinationId!=destination ||
                old.Departure!=departure || old.Arrival!=arrival || old.Number!=number || old.AirlineId!=airline;
            Require(!structural || !s.Tickets.Any(t=>t.FlightId==id && Live(t)),"Параметры рейса с действующими билетами менять нельзя; можно изменить статус.");
        }
        else Require(departure>Now,"Новый рейс должен быть предстоящим.");
        Require(!s.Flights.Any(f=>f.Id!=id && f.Number==number && f.Departure.Date==departure.Date),"Рейс с таким номером на эту дату уже существует.");
        Require(status==FlightStatus.Cancelled || Available(s,plane,departure,arrival,id),"Самолёт занят другим рейсом в этот период.");
        var flight=new Flight(id??s.NextId++,number,airline,origin,destination,plane,departure,arrival,status);
        s.Flights.RemoveAll(f=>f.Id==flight.Id);s.Flights.Add(flight);return flight;
    });
    public void DeleteFlight(int id) => repository.Update(s =>
    {
        Find(s.Flights,f=>f.Id==id,"Рейс");
        Require(!s.Tickets.Any(t=>t.FlightId==id),"У рейса есть билеты. Измените статус вместо удаления.");
        return s.Flights.RemoveAll(f=>f.Id==id);
    });
    public Passenger SavePassenger(int? id, string name, string passport, string contact) => repository.Update(s =>
    {
        name=Text(name,"ФИО");passport=Text(passport,"Документ").ToUpperInvariant(); contact=contact.Trim();
        Require(contact.Length<=150,"Контакт слишком длинный.");
        if(id.HasValue) Find(s.Passengers,p=>p.Id==id,"Пассажир");
        Require(!s.Passengers.Any(p=>p.Id!=id && p.Passport==passport),"Пассажир с таким документом уже существует.");
        Require(!s.Tickets.Any(t=>t.PassengerId==id && t.Status==TicketStatus.Registered),"Данные зарегистрированного пассажира менять нельзя.");
        var passenger=new Passenger(id??s.NextId++,name,passport,contact);
        s.Passengers.RemoveAll(p=>p.Id==passenger.Id);s.Passengers.Add(passenger);return passenger;
    });
    public void DeletePassenger(int id) => repository.Update(s =>
    {
        Find(s.Passengers,p=>p.Id==id,"Пассажир");
        Require(!s.Tickets.Any(t=>t.PassengerId==id),"У пассажира есть билеты; удаление запрещено.");
        return s.Passengers.RemoveAll(p=>p.Id==id);
    });
    private void CheckSeat(AirportState s, Flight flight, int passenger, int? seat, ServiceClass cls, int? except=null)
    {
        Upcoming(flight);Find(s.Passengers,p=>p.Id==passenger,"Пассажир");
        var plane=Find(s.Airplanes,a=>a.Id==flight.AirplaneId,"Самолёт");
        Require(seat==null || seat>0 && seat<=plane.Capacity,"Номер места выходит за вместимость самолёта.");
        Require(s.Tickets.Count(t=>t.Id!=except && t.FlightId==flight.Id && Live(t))<plane.Capacity,"На рейсе нет свободных мест.");
        Require(Enum.IsDefined(cls),"Неизвестный класс обслуживания.");
        Require(seat==null || !s.Tickets.Any(t=>t.Id!=except && t.FlightId==flight.Id && Live(t) && t.Seat==seat),"Выбранное место занято.");
        Require(!s.Tickets.Any(t=>t.Id!=except && t.FlightId==flight.Id && Live(t) && t.PassengerId==passenger),"У пассажира уже есть действующий билет на этот рейс.");
    }
    public Ticket IssueTicket(int flightId,int passengerId,int? seat,ServiceClass cls) => repository.Update(s =>
    {
        var flight=Find(s.Flights,f=>f.Id==flightId,"Рейс");CheckSeat(s,flight,passengerId,seat,cls);
        int id=s.NextId++;var ticket=new Ticket(id,$"T{id:000000}",flightId,passengerId,seat??0,cls,TicketStatus.Active);
        s.Tickets.Add(ticket);return ticket;
    });
    public Ticket ChangeTicket(int id,int? seat,ServiceClass cls) => repository.Update(s =>
    {
        var ticket=Find(s.Tickets,t=>t.Id==id,"Билет");
        Require(ticket.Status==TicketStatus.Active,"Можно изменить только активный незарегистрированный билет.");
        var flight=Find(s.Flights,f=>f.Id==ticket.FlightId,"Рейс");CheckSeat(s,flight,ticket.PassengerId,seat,cls,id);
        var changed=ticket with {Seat=seat??0,Class=cls};s.Tickets[s.Tickets.IndexOf(ticket)]=changed;return changed;
    });
    public void CancelTicket(int id) => repository.Update(s =>
    {
        var ticket=Find(s.Tickets,t=>t.Id==id,"Билет");var flight=Find(s.Flights,f=>f.Id==ticket.FlightId,"Рейс");
        Require(ticket.Status!=TicketStatus.Cancelled,"Билет уже отменён.");
        Require(flight.Departure>Now,"Нельзя отменить билет после вылета.");
        s.Tickets[s.Tickets.IndexOf(ticket)]=ticket with {Status=TicketStatus.Cancelled};
        // Registration and boarding pass become invalid in the same saved operation.
        return s.Registrations.RemoveAll(r=>r.TicketId==id);
    });
    public FlightRegistration Register(int ticketId,string passport,decimal weight=0,int count=0) => repository.Update(s =>
    {
        var ticket=Find(s.Tickets,t=>t.Id==ticketId,"Билет");
        Require(ticket.Status==TicketStatus.Active,"Регистрация разрешена только для активного билета.");
        var flight=Find(s.Flights,f=>f.Id==ticket.FlightId,"Рейс");Upcoming(flight);
        var passenger=Find(s.Passengers,p=>p.Id==ticket.PassengerId,"Пассажир");
        Require(passenger.Passport==passport.Trim().ToUpperInvariant(),"Документ не совпадает с данными пассажира.");
        Require(!s.Registrations.Any(r=>r.TicketId==ticketId),"Пассажир уже зарегистрирован.");
        var plane=Find(s.Airplanes,a=>a.Id==flight.AirplaneId,"Самолёт");
        var (limit,pieces)=ticket.Class switch {ServiceClass.Economy=>(23,1),ServiceClass.Business=>(32,2),_=>(40,2)};
        Require(weight>=0 && count>=0 && (count==0)==(weight==0),"Укажите вес и количество мест багажа.");
        Require(weight<=limit && count<=pieces,"Превышена норма багажа выбранного класса.");
        int seat=ticket.Seat;
        if(seat==0)
        {
            var occupied=s.Tickets.Where(t=>t.FlightId==flight.Id && Live(t)).Select(t=>t.Seat).ToHashSet();
            int first=Math.Max(1,plane.Capacity/10),business=Math.Max(first,plane.Capacity/4);
            seat=Enumerable.Range(1,plane.Capacity).FirstOrDefault(n=>!occupied.Contains(n) && (ticket.Class switch {ServiceClass.First=>n<=first,ServiceClass.Business=>n>first&&n<=business,_=>n>business}));
            Require(seat>0,"Нет свободных мест в выбранном классе.");
        }
        int id=s.NextId++;
        var tags=Enumerable.Range(1,count).Select(n=>$"BG{id:000000}-{n:00}").ToArray();
        var registration=new FlightRegistration(id,ticketId,Now,$"BP{id:000000}",weight,count,tags);
        s.Registrations.Add(registration);s.Tickets[s.Tickets.IndexOf(ticket)]=ticket with {Status=TicketStatus.Registered,Seat=seat};return registration;
    });
}
