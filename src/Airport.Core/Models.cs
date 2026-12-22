namespace Airport.Core;
public enum TicketStatus
{
    Active,
    Registered,
    Cancelled
}

public enum FlightStatus
{
    Scheduled,
    Delayed,
    Cancelled,
    InProgress,
    Completed
}

public enum ServiceClass
{
    Economy,
    Business,
    First
}

// записи ссылаются друг на друга по идентификаторам
public sealed record AirportInfo(int Id, string Name, string Iata, string City);
public sealed record Airline(int Id, string Name, string Iata);
public sealed record Airplane(int Id, string Registration, string Model, int Capacity, int AirlineId);
public sealed record Flight(int Id, string Number, int AirlineId, int OriginId, int DestinationId, int AirplaneId, DateTime Departure, DateTime Arrival, FlightStatus Status);
public sealed record Passenger(int Id, string FullName, string Passport, string Contact);
public sealed record Ticket(int Id, string Number, int FlightId, int PassengerId, int Seat, ServiceClass Class, TicketStatus Status);
public sealed record FlightRegistration(int Id, int TicketId, DateTime RegisteredAt, string BoardingPass, decimal BaggageWeight = 0, int BaggageCount = 0, string[]? BaggageTags = null);
public enum MaintenanceStatus
{
    Planned,
    InProgress,
    Completed,
    Cancelled
}

public sealed record Maintenance(int Id, int AirplaneId, DateTime Start, DateTime End, string Type, MaintenanceStatus Status);
public sealed class AirportState
{
    public const string SheremetyevoIata = "SVO";

    // система находит основной аэропорт по его коду
    [System.Text.Json.Serialization.JsonIgnore]
    public int SheremetyevoId => Airports.Single(airport => airport.Iata == SheremetyevoIata).Id;

    public int NextId { get; set; } = 1;
    public List<AirportInfo> Airports { get; set; } = [];
    public List<Airline> Airlines { get; set; } = [];
    public List<Airplane> Airplanes { get; set; } = [];
    public List<Flight> Flights { get; set; } = [];
    public List<Passenger> Passengers { get; set; } = [];
    public List<Ticket> Tickets { get; set; } = [];
    public List<FlightRegistration> Registrations { get; set; } = [];
    public List<Maintenance> Maintenance { get; set; } = [];
}

public sealed class BusinessException(string message) : Exception(message);
