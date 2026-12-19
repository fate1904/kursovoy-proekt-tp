using Airport.Core;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Authentication.Cookies;
using System.Threading.RateLimiting;
using Airport.Web.Security;
using Airport.Web;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(o=>{o.LoginPath="/login";o.AccessDeniedPath="/access-denied";o.Cookie.Name="Airport.Session";o.Cookie.HttpOnly=true;o.Cookie.SameSite=SameSiteMode.Strict;o.ExpireTimeSpan=TimeSpan.FromHours(8);o.SlidingExpiration=false;});
builder.Services.AddAuthorization();
builder.Services.AddRateLimiter(o=>{o.RejectionStatusCode=429;o.AddPolicy("login",c=>RateLimitPartition.GetFixedWindowLimiter(c.Connection.RemoteIpAddress?.ToString()??"local",_=>new FixedWindowRateLimiterOptions{PermitLimit=10,Window=TimeSpan.FromMinutes(1),QueueLimit=0}));});
builder.Services.AddControllersWithViews(o => o.Filters.Add(new AutoValidateAntiforgeryTokenAttribute()));
// настройки локального MySQL хранятся отдельно от исходного кода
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
    string? connectionString = builder.Configuration.GetConnectionString("Airport") ??
        localSettings.GetConnectionString("Airport");
    if (string.IsNullOrWhiteSpace(connectionString))
        throw new InvalidOperationException("Настройте подключение к MySQL или запустите Start-MySql.ps1.");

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
app.UseExceptionHandler("/error");
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();
app.MapStaticAssets().ShortCircuit();
app.MapControllers();
app.Run();
