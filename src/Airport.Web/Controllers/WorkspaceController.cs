using System.Globalization;
using System.Text;
using Airport.Core;
using Airport.Web.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;
using Airport.Web.Security;

namespace Airport.Web.Controllers;
[Authorize]
public sealed class WorkspaceController(AirportService service,CatalogService catalog) : Controller
{
    private static readonly string[] Sections=["flights","passengers","tickets","registrations","airplanes","references","maintenance"];
    // контроллер проверяет доступ к разделу и передаёт шаблону фильтры и выбранную запись
    [HttpGet("/")]
    [HttpGet("/{section}")]
    public IActionResult Index(string? section=null,int? edit=null,int? flight=null,string? message=null,string? ticketSearch=null,string? catalogTab=null,
        DateOnly? departureDate=null,FlightStatus? statusFilter=null,string? flightNumber=null)
    {
        string role=StaffAccess.Role(User);section??=StaffAccess.Home(role);
        if(!Sections.Contains(section))return NotFound();
        if(!StaffAccess.View(role,section))return Forbid();
        if(edit!=null && (section=="flights"&&role!=StaffAccess.Dispatcher || section=="airplanes"&&role!=StaffAccess.Technician || section=="tickets"&&role!=StaffAccess.Cashier))return Forbid();
        return View("Index",new Workspace{Section=section,State=service.Snapshot(),EditId=edit,FlightFilter=flight,
            CatalogTab=section=="references" && catalogTab is "airports" or "airlines" ? catalogTab : null,
            Message=message,TicketSearch=ticketSearch?.Trim()??"",DepartureDate=departureDate,
            StatusFilter=statusFilter,FlightNumber=flightNumber?.Trim()??""});
    }
    // контроллер проверяет раздел и право сотрудника на операцию
    [HttpPost("/operate")]
    public IActionResult Operate([FromQuery] DateOnly? departureDate, [FromQuery] FlightStatus? statusFilter, [FromQuery] string? flightNumber)
    {
        var f=Request.Form;string section=f["section"].ToString();
        if(!Sections.Contains(section))return BadRequest();
        string operation=f["operation"].ToString();
        if(StaffAccess.Section(operation)!=section || !StaffAccess.Execute(StaffAccess.Role(User),operation))return Forbid();
        var catalogTab = operation switch
        {
            "save-airport" or "delete-airport" => "airports",
            "save-airline" or "delete-airline" => "airlines",
            _ => null
        };
        string Text(string key)=>f[key].ToString();
        int Number(string key)=>int.TryParse(Text(key),out int n)?n:throw new BusinessException("Проверьте числовое поле: "+key);
        int? Seat()=>string.IsNullOrWhiteSpace(Text("Seat"))?null:Number("Seat");
        decimal Weight()=>string.IsNullOrWhiteSpace(Text("BaggageWeight"))?0:decimal.TryParse(Text("BaggageWeight").Replace(',','.'),NumberStyles.Number,CultureInfo.InvariantCulture,out var w)?w:throw new BusinessException("Укажите вес багажа.");
        int? id=int.TryParse(Text("Id"),out int parsed)?parsed:null;
        int? flightFilter = section=="registrations" && int.TryParse(Text("flight"), out int selectedFlight)
            ? selectedFlight : null;
        int RequiredId()=>id??throw new BusinessException("Запись не выбрана.");
        DateTime Date(string key)=>DateTime.TryParseExact(Text(key),"yyyy-MM-ddTHH:mm",CultureInfo.InvariantCulture,DateTimeStyles.None,out var date)?date:throw new BusinessException("Укажите дату и время.");
        try
        {
            string message="Изменения сохранены.";
            switch(Text("operation"))
            {
                case "save-flight":
                    var flight = service.SaveFlight(id,Text("Number"),Number("AirlineId"),Number("OriginId"),Number("DestinationId"),Number("AirplaneId"),Date("Departure"),Date("Arrival"),(FlightStatus)Number("Status"));
                    if (flight.Status == FlightStatus.Cancelled)
                        message = "Рейс отменён. Его билеты и посадочные талоны аннулированы.";
                    break;
                case "delete-flight":service.DeleteFlight(RequiredId());break;
                case "save-passenger":service.SavePassenger(id,Text("FullName"),Text("Passport"),Text("Contact"));break;
                case "delete-passenger":service.DeletePassenger(RequiredId());break;
                case "save-airplane":service.SaveAirplane(id,Text("Registration"),Text("Model"),Number("Capacity"),Number("AirlineId"));break;
                case "delete-airplane":service.DeleteAirplane(RequiredId());break;
                case "issue-ticket":var t=service.IssueTicket(Number("FlightId"),Number("PassengerId"),Seat(),(ServiceClass)Number("Class"));message="Оформлен билет "+t.Number;break;
                case "change-ticket":service.ChangeTicket(RequiredId(),Seat(),(ServiceClass)Number("Class"));break;
                case "cancel-ticket":service.CancelTicket(RequiredId());message="Билет отменён. Регистрация и посадочный талон аннулированы.";break;
                case "register":var r=service.Register(Number("TicketId"),Text("Passport"),Weight(),string.IsNullOrWhiteSpace(Text("BaggageCount"))?0:Number("BaggageCount"));message="Регистрация выполнена. Талон "+r.BoardingPass;section="registrations";break;
                case "availability":message=service.IsAirplaneAvailable(Number("AirplaneId"),Date("Departure"),Date("Arrival"))?"Самолёт доступен в выбранный период.":"Самолёт занят рейсом или техническим обслуживанием.";break;
                case "save-airport":catalog.SaveAirport(id,Text("Name"),Text("Iata"),Text("City"));break;
                case "delete-airport":catalog.DeleteAirport(RequiredId());break;
                case "save-airline":catalog.SaveAirline(id,Text("Name"),Text("Iata"));break;
                case "delete-airline":catalog.DeleteAirline(RequiredId());break;
                case "save-maintenance":catalog.SaveMaintenance(id,Number("AirplaneId"),Date("Departure"),Date("Arrival"),Text("Type"),(MaintenanceStatus)Number("Status"));break;
                case "delete-maintenance":catalog.DeleteMaintenance(RequiredId());break;
                default:return BadRequest();
            }
            // после сохранения контроллер возвращает сотрудника к прежним фильтрам
            return RedirectToAction(nameof(Index),new {section,message,flight=flightFilter,catalogTab,
                departureDate=departureDate?.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture),statusFilter,flightNumber});
        }
        // при ошибке форма сохраняет введённые значения
        catch(BusinessException ex)
        {
            Response.StatusCode=400;
            return View("Index",new Workspace{Section=section,State=service.Snapshot(),EditId=id,Posted=f,Error=ex.Message,CatalogTab=catalogTab,
                FlightFilter=flightFilter,TicketSearch=Text("ticketSearch").Trim(),DepartureDate=departureDate,
                StatusFilter=statusFilter,FlightNumber=flightNumber?.Trim()??""});
        }
    }
    // сотрудник стойки может открыть талон или скачать его как текст
    [HttpGet("/boarding-pass/{id:int}")]
    public IActionResult BoardingPass(int id,bool download=false)
    {
        if(StaffAccess.Role(User)!=StaffAccess.Registrar)return Forbid();
        var s=service.Snapshot();var r=s.Registrations.FirstOrDefault(r=>r.Id==id);
        if(r==null)return NotFound("Действующая регистрация не найдена.");
        var t=s.Tickets.FirstOrDefault(t=>t.Id==r.TicketId && t.Status==TicketStatus.Registered);
        var f=t==null?null:s.Flights.FirstOrDefault(f=>f.Id==t.FlightId && f.Status!=FlightStatus.Cancelled);
        if(t==null || f==null)return NotFound("Действующая регистрация не найдена.");
        var p=s.Passengers.First(p=>p.Id==t.PassengerId);
        string text=$"ПОСАДОЧНЫЙ ТАЛОН\n{r.BoardingPass}\nПассажир: {p.FullName}\nРейс: {f.Number}\nВылет: {f.Departure:dd.MM.yyyy HH:mm}\nМесто: {t.Seat}\nКласс: {Workspace.Classes[(int)t.Class]}\nРегистрация: {r.RegisteredAt:g}";
        text+=$"\nБагаж: {Workspace.FormatBaggageWeight(r.BaggageWeight)} кг, мест: {r.BaggageCount}\nБирки: {string.Join(", ",r.BaggageTags??[])}";
        return download?File(Encoding.UTF8.GetBytes(text),"text/plain; charset=utf-8",r.BoardingPass+".txt"):Content(text,"text/plain; charset=utf-8");
    }
    [HttpGet("/error")]
    public IActionResult Error()=>Problem("Не удалось выполнить операцию. Проверьте доступ к файлу данных; существующие данные не сбрасывались.");
}
