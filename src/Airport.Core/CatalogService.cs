using System.Text.RegularExpressions;

namespace Airport.Core;
public sealed class CatalogService(IAirportRepository repository, Func<DateTime>? clock = null)
{
    private static void Require(bool ok, string message)
    {
        if (!ok)
            throw new BusinessException(message);
    }

    private static string Text(string value)
    {
        value = value.Trim();
        Require(value.Length is> 0 and <= 150, "Заполните поля, не более 150 символов.");
        return value;
    }

    // система проверяет уникальность кода и защищает запись основного аэропорта от изменений
    public AirportInfo SaveAirport(int? id, string name, string iata, string city) => repository.Update(s =>
    {
        name = Text(name);
        city = Text(city);
        iata = iata.Trim().ToUpperInvariant();
        Require(Regex.IsMatch(iata, "^[A-Z]{3}$"), "Код аэропорта должен содержать три латинские буквы.");
        Require(id == null || s.Airports.Any(a => a.Id == id), "Аэропорт не найден.");
        Require(!s.Airports.Any(a => a.Id == id && a.Iata == AirportState.SheremetyevoIata),
            "Основной аэропорт Шереметьево нельзя изменить.");
        Require(!s.Airports.Any(a => a.Id != id && a.Iata == iata), "Код аэропорта уже используется.");
        var a = new AirportInfo(id ?? s.NextId++, name, iata, city);
        s.Airports.RemoveAll(x => x.Id == a.Id);
        s.Airports.Add(a);
        return a;
    });
    public void DeleteAirport(int id) => repository.Update(s =>
    {
        Require(!s.Airports.Any(a => a.Id == id && a.Iata == AirportState.SheremetyevoIata),
            "Основной аэропорт Шереметьево нельзя удалить.");
        Require(!s.Flights.Any(f => f.OriginId == id || f.DestinationId == id), "Аэропорт используется в рейсах.");
        Require(s.Airports.Any(a => a.Id == id), "Аэропорт не найден.");
        return s.Airports.RemoveAll(a => a.Id == id);
    });
    public Airline SaveAirline(int? id, string name, string iata) => repository.Update(s =>
    {
        name = Text(name);
        iata = iata.Trim().ToUpperInvariant();
        Require(Regex.IsMatch(iata, "^[A-Z0-9]{2}$"), "Код авиакомпании должен содержать два латинских символа.");
        Require(id == null || s.Airlines.Any(a => a.Id == id), "Авиакомпания не найдена.");
        Require(!s.Airlines.Any(a => a.Id != id && a.Iata == iata), "Код авиакомпании уже используется.");
        var a = new Airline(id ?? s.NextId++, name, iata);
        s.Airlines.RemoveAll(x => x.Id == a.Id);
        s.Airlines.Add(a);
        return a;
    });
    public void DeleteAirline(int id) => repository.Update(s =>
    {
        Require(!s.Flights.Any(f => f.AirlineId == id) && !s.Airplanes.Any(a => a.AirlineId == id), "Авиакомпания используется в рейсах или самолётах.");
        Require(s.Airlines.Any(a => a.Id == id), "Авиакомпания не найдена.");
        return s.Airlines.RemoveAll(a => a.Id == id);
    });
    // система сверяет время плановых и текущих работ с расписанием рейсов и других работ
    public Maintenance SaveMaintenance(int? id, int plane, DateTime start, DateTime end, string type, MaintenanceStatus status) => repository.Update(s =>
    {
        type = Text(type);
        Require(Enum.IsDefined(status), "Неизвестный статус обслуживания.");
        Require(end > start, "Окончание должно быть позже начала.");
        Require(status != MaintenanceStatus.Completed || end <= (clock?.Invoke() ?? DateTime.Now),
            "Время окончания технического обслуживания ещё не наступило.");
        Require(s.Airplanes.Any(a => a.Id == plane), "Самолёт не найден.");
        if (id.HasValue)
        {
            // система запрещает менять статус завершённого обслуживания
            var previous = s.Maintenance.FirstOrDefault(m => m.Id == id) ?? throw new BusinessException("Обслуживание не найдено.");
            Require(previous.Status != MaintenanceStatus.Completed || status == MaintenanceStatus.Completed, "Статус завершённого технического обслуживания изменить нельзя.");
            Require(previous.Status != MaintenanceStatus.Completed ||
                (previous.AirplaneId == plane && previous.Start == start && previous.End == end),
                "Самолёт и период завершённого технического обслуживания изменить нельзя.");
        }

        bool active = status is MaintenanceStatus.Planned or MaintenanceStatus.InProgress;
        Require(!active || !s.Flights.Any(f => f.AirplaneId == plane && f.Status != FlightStatus.Cancelled && start < f.Arrival && end > f.Departure), "Период обслуживания пересекается с рейсом.");
        Require(!active || !s.Maintenance.Any(m => m.Id != id && m.AirplaneId == plane && m.Status is MaintenanceStatus.Planned or MaintenanceStatus.InProgress && start < m.End && end > m.Start), "Период пересекается с другим обслуживанием.");
        var m = new Maintenance(id ?? s.NextId++, plane, start, end, type, status);
        s.Maintenance.RemoveAll(x => x.Id == m.Id);
        s.Maintenance.Add(m);
        return m;
    });
    public void DeleteMaintenance(int id) => repository.Update(s =>
    {
        var m = s.Maintenance.FirstOrDefault(m => m.Id == id) ?? throw new BusinessException("Обслуживание не найдено.");
        Require(m.Status == MaintenanceStatus.Planned, "Удалить можно только запланированное обслуживание.");
        return s.Maintenance.RemoveAll(m => m.Id == id);
    });
}
