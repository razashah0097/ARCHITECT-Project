using System.Globalization;
using System.Threading.RateLimiting;
using ArchitectPortal.Data;
using ArchitectPortal.Domain;
using ArchitectPortal.Domain.Abstractions;
using ArchitectPortal.Domain.Common;
using ArchitectPortal.Web.Infrastructure;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;

var builder = WebApplication.CreateBuilder(args);
var development = builder.Environment.IsDevelopment();
var portal = builder.Configuration.GetSection("Portal").Get<PortalOptions>() ?? new PortalOptions();
var maxUpload = Math.Max(portal.MaxDrawingBytes, portal.MaxDocumentBytes) + 1024 * 1024;

builder.Services.Configure<PortalOptions>(builder.Configuration.GetSection("Portal"));
builder.Services.AddPortalDomain();
builder.Services.AddPortalData(builder.Configuration);
builder.Services.AddPortalAuth(development);

builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentUser, HttpCurrentUser>();
builder.Services.AddSingleton<IRealtimeNotifier, SignalRNotifier>();
builder.Services.AddSingleton<ISmsSender, NoGatewaySmsSender>();
builder.Services.AddSingleton<Display>();
builder.Services.AddHostedService<ChallanExpiryWorker>();
builder.Services.AddSignalR();
builder.Services.AddControllersWithViews(o =>
{
    o.Filters.Add<RuleExceptionFilter>();
    o.Filters.Add<MustChangePasswordFilter>();
    o.Filters.Add(new AutoValidateAntiforgeryTokenAttribute());
});

builder.WebHost.ConfigureKestrel(o => o.Limits.MaxRequestBodySize = maxUpload);
builder.Services.Configure<FormOptions>(o => o.MultipartBodyLengthLimit = maxUpload);
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddPolicy("sign-in", http =>
        RateLimitPartition.GetFixedWindowLimiter(
            http.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions { PermitLimit = 20, Window = TimeSpan.FromMinutes(5) }
        )
    );
    // A sign-up stores files for a visitor nobody knows yet.
    o.AddPolicy("sign-up", http =>
        RateLimitPartition.GetFixedWindowLimiter(
            http.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions { PermitLimit = 20, Window = TimeSpan.FromHours(1) }
        )
    );
});

var app = builder.Build();

// Checks the PlotSource settings now, so that a mistake stops the site at the start with a clear message.
app.Services.GetRequiredService<IPlotDirectory>();

using (var scope = app.Services.CreateScope())
{
    var setup = scope.ServiceProvider.GetRequiredService<DatabaseSetup>();
    if (app.Configuration.GetValue<bool>("Database:MigrateOnStartup"))
    {
        await setup.MigrateAsync();
    }

    if (development && app.Configuration.GetValue<bool>("Seed:DemoData"))
    {
        await setup.SeedDemoAsync();
    }

    await setup.SeedAsync(app.Configuration);
}

if (!development)
{
    app.UseExceptionHandler("/error/500");
    app.UseHsts();
}
app.UseStatusCodePagesWithReExecute("/error/{0}");
app.UseHttpsRedirection();
app.Use(
    (http, next) =>
    {
        var h = http.Response.Headers;
        h.XContentTypeOptions = "nosniff";
        h.XFrameOptions = "DENY";
        h["Referrer-Policy"] = "same-origin";
        h.ContentSecurityPolicy =
            "default-src 'self'; img-src 'self' data:; font-src 'self' data:; style-src 'self' 'unsafe-inline'; frame-ancestors 'none'; form-action 'self'; base-uri 'self'";
        return next();
    }
);

var culture = new CultureInfo("en-GB");
app.UseRequestLocalization(
    new RequestLocalizationOptions
    {
        DefaultRequestCulture = new(culture),
        SupportedCultures = [culture],
        SupportedUICultures = [culture],
        RequestCultureProviders = [],
    }
);
app.UseStaticFiles();
app.UseRouting();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();
app.MapHub<StaffHub>("/staff/hub");
app.MapHub<CustomerHub>("/portal/hub");
app.Run();
