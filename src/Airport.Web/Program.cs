using Airport.Core;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using System.Threading.RateLimiting;
using Airport.Web.Security;
using Airport.Web;
using System.Diagnostics;

var builder = WebApplication.CreateBuilder(args);
// при каждом запуске сервер меняет идентификатор, поэтому старые сеансы теряют силу
const string appInstanceKey = "airport-app-instance";
var appInstance = Guid.NewGuid().ToString();
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(options =>
{
    options.LoginPath = "/login";
    options.AccessDeniedPath = "/access-denied";
    options.Cookie.Name = "Airport.Session";
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Strict;
    options.ExpireTimeSpan = TimeSpan.FromHours(8);
    options.SlidingExpiration = false;
    options.Events.OnSigningIn = context =>
    {
        context.Properties.Items[appInstanceKey] = appInstance;
        return Task.CompletedTask;
    };
    options.Events.OnValidatePrincipal = async context =>
    {
        if (context.Properties.Items.TryGetValue(appInstanceKey, out var savedInstance) && savedInstance == appInstance)
            return;

        context.RejectPrincipal();
        await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
    };
});
builder.Services.AddAuthorization();
// сервер ограничивает число попыток входа с одного адреса
builder.Services.AddRateLimiter(o=>{o.RejectionStatusCode=429;o.AddPolicy("login",c=>RateLimitPartition.GetFixedWindowLimiter(c.Connection.RemoteIpAddress?.ToString()??"local",_=>new FixedWindowRateLimiterOptions{PermitLimit=10,Window=TimeSpan.FromMinutes(1),QueueLimit=0}));});
// сервер проверяет защитный токен при отправке форм
builder.Services.AddControllersWithViews(o => o.Filters.Add(new AutoValidateAntiforgeryTokenAttribute()));
// приложение хранит настройки подключения отдельно от исходного кода
string dataDirectory = Path.Combine(builder.Environment.ContentRootPath, "data");
string? testDataPath = builder.Environment.IsEnvironment("Testing")
    ? builder.Configuration["DataPath"] ?? throw new InvalidOperationException("Укажите отдельный файл DataPath для тестов.")
    : null;
if (testDataPath != null)
    dataDirectory = Path.GetDirectoryName(Path.GetFullPath(testDataPath))!;
builder.Services.AddDataProtection().PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(dataDirectory, "keys")));

IAirportRepository repository;
StaffStore staffStore;
if (testDataPath != null)
{
    var testRepository = new JsonRepository(testDataPath);
    DemoData.Initialize(testRepository, DateTime.Now);
    repository = testRepository;
    staffStore = StaffStore.CreateForTests(dataDirectory);
}
else
{
    var localSettings = new ConfigurationBuilder().AddJsonFile(
        Path.Combine(dataDirectory, "mysql.local.json"), optional: true).Build();
    string? configuredConnection = builder.Configuration.GetConnectionString("Airport");
    string? connectionString = configuredConnection ?? localSettings.GetConnectionString("Airport");
    if (string.IsNullOrWhiteSpace(connectionString))
        throw new InvalidOperationException("Настройте подключение к MySQL или запустите Start-MySql.ps1.");

    // при отладке приложение запускает локальную базу перед подключением
    if (configuredConnection is null && builder.Environment.IsDevelopment() && OperatingSystem.IsWindows()
        && builder.Configuration.GetValue<bool>("Airport:StartLocalMySql"))
    {
        string scriptPath = Path.GetFullPath(Path.Combine(builder.Environment.ContentRootPath, "..", "..", "Start-MySql.ps1"));
        var startInfo = new ProcessStartInfo
        {
            FileName = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"),
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (string argument in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "RemoteSigned", "-File", scriptPath })
            startInfo.ArgumentList.Add(argument);

        using var mysqlStartup = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Не удалось запустить Start-MySql.ps1.");
        if (!mysqlStartup.WaitForExit(45_000))
        {
            mysqlStartup.Kill();
            throw new InvalidOperationException("Локальная MySQL не ответила за 45 секунд. Проверьте запуск Start-MySql.ps1.");
        }
        if (mysqlStartup.ExitCode != 0)
            throw new InvalidOperationException("Локальная MySQL недоступна. Подробности выведены при запуске Start-MySql.ps1.");
    }

    repository = new MySqlRepository(connectionString);
    staffStore = new StaffStore(connectionString);
    builder.Services.AddHostedService<FlightStatusUpdater>();
}

builder.Services.AddSingleton(staffStore);
builder.Services.AddSingleton<IAirportRepository>(repository);
builder.Services.AddSingleton(new AirportService(repository));
builder.Services.AddSingleton(new CatalogService(repository));
var app = builder.Build();
if (string.IsNullOrEmpty(builder.Configuration["urls"])) app.Urls.Add("http://127.0.0.1:5080");
// сервер проверяет права сотрудника перед передачей запроса контроллеру
app.UseExceptionHandler("/error");
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();
app.MapStaticAssets().ShortCircuit();
app.MapControllers();
app.Run();
