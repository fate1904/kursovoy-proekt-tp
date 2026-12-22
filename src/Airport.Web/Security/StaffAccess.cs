using System.Security.Claims;
namespace Airport.Web.Security;

public static class StaffAccess
{
    public const string Dispatcher="dispatcher", Cashier="cashier", Registrar="registrar", Technician="technician", Administrator="admin";
    public static readonly Dictionary<string,string> Names=new(){[Dispatcher]="Диспетчер",[Cashier]="Кассир",[Registrar]="Стойка регистрации",[Technician]="Технический специалист",[Administrator]="Администратор"};
    public static string Role(ClaimsPrincipal user)=>user.FindFirstValue(ClaimTypes.Role)??"";
    public static string Home(string role)=>role switch{Cashier=>"tickets",Registrar=>"registrations",Technician=>"airplanes",Administrator=>"references",_=>"flights"};
    // меню и контроллер используют одни и те же правила доступа
    public static bool View(string role,string section)=>section switch
    {
        "flights"=>role is Dispatcher or Cashier or Registrar,
        "passengers"=>role==Cashier,
        "tickets"=>role is Cashier or Registrar,
        "registrations"=>role==Registrar,
        "airplanes"=>role is Dispatcher or Technician,
        "maintenance"=>role==Technician,
        "references"=>role==Administrator,
        _=>false
    };
    public static string? Section(string operation)=>operation switch
    {
        "save-flight" or "delete-flight"=>"flights",
        "save-passenger" or "delete-passenger"=>"passengers",
        "issue-ticket" or "change-ticket" or "cancel-ticket"=>"tickets",
        "register"=>"registrations",
        "save-airplane" or "delete-airplane" or "availability"=>"airplanes",
        "save-maintenance" or "delete-maintenance"=>"maintenance",
        "save-airport" or "delete-airport" or "save-airline" or "delete-airline"=>"references",
        _=>null
    };
    // сервер отдельно проверяет право на каждую операцию
    public static bool Execute(string role,string operation)=>operation switch
    {
        "save-flight" or "delete-flight"=>role==Dispatcher,
        "save-passenger" or "delete-passenger" or "issue-ticket" or "change-ticket" or "cancel-ticket"=>role==Cashier,
        "register"=>role==Registrar,
        "save-airplane" or "delete-airplane" or "save-maintenance" or "delete-maintenance"=>role==Technician,
        "availability"=>role is Dispatcher or Technician,
        "save-airport" or "delete-airport" or "save-airline" or "delete-airline"=>role==Administrator,
        _=>false
    };
}
