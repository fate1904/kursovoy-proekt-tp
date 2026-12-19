using Airport.Core;
using NUnit.Framework;

namespace Airport.Tests;

[TestFixture]
public sealed class CatalogTests
{
    private string directory = null!;
    private JsonRepository repo = null!;
    private CatalogService catalog = null!;
    private AirportService service = null!;
    private readonly DateTime now = new(2030, 1, 10, 10, 0, 0);

    [SetUp]
    public void Setup()
    {
        directory = Path.Combine(Path.GetTempPath(), "airport-catalog-" + Guid.NewGuid());
        repo = new(Path.Combine(directory, "data.json"));
        DemoData.Initialize(repo, now);
        catalog = new(repo, () => now);
        service = new(repo, () => now);
    }

    [TearDown]
    public void Cleanup()
    {
        if (Directory.Exists(directory))
            Directory.Delete(directory, true);
    }

    [Test]
    public void AirportCrudAndUniqueCode()
    {
        var a = catalog.SaveAirport(null, "Новый аэропорт", "AAA", "Город");
        catalog.SaveAirport(a.Id, "Новое название", "AAB", "Город");
        Assert.Throws<BusinessException>(() => catalog.SaveAirport(null, "Копия", "AAB", "Город"));
        catalog.DeleteAirport(a.Id);
        Assert.That(repo.Read().Airports.Any(x => x.Id == a.Id), Is.False);
    }

    [Test]
    public void AirlineCrudAndUniqueCode()
    {
        var a = catalog.SaveAirline(null, "Перевозчик", "XY");
        catalog.SaveAirline(a.Id, "Другое название", "XZ");
        Assert.Throws<BusinessException>(() => catalog.SaveAirline(null, "Копия", "XZ"));
        catalog.DeleteAirline(a.Id);
    }

    [Test]
    public void ReferencedCatalogRecordsCannotBeDeleted()
    {
        Assert.Throws<BusinessException>(() => catalog.DeleteAirport(1));
        Assert.Throws<BusinessException>(() => catalog.DeleteAirline(4));
    }

    [Test]
    public void MaintenanceBlocksPlaneAndFlight()
    {
        var start = now.AddDays(4);
        catalog.SaveMaintenance(null, 6, start, start.AddHours(2), "Проверка", MaintenanceStatus.Planned);
        Assert.That(service.IsAirplaneAvailable(6, start, start.AddHours(1)), Is.False);
        Assert.Throws<BusinessException>(() =>
            service.SaveFlight(null, "UA900", 4, 1, 2, 6, start, start.AddHours(1), FlightStatus.Scheduled));
    }

    [Test]
    public void MaintenanceCannotOverlapFlight()
    {
        var f = repo.Read().Flights.Single(flight => flight.Number == "UA101");
        Assert.Throws<BusinessException>(() =>
            catalog.SaveMaintenance(null, 5, f.Departure, f.Arrival, "Проверка", MaintenanceStatus.Planned));
    }

    [Test]
    public void MaintenanceHistoryIsRetained()
    {
        var start = now.AddDays(-2);
        var m = catalog.SaveMaintenance(null, 6, start, start.AddHours(2), "Осмотр", MaintenanceStatus.Completed);
        Assert.Throws<BusinessException>(() => catalog.DeleteMaintenance(m.Id));
        Assert.That(repo.Read().Maintenance, Has.Count.EqualTo(1));
    }

    [TestCase(MaintenanceStatus.Planned)]
    [TestCase(MaintenanceStatus.InProgress)]
    [TestCase(MaintenanceStatus.Cancelled)]
    public void CompletedMaintenanceCannotReturnToAnotherStatus(MaintenanceStatus status)
    {
        var start = now.AddDays(-2);
        var end = start.AddHours(2);
        var entry = catalog.SaveMaintenance(null, 6, start, end, "Осмотр", MaintenanceStatus.Completed);
        Assert.Throws<BusinessException>(() => catalog.SaveMaintenance(entry.Id, 6, start, end, "Осмотр", status));
        Assert.Throws<BusinessException>(() => catalog.DeleteMaintenance(entry.Id));
        Assert.That(repo.Read().Maintenance.Single(), Is.EqualTo(entry));
    }

    [Test]
    public void CompletedMaintenanceKeepsItsPlaneAndTime()
    {
        var start = now.AddHours(-2);
        var end = now.AddHours(-1);
        var entry = catalog.SaveMaintenance(null, 6, start, end, "Осмотр", MaintenanceStatus.Completed);

        Assert.Throws<BusinessException>(() =>
            catalog.SaveMaintenance(entry.Id, 5, start, end, entry.Type, entry.Status));
        Assert.Throws<BusinessException>(() =>
            catalog.SaveMaintenance(entry.Id, 6, start.AddHours(-1), end, entry.Type, entry.Status));
        Assert.That(repo.Read().Maintenance.Single(), Is.EqualTo(entry));
    }

    [Test]
    public void FutureMaintenanceCannotBeSavedAsCompleted()
    {
        Assert.Throws<BusinessException>(() => catalog.SaveMaintenance(
            null, 6, now.AddHours(1), now.AddHours(2), "Осмотр", MaintenanceStatus.Completed));
        Assert.That(repo.Read().Maintenance, Is.Empty);
    }

    [Test]
    public void PlannedMaintenanceCanBeChangedAndDeleted()
    {
        var start = now.AddDays(4);
        var m = catalog.SaveMaintenance(null, 6, start, start.AddHours(2), "Осмотр", MaintenanceStatus.Planned);
        catalog.SaveMaintenance(m.Id, 6, start.AddDays(1), start.AddDays(1).AddHours(2), "Регламент", MaintenanceStatus.Planned);
        catalog.DeleteMaintenance(m.Id);
        Assert.That(repo.Read().Maintenance, Is.Empty);
    }
}
