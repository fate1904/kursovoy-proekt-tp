using Airport.Core;
using NUnit.Framework;

namespace Airport.Tests;

[TestFixture]
public sealed class WorkflowTests
{
    private string folder = null!;
    private JsonRepository repository = null!;
    private AirportService service = null!;
    private DateTime now;

    // каждый тест использует временный файл и фиксированное время
    [SetUp]
    public void Setup()
    {
        folder = Path.Combine(Path.GetTempPath(), "airport-tests-" + Guid.NewGuid());
        repository = new JsonRepository(Path.Combine(folder, "airport.json"));
        now = new DateTime(2030, 1, 10, 10, 0, 0);
        DemoData.Initialize(repository, now);
        service = new AirportService(repository, () => now);
    }

    [TearDown]
    public void Cleanup()
    {
        if (Directory.Exists(folder))
            Directory.Delete(folder, true);
    }

    private Ticket Issue(int seat = 31, int passenger = 8) =>
        service.IssueTicket(7, passenger, seat, ServiceClass.Economy);

    private Flight Flight() => service.Snapshot().Flights.Single(flight => flight.Number == "UA101");

    [Test]
    public void IssueRegisterPersistAndList()
    {
        var t = Issue(32);
        Assert.That(t.Status, Is.EqualTo(TicketStatus.Active));
        var r = service.Register(t.Id, "4500123456");
        var reloaded = new AirportService(new JsonRepository(Path.Combine(folder, "airport.json"))).Snapshot();
        Assert.Multiple(() =>
        {
            Assert.That(reloaded.Tickets.Single().Status, Is.EqualTo(TicketStatus.Registered));
            Assert.That(reloaded.Registrations.Single().TicketId, Is.EqualTo(t.Id));
            Assert.That(r.RegisteredAt, Is.EqualTo(now));
            Assert.That(r.BoardingPass, Does.StartWith("BP"));
            Assert.That(reloaded.Tickets.Single().Seat, Is.EqualTo(32));
        });
    }

    [Test]
    public void OccupiedSeatIsRejectedWithoutChangingFile()
    {
        Issue();
        var p = service.SavePassenger(null, "Петров Пётр", "4500123457", "");
        string before = File.ReadAllText(Path.Combine(folder, "airport.json"));
        Assert.Throws<BusinessException>(() => Issue(31, p.Id));
        Assert.That(File.ReadAllText(Path.Combine(folder, "airport.json")), Is.EqualTo(before));
    }

    [Test]
    public void OnePassengerCannotBuyTwoActiveTicketsOnSameFlight()
    {
        Issue();
        Assert.Throws<BusinessException>(() => Issue(32));
    }

    [Test]
    public void IssuingOrChangingTicketRejectsSeatFromAnotherClass()
    {
        Assert.Throws<BusinessException>(() => Issue(12));
        var ticket = Issue();
        Assert.Throws<BusinessException>(() => service.ChangeTicket(ticket.Id, 12, ServiceClass.Economy));
        Assert.That(service.Snapshot().Tickets.Single(), Is.EqualTo(ticket));
    }

    [Test]
    public void WrongPassportDoesNotRegisterOrChangeTicket()
    {
        var t = Issue();
        Assert.Throws<BusinessException>(() => service.Register(t.Id, "4500123457"));
        Assert.Throws<BusinessException>(() => service.Register(t.Id, "4500123456 "));
        Assert.That(service.Snapshot().Registrations, Is.Empty);
        Assert.That(service.Snapshot().Tickets.Single().Status, Is.EqualTo(TicketStatus.Active));
    }

    [Test]
    public void DuplicateRegistrationIsRejected()
    {
        var t = Issue();
        service.Register(t.Id, "4500123456");
        Assert.Throws<BusinessException>(() => service.Register(t.Id, "4500123456"));
        Assert.That(service.Snapshot().Registrations, Has.Count.EqualTo(1));
    }

    [Test]
    public void CancellationInvalidatesBoardingPassAndFreesSeat()
    {
        var t = Issue();
        service.Register(t.Id, "4500123456");
        service.CancelTicket(t.Id);
        Assert.That(service.Snapshot().Registrations, Is.Empty);
        Assert.That(service.Snapshot().Tickets.Single().Status, Is.EqualTo(TicketStatus.Cancelled));
        Assert.That(Issue().Status, Is.EqualTo(TicketStatus.Active));
    }

    [Test]
    public void ActiveTicketCanChangeSeatAndClass()
    {
        var t = Issue();
        var changed = service.ChangeTicket(t.Id, 13, ServiceClass.Business);
        Assert.That(changed.Seat, Is.EqualTo(13));
        Assert.That(changed.Class, Is.EqualTo(ServiceClass.Business));
    }

    [Test]
    public void AfterDepartureIssueRegisterAndCancelAreRejected()
    {
        var t = Issue();
        now = Flight().Departure;
        Assert.Throws<BusinessException>(() => service.Register(t.Id, "4500123456"));
        Assert.Throws<BusinessException>(() => service.CancelTicket(t.Id));
        Assert.Throws<BusinessException>(() => Issue(32));
    }

    [Test]
    public void FlightCancellationInvalidatesRegisteredAndUnassignedTickets()
    {
        var registered = Issue();
        service.Register(registered.Id, "4500123456");
        var person = service.SavePassenger(null, "Другой пассажир", "4500123458", "");
        service.IssueTicket(7, person.Id, null, ServiceClass.Economy);
        var f = Flight();
        service.SaveFlight(f.Id, f.Number, 4, 1, 2, 5, f.Departure, f.Arrival, FlightStatus.Cancelled);
        var state = repository.Read();
        Assert.That(state.Registrations, Is.Empty);
        Assert.That(state.Tickets.Select(t => t.Status), Is.All.EqualTo(TicketStatus.Cancelled));
        service.SaveFlight(f.Id, f.Number, 4, 1, 2, 5, f.Departure, f.Arrival, FlightStatus.Scheduled);
        Assert.That(repository.Read().Tickets.Select(t => t.Status), Is.All.EqualTo(TicketStatus.Cancelled));
    }

    [Test]
    public void ScheduledFlightChangesStatusAtDepartureAndArrival()
    {
        var flight = Flight();
        now = flight.Departure.AddTicks(-1);
        service.UpdateFlightStatuses();
        Assert.That(Flight().Status, Is.EqualTo(FlightStatus.Scheduled));

        now = flight.Departure;
        service.UpdateFlightStatuses();
        Assert.That(Flight().Status, Is.EqualTo(FlightStatus.InProgress));

        now = flight.Arrival;
        Assert.Throws<BusinessException>(() => service.SaveFlight(flight.Id, flight.Number,
            flight.AirlineId, flight.OriginId, flight.DestinationId, flight.AirplaneId,
            flight.Departure, flight.Arrival, FlightStatus.InProgress));
        service.UpdateFlightStatuses();
        Assert.That(Flight().Status, Is.EqualTo(FlightStatus.Completed));
    }

    [Test]
    public void OverlappingFlightRejectedButBoundaryIsAvailable()
    {
        var f = Flight();
        Assert.That(service.IsAirplaneAvailable(5, f.Departure.AddMinutes(1), f.Arrival), Is.False);
        Assert.Throws<BusinessException>(() => service.SaveFlight(null, "UA102", 4, 1, 3, 5, f.Departure.AddMinutes(10), f.Arrival.AddHours(1), FlightStatus.Scheduled));
        Assert.That(service.IsAirplaneAvailable(5, f.Arrival, f.Arrival.AddHours(1)), Is.True);
    }

    [Test]
    public void FlightAndPassengerCrudWorksAndPersists()
    {
        var f = Flight();
        var created = service.SaveFlight(null, "UA200", 4, 1, 3, 6, f.Departure, f.Arrival, FlightStatus.Scheduled);
        var changed = service.SaveFlight(created.Id, "UA201", 4, 1, 3, 6, f.Departure.AddDays(1), f.Arrival.AddDays(1), FlightStatus.Delayed);
        Assert.That(changed.Number, Is.EqualTo("UA201"));
        service.DeleteFlight(created.Id);
        var p = service.SavePassenger(null, "Новый пассажир", "0123456789", "");
        service.SavePassenger(p.Id, "Новое имя", "0123456789", "test");
        Assert.That(service.Snapshot().Passengers.Single(x => x.Id == p.Id).FullName, Is.EqualTo("Новое имя"));
        service.DeletePassenger(p.Id);
        Assert.That(service.Snapshot().Passengers.Any(x => x.Id == p.Id), Is.False);
    }

    [Test]
    public void DuplicatePassportAndDeletionOfReferencedPassengerAreRejected()
    {
        foreach (var invalid in new[] { "123456789", "12345678901", "4500 123456", "450012345X", " 4500123456" })
            Assert.Throws<BusinessException>(() => service.SavePassenger(null, "Другой", invalid, ""));
        Assert.Throws<BusinessException>(() => service.SavePassenger(8, "Другой", "4500 123456", ""));
        Assert.Throws<BusinessException>(() => service.SavePassenger(null, "Другой", "4500123456", ""));
        Issue();
        Assert.Throws<BusinessException>(() => service.DeletePassenger(8));
    }

    [Test]
    public void AirplaneCrudAndCapacityConstraints()
    {
        var plane = service.SaveAirplane(null, "TEST-PLANE", "Модель", 10, 4);
        service.SaveAirplane(plane.Id, "TEST-PLANE", "Изменённая модель", 20, 4);
        service.DeleteAirplane(plane.Id);
        Issue(120);
        Assert.Throws<BusinessException>(() => service.SaveAirplane(5, "RA-73101", "Модель", 100, 4));
        Assert.Throws<BusinessException>(() => service.DeleteAirplane(5));
        Assert.Throws<BusinessException>(() => service.SaveAirplane(null, "RA-73101", "Модель", 120, 4));
    }

    [Test]
    public void RouteMustIncludeSheremetyevo()
    {
        var flight = Flight();
        Assert.Throws<BusinessException>(() => service.SaveFlight(
            null, "UA402", 4, 2, 3, 6, flight.Departure, flight.Arrival, FlightStatus.Scheduled));
        Assert.Throws<BusinessException>(() => service.SaveFlight(
            flight.Id, flight.Number, 4, 2, 3, 5, flight.Departure, flight.Arrival, flight.Status));
        Assert.That(Flight(), Is.EqualTo(flight));
    }

    [Test]
    public void ArrivalTicketCanBeSoldButCannotBeRegisteredAtSheremetyevo()
    {
        var state = repository.Read();
        var arrival = state.Flights.Single(flight => flight.DestinationId == state.SheremetyevoId);
        var ticket = service.IssueTicket(arrival.Id, 8, 31, ServiceClass.Economy);

        Assert.That(AirportService.CanRegister(state, arrival, now), Is.False);
        Assert.Throws<BusinessException>(() => service.Register(ticket.Id, "4500123456"));
        Assert.That(repository.Read().Tickets.Single(), Is.EqualTo(ticket));
        Assert.That(repository.Read().Registrations, Is.Empty);
    }

    [Test]
    public void AssignSeatAndBaggage()
    {
        var t = service.IssueTicket(7, 8, null, ServiceClass.Economy);
        var r = service.Register(t.Id, "4500123456", 20, 1);
        Assert.That(service.Snapshot().Tickets.Single().Seat, Is.GreaterThan(0));
        Assert.That(r.BaggageTags, Has.Length.EqualTo(1));
        Assert.That(repository.Read().Registrations.Single().BaggageWeight, Is.EqualTo(20));
    }

    [Test]
    public void ExcessBaggageDoesNotRegister()
    {
        var t = service.IssueTicket(7, 8, null, ServiceClass.Economy);
        Assert.Throws<BusinessException>(() => service.Register(t.Id, "4500123456", 24, 1));
        Assert.That(service.Snapshot().Tickets.Single().Seat, Is.Zero);
        Assert.That(service.Snapshot().Registrations, Is.Empty);
    }
}
