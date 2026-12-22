using Airport.Core;

namespace Airport.Web;

// служба сверяет расписание с текущим временем при запуске и каждые 15 секунд
public sealed class FlightStatusUpdater(AirportService service, ILogger<FlightStatusUpdater> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(15));
        do
        {
            try
            {
                service.UpdateFlightStatuses();
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Ошибка при обновлении статусов рейсов.");
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
