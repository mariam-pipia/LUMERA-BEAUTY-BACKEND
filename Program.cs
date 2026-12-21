
using System.Threading.RateLimiting;
using LumeraBackend.Models;
using LumeraBackend.Services;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;

var builder = WebApplication.CreateBuilder(args);

// Hosting (Render): listen on the port the platform provides
var hostingPort = Environment.GetEnvironmentVariable("PORT");
if (!string.IsNullOrWhiteSpace(hostingPort))
{
    builder.WebHost.UseUrls($"http://0.0.0.0:{hostingPort}");
}

// Hosting: trust the platform proxy so HTTPS and real client IPs are seen correctly
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.KnownIPNetworks.Clear();
    options.KnownProxies.Clear();
});

var webRootPath = Path.Combine(builder.Environment.ContentRootPath, "wwwroot");

Directory.CreateDirectory(webRootPath);
Directory.CreateDirectory(Path.Combine(webRootPath, "uploads"));

builder.Environment.WebRootPath = webRootPath;

var storeSettings = builder.Configuration.GetSection(StoreSettings.SectionName).Get<StoreSettings>() ?? new StoreSettings();

builder.Services.AddControllers();

builder.Services.Configure<StoreSettings>(builder.Configuration.GetSection(StoreSettings.SectionName));
builder.Services.Configure<EmailSettings>(builder.Configuration.GetSection(EmailSettings.SectionName));

builder.Services.AddSingleton<StoreData>();
builder.Services.AddSingleton<CustomerStore>();
builder.Services.AddSingleton<ReviewStore>();
builder.Services.AddSingleton<IPasswordHasher<Customer>, PasswordHasher<Customer>>();
builder.Services.AddSingleton<EmailSender>();
builder.Services.AddSingleton<EmailQueue>();
builder.Services.AddHostedService<EmailBackgroundService>();

builder.Services.AddAuthentication(
    CookieAuthenticationDefaults.AuthenticationScheme
)
.AddCookie(options =>
{
    options.Cookie.Name = "Lumera.Admin";
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Lax;
    options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;

    options.Events.OnRedirectToLogin = context =>
    {
        context.Response.StatusCode = 401;
        return Task.CompletedTask;
    };

    options.Events.OnRedirectToAccessDenied = context =>
    {
        context.Response.StatusCode = 403;
        return Task.CompletedTask;
    };
})
.AddCookie(CustomerAuthentication.Scheme, CustomerAuthentication.Configure);

builder.Services.AddAuthorization();

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

    AddIpPolicy(options, RateLimitPolicies.CustomerAuthentication, 10, TimeSpan.FromMinutes(1));
    AddIpPolicy(options, RateLimitPolicies.PromoCodes, 20, TimeSpan.FromMinutes(1));
    AddIpPolicy(options, RateLimitPolicies.Contact, 5, TimeSpan.FromMinutes(10));
    AddIpPolicy(options, RateLimitPolicies.Reviews, 10, TimeSpan.FromMinutes(1));

    options.OnRejected = async (context, cancellationToken) =>
    {
        await context.HttpContext.Response.WriteAsJsonAsync(
            new { message = "Too many attempts. Please wait a minute and try again." },
            cancellationToken
        );
    };
});

builder.Services.AddCors(options =>
{
    options.AddPolicy("LumeraPolicy", policy =>
    {
        policy
            .WithOrigins(storeSettings.AllowedOrigins)
            .AllowAnyHeader()
            .AllowAnyMethod()
            .AllowCredentials();
    });
});

var app = builder.Build();

app.UseForwardedHeaders();

app.UseExceptionHandler(errorApp =>
{
    errorApp.Run(async context =>
    {
        var error = context.Features.Get<IExceptionHandlerFeature>()?.Error;

        context.RequestServices
            .GetRequiredService<ILoggerFactory>()
            .CreateLogger("Errors")
            .LogError(error, "Unhandled error on {Path}", context.Request.Path);

        context.Response.StatusCode = StatusCodes.Status500InternalServerError;

        await context.Response.WriteAsJsonAsync(new
        {
            message = "Something went wrong on our side. Please try again."
        });
    });
});

app.UseCors("LumeraPolicy");

// Serves the storefront (wwwroot/index.html etc.) from the same address as the API
app.UseDefaultFiles();
app.UseStaticFiles();

app.UseAuthentication();
app.UseRateLimiter();
app.UseAuthorization();

app.MapControllers();

app.Run();

static void AddIpPolicy(
    Microsoft.AspNetCore.RateLimiting.RateLimiterOptions options,
    string name,
    int permitLimit,
    TimeSpan window)
{
    options.AddPolicy(name, context =>
        RateLimitPartition.GetFixedWindowLimiter(
            context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = permitLimit,
                Window = window,
                QueueLimit = 0
            }
        )
    );
}
