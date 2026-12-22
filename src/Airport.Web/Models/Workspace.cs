using Airport.Core;
namespace Airport.Web.Models;

public sealed class Workspace
{
    public required string Section { get; init; }
    public required AirportState State { get; init; }
    public int? EditId { get; init; }
    public string? CatalogTab { get; init; }
    public int? FlightFilter { get; init; }
    public string TicketSearch { get; init; } = "";
    public DateOnly? DepartureDate { get; init; }
    public FlightStatus? StatusFilter { get; init; }
    public string FlightNumber { get; init; } = "";
    public string? Error { get; init; }
    public string? Message { get; init; }
    public IFormCollection? Posted { get; init; }
    // при ошибке форма показывает введённое значение, при первом открытии берёт его из записи
    public string Value(string key,object? fallback=null) => Posted?.ContainsKey(key)==true
        ? Posted[key].ToString() : fallback?.ToString() ?? "";
    public static string FormatBaggageWeight(decimal weight) =>
        weight.ToString("F2", System.Globalization.CultureInfo.GetCultureInfo("ru-RU"));

    // шаблон выбирает подпись по номеру статуса или класса
    public static readonly string[] FlightLabels=["По расписанию","Задержан","Отменён","Выполняется","Завершён"];
    public static readonly string[] TicketLabels=["Активен","Зарегистрирован","Отменён"];
    public static readonly string[] Classes=["Эконом","Бизнес","Первый"];
    public static readonly string[] MaintenanceLabels=["Запланировано","В работе","Завершено","Отменено"];
}
