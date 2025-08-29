using System.Collections.Specialized;
using System.Globalization;
using DotNetEnv;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Project;
using Project.Auth;
using Project.Database;
using Project.Jobs;
using Project.Jobs.Dbs;
using Project.Jobs.Sheets;
using Project.Options;
using Project.Services;
using Quartz;
using Quartz.Impl;

Env.Load();

CultureInfo.DefaultThreadCurrentCulture = new CultureInfo("ru-RU");

var builder = WebApplication.CreateBuilder(args);

builder.Configuration.AddEnvironmentVariables();

Guid guid = Guid.NewGuid();

// Конфигурация сервисов
builder.Services.AddDistributedMemoryCache();
builder.Services.AddSession(options =>
{
    options.IdleTimeout = TimeSpan.FromMinutes(30);
    options.Cookie.HttpOnly = true;
    options.Cookie.IsEssential = true;
}); 
// Регистрация контекста БД
var connectionString = Environment.GetEnvironmentVariable("CONNECTION_STRING")
    ?? builder.Configuration.GetConnectionString("DefaultConnection") 
    ?? "Host=postgres;Port=5432;Database=wbDatabase;Username=postgres;Password=denis;";

Console.WriteLine($"Строка подключения: {connectionString}");

// Initialize the DbContext factory for static methods
WildberriesDbContextFactory.Initialize(connectionString);

builder.Services.AddDbContext<WildberriesDbContext>(options =>
    options.UseNpgsql(connectionString)
        .UseLazyLoadingProxies());

// DbContext factory for background logging or multi-threaded uses
// builder.Services.AddDbContextFactory<WildberriesDbContext>(options =>
//     options.UseNpgsql(connectionString)
//         .UseLazyLoadingProxies());

// Регистрация других сервисов
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<AuthService>();
builder.Services.AddScoped<LogRepository>();

// Scheduler
var properties = new NameValueCollection
{
    ["quartz.threadPool.threadCount"] = "20"
};
builder.Services.AddSingleton<ScheduleService>();
builder.Services.AddSingleton<ISchedulerFactory, StdSchedulerFactory>();
builder.Services.AddSingleton(sp => 
    sp.GetRequiredService<ISchedulerFactory>().GetScheduler().GetAwaiter().GetResult());

builder.Services.AddTransient<TaxJob>();
builder.Services.AddTransient<SalesFunnelJob>();
builder.Services.AddTransient<SFArchiveJob>();
builder.Services.AddTransient<AllOrdersJob>();
builder.Services.AddTransient<CardJob>();
builder.Services.AddTransient<OrderJob>();
builder.Services.AddTransient<StocksFBSJob>();
builder.Services.AddTransient<StocksFBOJob>();
builder.Services.AddTransient<PromotionJob>();
builder.Services.AddTransient<CatalogJob>();
builder.Services.AddTransient<CommissionJob>();
builder.Services.AddTransient<Data1cJob>();

// aspnet-keys 
var keysDirectory = GetKeysDirectory(builder.Environment);
    
if (!keysDirectory.Exists)
    keysDirectory.Create();

builder.Services.AddDataProtection()
    .PersistKeysToFileSystem(keysDirectory)
    .SetApplicationName("Project");

// MVC и API
builder.Services.AddControllers();
builder.Services.AddRazorPages();
builder.Services.AddControllersWithViews();

// Аутентификация
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.LoginPath = "/Account/Login";
        options.LogoutPath = "/Account/Logout";
        options.AccessDeniedPath = "/Account/AccessDenied";
        options.ExpireTimeSpan = TimeSpan.FromDays(30);
        options.Cookie.SameSite = SameSiteMode.Lax;
        options.Cookie.SecurePolicy = CookieSecurePolicy.None;
        options.Cookie.HttpOnly = true;
    });

builder.Services.AddAuthorizationBuilder()
    .AddPolicy("AdminOnly", policy =>
    {
        policy.RequireRole("a");
    });

// Фоновые сервисы
builder.Services.AddHostedService<Worker>();

var app = builder.Build();

// Инициализация ColorfulConsole
using (var scope = app.Services.CreateScope())
{
    var logRepository = scope.ServiceProvider.GetRequiredService<LogRepository>();
    ColorfulConsole.Initialize(logRepository);
}

// Настройка миграций
//await ApplyMigrationsWithRetry(app);

// Middleware pipeline
app.UseStaticFiles();
app.UseRouting();
app.UseSession();
app.UseAuthentication();
app.UseAuthorization();

// Health check endpoint
app.MapGet("/health", () => Results.Ok(new 
{
    Status = "Healthy",
    Timestamp = DateTime.UtcNow
}));

app.MapControllers();

using (var scope = app.Services.CreateScope())
{
    var services = scope.ServiceProvider;
    try
    {
        var context = services.GetRequiredService<WildberriesDbContext>();
        Console.WriteLine("Ищем миграции...");
        
        var appliedMigrations = await context.Database.GetAppliedMigrationsAsync();
        Console.WriteLine($"Принятые миграции: {string.Join(", ", appliedMigrations)}");
        
        var pendingMigrations = await context.Database.GetPendingMigrationsAsync();
        Console.WriteLine($"Не принятые миграции: {string.Join(", ", pendingMigrations)}");
        
        if (pendingMigrations.Any())
        {
            Console.WriteLine("Принимаем миграции...");
            await context.Database.MigrateAsync();
            Console.WriteLine("Миграции успешно приняты.");
            
            var newAppliedMigrations = await context.Database.GetAppliedMigrationsAsync();
            Console.WriteLine($"Снова смотрим миграции: {string.Join(", ", newAppliedMigrations)}");
        }
        else
        {
            Console.WriteLine("Нет не принятых миграций.");
        }
        Console.WriteLine($"База данных существует: {await context.Database.CanConnectAsync()}");
        
    }
    catch (Exception ex)
    {
        var logger = services.GetRequiredService<ILogger<Program>>();
        logger.LogError(ex, "An error occurred while migrating the database.");
        throw;
    }
}

app.MapRazorPages();

await app.RunAsync();

static DirectoryInfo GetKeysDirectory(IWebHostEnvironment env)
{
    if (env.IsDevelopment())
    {
        // Для разработки - ищем папку keys в корне проекта
        var currentDir = Directory.GetCurrentDirectory();
        var solutionRoot = FindSolutionRoot(currentDir);
        return new DirectoryInfo(Path.Combine(solutionRoot, "keys"));
    }
    else
    {
        // Для production - используем /app/keys
        return new DirectoryInfo("/app/keys");
    }
}

static string FindSolutionRoot(string currentPath)
{
    var directory = new DirectoryInfo(currentPath);
    while (directory != null && !directory.GetFiles("*.sln").Any())
    {
        directory = directory.Parent;
    }
    return directory?.FullName ?? currentPath;
}
