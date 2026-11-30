using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Http;
using BMSBT.Models;
using BMSBT.BillServices;
using BMSBT.Models.MyObjects;
using BMSBT.EBillService;
using BMSBT.Services;
using BMSBT.Middleware;

using BMSBT.Helper;



var builder = WebApplication.CreateBuilder(args);
var connectionString = builder.Configuration.GetConnectionString("DefaultConnection")
    ?? throw new InvalidOperationException("Connection string 'DefaultConnection' is not configured.");

builder.Services.AddHttpClient();
builder.Services.AddHttpContextAccessor();
builder.Services.AddMemoryCache();
builder.Services.AddControllersWithViews();

var dataProtectionKeysPath = Path.Combine(builder.Environment.ContentRootPath, "DataProtection-Keys");
Directory.CreateDirectory(dataProtectionKeysPath);
builder.Services.AddDataProtection()
    .PersistKeysToFileSystem(new DirectoryInfo(dataProtectionKeysPath))
    .SetApplicationName("BMSBT");

builder.Services.AddDistributedSqlServerCache(options =>
{
    options.ConnectionString = connectionString;
    options.SchemaName = "dbo";
    options.TableName = PersistentAuthExtensions.SessionCacheTableName;
});

builder.Services.AddSession(options =>
{
    options.IdleTimeout = TimeSpan.FromDays(7);
    options.Cookie.HttpOnly = true;
    options.Cookie.IsEssential = true;
    options.Cookie.Name = ".BMSBT.Session";
    options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
    options.Cookie.SameSite = SameSiteMode.Lax;
});

builder.Services.AddDbContext<BmsbtContext>(options =>
    options.UseSqlServer(connectionString));

builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.LoginPath = "/Login/Index";
        options.AccessDeniedPath = "/Login/AccessDenied";
        options.ExpireTimeSpan = TimeSpan.FromDays(7);
        options.SlidingExpiration = true;
        options.Cookie.HttpOnly = true;
        options.Cookie.IsEssential = true;
        options.Cookie.Name = ".BMSBT.Auth";
        options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
        options.Cookie.SameSite = SameSiteMode.Lax;
    });

builder.Services.AddScoped<ICurrentOperatorService, CurrentOperatorService>();
builder.Services.AddScoped<IOperatorService, OperatorService>();
builder.Services.AddScoped<SessionHelper>();
builder.Services.AddScoped<IAuditLogService, AuditLogService>();
builder.Services.AddScoped<IAuthSessionService, AuthSessionService>();
builder.Services.AddScoped<IMaintenanceBillInsertService, MaintenanceBillInsertService>();
builder.Services.AddScoped<IMaintenanceBillArchiveService, MaintenanceBillArchiveService>();
builder.Services.AddScoped<IEBillComparisonArchiveService, EBillComparisonArchiveService>();
builder.Services.AddScoped<IMaintenanceCancellationListService, MaintenanceCancellationListService>();
builder.Services.AddScoped<IBillingLogicReader, BillingLogicReaderService>();
builder.Services.AddScoped<IMdBillingService, MdBillingService>();
builder.Services.AddScoped<IOperatorSettingService, OperatorSettingService>();

var app = builder.Build();

try
{
    await PersistentAuthExtensions.EnsureSessionCacheTableAsync(connectionString);
}
catch (Exception ex)
{
    // A missing database must not stop the host from starting; session cache is created on next start.
    app.Services.GetRequiredService<ILoggerFactory>()
        .CreateLogger("Startup")
        .LogError(ex, "Could not ensure the {Table} table exists. Persistent sessions will not work until the database is reachable.", PersistentAuthExtensions.SessionCacheTableName);
}

try
{
    using var scope = app.Services.CreateScope();
    var archiveService = scope.ServiceProvider.GetRequiredService<IMaintenanceBillArchiveService>();
    await archiveService.EnsureSchemaAsync();
    var migrated = await archiveService.MigrateExistingCancelledAsync();
    if (migrated > 0)
    {
        app.Services.GetRequiredService<ILoggerFactory>()
            .CreateLogger("Startup")
            .LogInformation("Migrated {Count} cancelled maintenance bill(s) into MaintenanceBillsArchived.", migrated);
    }

    var eBillComparisonArchive = scope.ServiceProvider.GetRequiredService<IEBillComparisonArchiveService>();
    await eBillComparisonArchive.EnsureSchemaAsync();

    var cancellationList = scope.ServiceProvider.GetRequiredService<IMaintenanceCancellationListService>();
    await cancellationList.EnsureSchemaAsync();

    var db = scope.ServiceProvider.GetRequiredService<BmsbtContext>();
    await db.Database.ExecuteSqlRawAsync("""
        IF COL_LENGTH('dbo.CustomersMaintenance', 'PreviousArrears') IS NULL
            ALTER TABLE dbo.CustomersMaintenance ADD PreviousArrears decimal(18,2) NULL;
        IF COL_LENGTH('dbo.CustomersMaintenance', 'PreviousArrearsMonth') IS NULL
            ALTER TABLE dbo.CustomersMaintenance ADD PreviousArrearsMonth varchar(50) NULL;
        IF COL_LENGTH('dbo.CustomersMaintenance', 'PreviousArrearsYear') IS NULL
            ALTER TABLE dbo.CustomersMaintenance ADD PreviousArrearsYear varchar(10) NULL;
        IF COL_LENGTH('dbo.CustomersMaintenance', 'PreviousArrearsApplied') IS NULL
            ALTER TABLE dbo.CustomersMaintenance ADD PreviousArrearsApplied bit NOT NULL CONSTRAINT DF_CustomersMaintenance_PreviousArrearsApplied DEFAULT(0);
        """);
}
catch (Exception ex)
{
    app.Services.GetRequiredService<ILoggerFactory>()
        .CreateLogger("Startup")
        .LogError(ex, "Could not ensure/migrate MaintenanceBillsArchived, EBill_ComparisonArchived, MaintenanceCancellationList, or Previous Arrears columns.");
}

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseStaticFiles();

app.Use(async (context, next) =>
{
    context.Response.Headers["Cache-Control"] = "no-store, no-cache, must-revalidate, max-age=0";
    context.Response.Headers["Pragma"] = "no-cache";
    context.Response.Headers["Expires"] = "0";
    await next();
});

app.UseRouting();
app.UseSession();
app.UseAuthentication();
app.UseMiddleware<SessionRestorationMiddleware>();
app.UseAuthorization();

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Login}/{action=Index}/{id?}");

app.Run();
