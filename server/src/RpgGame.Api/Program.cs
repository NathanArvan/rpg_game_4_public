using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using RpgGame.Api.Hubs;
using RpgGame.Api.Services;
using RpgGame.Api.Swagger;
using RpgGame.Infrastructure.Data;
using RpgGame.Infrastructure.Identity;
using RpgGame.Rules;
using StackExchange.Redis;

var builder = WebApplication.CreateBuilder(args);
var config = builder.Configuration;

// PostgreSQL + Identity
builder.Services.AddDbContext<AppDbContext>(o =>
    o.UseNpgsql(config["ConnectionStrings:Default"]));

builder.Services.AddIdentity<AppUser, IdentityRole>(o =>
    {
        o.Password.RequireDigit = false;
        o.Password.RequireLowercase = false;
        o.Password.RequireUppercase = false;
        o.Password.RequireNonAlphanumeric = false;
        o.Password.RequiredLength = 6;
    })
    .AddEntityFrameworkStores<AppDbContext>()
    .AddDefaultTokenProviders();

// JWT
builder.Services.AddAuthentication(o =>
    {
        o.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
        o.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
    })
    .AddJwtBearer(o =>
    {
        o.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = config["Jwt:Issuer"],
            ValidateAudience = true,
            ValidAudience = config["Jwt:Audience"],
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(
                Encoding.UTF8.GetBytes(config["Jwt:Secret"]!)),
            ValidateLifetime = true,
        };

        // Allow SignalR to receive token from query string (WebSocket handshake)
        o.Events = new JwtBearerEvents
        {
            OnMessageReceived = ctx =>
            {
                var accessToken = ctx.Request.Query["access_token"];
                var path = ctx.HttpContext.Request.Path;
                if (!string.IsNullOrEmpty(accessToken) && path.StartsWithSegments("/hubs"))
                    ctx.Token = accessToken;
                return Task.CompletedTask;
            },
        };
    });

builder.Services.AddAuthorization();

// Redis connection multiplexer (for live state keys)
// abortConnect=false lets the swagger CLI start the app without a running Redis instance
builder.Services.AddSingleton<IConnectionMultiplexer>(_ =>
{
    var connStr = config["Redis:ConnectionString"]!;
    var opts = ConfigurationOptions.Parse(connStr);
    opts.AbortOnConnectFail = false;
    return ConnectionMultiplexer.Connect(opts);
});

// SignalR with Redis backplane
builder.Services.AddSignalR()
    .AddStackExchangeRedis(config["Redis:ConnectionString"]!);

builder.Services.AddSingleton<IRedisGameState, RedisGameState>();

builder.Services.AddScoped<ISessionService, SessionService>();
builder.Services.AddScoped<IRejoinService, RejoinService>();
builder.Services.AddScoped<IEncounterService, EncounterService>();
builder.Services.AddScoped<IPlanningService, PlanningService>();
// RandomDice, or seeded dice for E2E (Dice:Seed; Development and E2E only).
builder.Services.AddSingleton(DiceSetup.Create(builder.Configuration, builder.Environment));
builder.Services.AddScoped<IResolutionService, ResolutionService>();
builder.Services.AddSingleton<IPlanningTimer, PlanningTimerService>();
builder.Services.AddScoped<IViewerBroadcaster, ViewerBroadcaster>();
// How fast clients are assumed to play rounds back: 1, or faster for E2E (Playback:Speed; Development and E2E only).
builder.Services.AddSingleton(PlaybackPacing.Create(builder.Configuration, builder.Environment));
builder.Services.AddScoped<IRoundOrchestrator, RoundOrchestrator>();
builder.Services.AddScoped<IAiPlanningService, AiPlanningService>();
builder.Services.AddSingleton(_ => RpgGame.Api.CombatProfiles.CombatProfileCatalog.FromAppDirectory());
// Abilities (3B.3) are loaded with the profiles, which resolve their loadouts against them.
builder.Services.AddSingleton(sp => sp.GetRequiredService<RpgGame.Api.CombatProfiles.CombatProfileCatalog>().Abilities);
// Classes (H2.1, SPRINT_H2_1 K1), loaded with the profiles since they need the same ability and affinity catalogs.
builder.Services.AddSingleton(sp => sp.GetRequiredService<RpgGame.Api.CombatProfiles.CombatProfileCatalog>().Classes);
// Map files (3M.2), loaded before the presets, which can name one.
builder.Services.AddSingleton(_ => RpgGame.Api.Maps.MapCatalog.FromAppDirectory());
builder.Services.AddSingleton(sp => RpgGame.Api.QuickBattle.BattlePresetCatalog.FromAppDirectory(
    sp.GetRequiredService<RpgGame.Api.CombatProfiles.CombatProfileCatalog>(),
    sp.GetRequiredService<RpgGame.Api.Maps.MapCatalog>()));
builder.Services.AddScoped<IQuickBattleService, QuickBattleService>();

builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentUserAccessor, HttpCurrentUserAccessor>();

builder.Services.AddControllers();

builder.Services.AddSwaggerGen(c => c.OperationFilter<ResponseTypeOperationFilter>());

builder.Services.AddCors(o => o.AddDefaultPolicy(p =>
    p.WithOrigins("http://localhost:4200")
     .AllowAnyHeader()
     .AllowAnyMethod()
     .AllowCredentials()));

var app = builder.Build();

// Load combat profiles and battle presets now so a broken file fails startup instead of the first battle.
app.Services.GetRequiredService<RpgGame.Api.QuickBattle.BattlePresetCatalog>();

// Auto-migrate on startup (skipped silently if DB is unreachable, e.g. during swagger spec generation)
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    try
    {
        await db.Database.MigrateAsync();
    }
    catch (Exception ex) when (!app.Environment.IsProduction())
    {
        var logger = scope.ServiceProvider.GetService<ILogger<Program>>();
        logger?.LogWarning("DB migration skipped (DB unavailable): {Message}", ex.Message);
    }
}

app.UseCors();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();
app.MapHub<GameHub>("/hubs/game");

app.Run();
