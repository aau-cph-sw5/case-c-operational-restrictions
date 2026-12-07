using System.Reflection;
using System.Text;

using Backend.Configuration;
using Backend.Data;
using Backend.Lifecycle;
using Backend.Models.DTOs;
using Backend.Models.Entities;
using Backend.Services;
using Backend.Services.Auth;
using Backend.Services.Email;
using Backend.Services.Users;

using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

using Nelibur.ObjectMapper;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOpenApi();

builder.Services.AddControllers();
builder.Services.AddScoped<IExampleService, ExampleService>();

// Register Lifecycle services
builder.Services.AddSingleton<IRestrictionEventBroadcaster, RestrictionEventBroadcaster>();
builder.Services.AddScoped<RestrictionLifecycleService>();
builder.Services.AddScoped<IOperationalRestrictionService, OperationalRestrictionService>();
builder.Services.AddScoped<IOperationalRestrictionRepository, OperationalRestrictionRepository>();
builder.Services.AddScoped<IRestrictionTransitionEventRepository, RestrictionTransitionEventRepository>();
builder.Services.AddScoped<ICancellationAwarenessRepository, CancellationAwarenessRepository>();
builder.Services.AddScoped<IUnitOfWork, UnitOfWork>();
builder.Services.AddScoped<SignatureService>();
builder.Services.AddScoped<SignatureCompletenessService>();
builder.Services.AddScoped<ISignatureService>(services =>
    services.GetRequiredService<SignatureService>());
builder.Services.AddScoped<IPermissionService, PermissionService>();

// Register Guards
builder.Services.AddSingleton<IRestrictionGuard, StartDateIsFoundGuard>();
builder.Services.AddSingleton<IRestrictionGuard, OperationalRestrictionIdIsFound>();
builder.Services.AddSingleton<IRestrictionGuard, DescriptionTextIsFound>();
builder.Services.AddSingleton<IRestrictionGuard, OriginatorSignatureIsFound>();
builder.Services.AddSingleton<IRestrictionGuard, DutyOperationsManagerSignatureIsFound>();
builder.Services.AddSingleton<IRestrictionGuard, ControlRoomSupervisorSignatureIsFound>();
builder.Services.AddSingleton<IRestrictionGuard, OperatorsAreAssigned>();
builder.Services.AddSingleton<IRestrictionGuard, ReturnedForChanges>();
builder.Services.AddSingleton<IRestrictionGuard, CancelledRefused>();
builder.Services.AddSingleton<IRestrictionGuard, OriginatorCancellationSignatureIsFound>();
builder.Services.AddSingleton<IRestrictionGuard, DutyOperationsManagerCancellationSignatureIsFound>();
builder.Services.AddSingleton<IRestrictionGuard, ControlRoomCancellationSignatureIsFound>();

builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("DefaultConnection")));

builder.Services.Configure<JwtOptions>(builder.Configuration.GetSection(JwtOptions.SectionName));
TinyMapper.Bind<User, UserDto>();
builder.Services.AddSingleton<PasswordHasher>();
builder.Services.AddScoped<JwtService>();
builder.Services.AddScoped<AuthService>();
builder.Services.AddScoped<INotificationService, NotificationService>();
builder.Services.Configure<NotificationDeliveryOptions>(builder.Configuration.GetSection(NotificationDeliveryOptions.SectionName));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddScoped<INotificationDeliveryProcessor, NotificationDeliveryProcessor>();
builder.Services.AddHostedService<NotificationDeliveryWorker>();
// MET-C-020: cancellation confirmation reminders.
builder.Services
    .AddOptions<CancellationReminderOptions>()
    .Bind(builder.Configuration.GetSection(
        CancellationReminderOptions.SectionName))
    .Validate(options => options.ReminderIntervalMinutes > 0,
        "Reminder interval must be greater than zero.")
    .Validate(options => options.PollIntervalSeconds > 0,
        "Poll interval must be greater than zero.")
    .ValidateOnStart();

builder.Services.AddScoped<CancellationReminderService>();
builder.Services.AddHostedService<CancellationReminderWorker>();

builder.Services.Configure<SmtpOptions>(builder.Configuration.GetSection(SmtpOptions.SectionName));
builder.Services.Configure<InviteOptions>(builder.Configuration.GetSection(InviteOptions.SectionName));
builder.Services.AddScoped<IUserRepository, UserRepository>();
builder.Services.AddScoped<IEmailService, SmtpEmailService>();
builder.Services.AddScoped<IUserInvitationService, UserInvitationService>();

var jwtOptions = builder.Configuration.GetSection(JwtOptions.SectionName).Get<JwtOptions>() ?? new JwtOptions();
if (string.IsNullOrWhiteSpace(jwtOptions.SigningKey))
{
    throw new InvalidOperationException(
        "Jwt:SigningKey is not configured. Set the Jwt__SigningKey environment variable (minimum 32 characters) before starting the server.");
}

var signingKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtOptions.SigningKey));

builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.MapInboundClaims = false;
        options.TokenValidationParameters = new TokenValidationParameters
        {
            RoleClaimType = JwtService.RoleClaimType,
            ValidateIssuer = true,
            ValidIssuer = jwtOptions.Issuer,
            ValidateAudience = true,
            ValidAudience = jwtOptions.Audience,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = signingKey,
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromMinutes(1)
        };
    });
builder.Services.AddAuthorization();

// Enable CORS with explicit frontend origins for security & cookie/auth header support
builder.Services.AddCors(options =>
{
    options.AddDefaultPolicy(policy =>
    {
        policy.WithOrigins(
                "http://localhost:5173",
                "http://127.0.0.1:5173"
              )
              .AllowAnyHeader()
              .AllowAnyMethod()
              .AllowCredentials();
    });
});

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();

    app.UseSwaggerUI(options =>
    {
        options.SwaggerEndpoint("/openapi/v1.json", "v1");
    });
}

app.UseCors();

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();

// A simple Hello World endpoint
app.MapGet("/api/hello", () => new
{
    message = "Hello from .NET 10 Web API!",
    timestamp = DateTime.UtcNow
});

// Apply EF migrations across all environments (skipped in Testing and when EF tools are running)
if (!app.Environment.IsEnvironment("Testing") &&
    Assembly.GetEntryAssembly()?.GetName().Name != "ef")
{
    using var scope = app.Services.CreateScope();
    var appDbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    if (appDbContext.Database.IsRelational())
    {
        await appDbContext.Database.MigrateAsync();
    }

    // Only seed mock data in Development
    if (app.Environment.IsDevelopment())
    {
        await DbSeeder.SeedAsync(appDbContext);
    }
}

app.Run();

// Makes Program visible to WebApplicationFactory in the integration tests.
public partial class Program { }

