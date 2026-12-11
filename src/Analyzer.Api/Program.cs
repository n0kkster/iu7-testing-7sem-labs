using System.Diagnostics.Metrics;
using System.Text;
using Analyzer.Api.Middlewares;
using Analyzer.Application.Interfaces.Providers;
using Analyzer.Application.Interfaces.Repositories;
using Analyzer.Application.Interfaces.Services;
using Analyzer.Application.Services;
using Analyzer.Infrastructure.Data;
using Analyzer.Infrastructure.Persistence;
using Analyzer.Infrastructure.Providers;
using Analyzer.Api.HealthChecks;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi;
using Neo4j.Driver;
using Serilog;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using Serilog.Events;

using Postgres = Analyzer.Infrastructure.Persistence.Postgres;
using Mongo = Analyzer.Infrastructure.Persistence.Mongo;

// ============================================================================
// 🔐 НАСТРОЙКА ЛОГГЕРА
// ============================================================================

var configuration = new ConfigurationBuilder()
    .SetBasePath(AppContext.BaseDirectory)
    .AddJsonFile("appsettings.json", optional: true)
    .AddJsonFile($"appsettings.{Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") ?? "Development"}.json", optional: true)
    .AddEnvironmentVariables()
    .Build();

var tracingEnabled = configuration.GetValue<bool>("Observability:TracingEnabled");
var lab6Mode = GetLab6Mode(configuration, tracingEnabled);
Log.Logger = CreateLogger(configuration);

try
{
    Log.Information("🚀 Запуск API-сервиса FaultAnalyzer");

    var builder = WebApplication.CreateBuilder(args);
    builder.Services.AddSerilog();

    // ============================================================================
    // 🗄️ 1. БАЗЫ ДАННЫХ
    // ============================================================================

    var dbProvider = builder.Configuration["DatabaseProvider"] ?? "Postgres";
    Log.Information("Используется база данных: {DbProvider}", dbProvider);

    if (dbProvider.Equals("Mongo", StringComparison.OrdinalIgnoreCase))
    {
        // --- НАСТРОЙКА MONGODB ---
        
        MongoDB.Bson.Serialization.BsonSerializer.RegisterSerializer(
            new MongoDB.Bson.Serialization.Serializers.GuidSerializer(MongoDB.Bson.GuidRepresentation.Standard));

        var mongoConnectionString = builder.Configuration.GetConnectionString("MongoConnection");
        var mongoClient = new MongoDB.Driver.MongoClient(mongoConnectionString);
        
        builder.Services.AddSingleton(sp => 
            mongoClient.GetDatabase("analyzer_db"));

        builder.Services.AddScoped<ISystemRepository, Mongo.SystemRepository>();
        builder.Services.AddScoped<ITeamRepository, Mongo.TeamRepository>();
        builder.Services.AddScoped<IInviteRepository, Mongo.InviteRepository>();
        builder.Services.AddScoped<IUserRepository, Mongo.UserRepository>();
        builder.Services.AddScoped<IAvatarRepository, Mongo.AvatarRepository>();
    }
    else
    {
        // --- НАСТРОЙКА POSTGRESQL + EF CORE ---
        builder.Services.AddDbContext<AnalyzerDbContext>(options =>
        {
            options.UseNpgsql(builder.Configuration.GetConnectionString("PGConnection"),
                npgsqlOptions => 
                {
                    npgsqlOptions.EnableRetryOnFailure(5, TimeSpan.FromSeconds(10), null);
                });
            options.UseSnakeCaseNamingConvention();
        });

        builder.Services.AddScoped<ISystemRepository, Postgres.SystemRepository>();
        builder.Services.AddScoped<ITeamRepository, Postgres.TeamRepository>();
        builder.Services.AddScoped<IInviteRepository, Postgres.InviteRepository>();
        builder.Services.AddScoped<IUserRepository, Postgres.UserRepository>();
        builder.Services.AddScoped<IAvatarRepository, Postgres.AvatarRepository>();
    }

    // Neo4j
    var neo4jUri = builder.Configuration["Neo4jSettings:Uri"];
    var neo4jUser = builder.Configuration["Neo4jSettings:User"];
    var neo4jPass = builder.Configuration["Neo4jSettings:Password"];

    builder.Services.AddSingleton(sp =>
        GraphDatabase.Driver(neo4jUri, AuthTokens.Basic(neo4jUser, neo4jPass)));

    // ============================================================================
    // 🏗️ 2. РЕПОЗИТОРИИ
    // ============================================================================

    builder.Services.AddScoped<IGraphRepository, Neo4jGraphRepository>();

    // ============================================================================
    // ⚙️ 3. БИЗНЕС-ЛОГИКА
    // ============================================================================

    builder.Services.AddScoped<IJwtProvider, JwtProvider>();
    builder.Services.AddScoped<IEmailProvider, SmtpEmailProvider>();
    builder.Services.AddScoped<IImageProvider, ImageSharpImageProvider>();
    ConfigureGitHub(builder.Services, builder.Configuration);

    builder.Services.AddScoped<IGraphService, GraphService>();
    builder.Services.AddScoped<IAnalysisService, AnalysisService>();
    builder.Services.AddScoped<ISystemService, SystemService>();
    builder.Services.AddScoped<ITeamService, TeamService>();
    builder.Services.AddScoped<IInviteService, InviteService>();
    builder.Services.AddScoped<IUserService, UserService>();
    builder.Services.AddScoped<IAvatarService, AvatarService>();

    builder.Services.AddHealthChecks()
        .AddCheck<PostgresHealthCheck>("Postgres")
        .AddCheck<Neo4jHealthCheck>("Neo4j");

    var runtimeMetrics = builder.Configuration.GetValue<bool>("Observability:RuntimeMetrics");
    ConfigureTelemetry(builder.Services, tracingEnabled, lab6Mode is not null, runtimeMetrics);

    // ============================================================================
    // 🔐 4. АУТЕНТИФИКАЦИЯ И БЕЗОПАСНОСТЬ
    // ============================================================================

    builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
        .AddJwtBearer(options =>
        {
            options.TokenValidationParameters = new TokenValidationParameters
            {
                ValidateIssuer = true,
                ValidateAudience = true,
                ValidateLifetime = true,
                ValidateIssuerSigningKey = true,
                ValidIssuer = builder.Configuration["Jwt:Issuer"],
                ValidAudience = builder.Configuration["Jwt:Audience"],
                IssuerSigningKey = new SymmetricSecurityKey(
                    Encoding.UTF8.GetBytes(builder.Configuration["Jwt:Key"]!))
            };
            options.Events = new JwtBearerEvents
            {
                OnMessageReceived = context =>
                {
                    var accessToken = context.Request.Query["access_token"];

                    var path = context.HttpContext.Request.Path;
                    if (!string.IsNullOrEmpty(accessToken) && (path.Value?.Contains("/export") ?? false))
                        context.Token = accessToken;
                    
                    return Task.CompletedTask;
                }
            };
        });

    builder.Services.AddAuthorization();

    // Настройка CORS для Blazor-клиентов
    builder.Services.AddCors(options =>
    {
        options.AddPolicy("BlazorClientPolicy", policy =>
        {
            policy.WithOrigins(
                    "https://localhost:1337",
                    "https://localhost:1777")
                  .AllowAnyHeader()
                  .AllowAnyMethod()
                  .AllowCredentials();
        });
    });

    // ============================================================================
    // 📖 5. API, КОНТРОЛЛЕРЫ И SWAGGER
    // ============================================================================

    builder.Services.AddControllers();
    builder.Services.AddEndpointsApiExplorer();

    builder.Services.AddSwaggerGen(options =>
    {
        options.SwaggerDoc("v1", new OpenApiInfo
        {
            Title = "FaultAnalyzer API V1",
            Version = "v1",
            Description = "Первая версия API"
        });

        options.SwaggerDoc("v2", new OpenApiInfo
        {
            Title = "FaultAnalyzer API V2",
            Version = "v2",
            Description = "Вторая версия REST API"
        });

        options.DocInclusionPredicate((docName, apiDesc) =>
        {
            var path = apiDesc.RelativePath;
            if (string.IsNullOrEmpty(path))
                return false;

            return path.StartsWith($"api/{docName}", StringComparison.OrdinalIgnoreCase);
        });

        options.CustomSchemaIds(type => type.FullName?.Replace('+', '.'));

        options.AddSecurityDefinition("OAuth2", new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.OAuth2,
            Flows = new OpenApiOAuthFlows
            {
                Password = new OpenApiOAuthFlow
                {
                    TokenUrl = new Uri("/api/v1/users/swagger-login", UriKind.Relative) 
                }
            }
        });

        options.AddSecurityRequirement(document => new OpenApiSecurityRequirement
        {
            [new OpenApiSecuritySchemeReference("OAuth2", document)] = []
        });
    });

    // ============================================================================
    // ❌ 6. ИСКЛЮЧЕНИЯ
    // ============================================================================

    builder.Services.AddProblemDetails();
    builder.Services.AddExceptionHandler<GlobalExceptionHandler>();

    // ============================================================================
    // 🚀 BUILD & CONFIGURE APP
    // ============================================================================

    var app = builder.Build();

    // ============================================================================
    // 🔐 7. MIDDLEWARE PIPELINE
    // ============================================================================
    ConfigurePipeline(app, lab6Mode);

    // ============================================================================
    // 8. Инициализация первого админа, если база пуста
    // ============================================================================

    await DatabaseInitializer.InitializeAsync(app.Services, app.Configuration);

    // ============================================================================
    // 🚀 RUN
    // ============================================================================

    Log.Information("✅ API готов к приему запросов");
    await app.RunAsync();
}
catch (HostAbortedException)
{
    Log.Information("API был запущен при выполнении миграций, выходим..");
}
catch (Exception ex)
{
    Log.Fatal(ex, "❌ Критическая ошибка при запуске API");
    throw;
}
finally
{
    Log.CloseAndFlush();
}

public partial class Program
{
    private const string Lab6MeterName = "Analyzer.Lab6";

    private static void ConfigureGitHub(IServiceCollection services, IConfiguration configuration)
    {
        var baseUrl = configuration["GitHub:BaseUrl"] ?? "https://api.github.com/";
        services.AddHttpClient<GitHubReleaseClient>(client =>
        {
            client.BaseAddress = new Uri(baseUrl.TrimEnd('/') + "/", UriKind.Absolute);
            client.Timeout = TimeSpan.FromSeconds(5);
            client.DefaultRequestHeaders.UserAgent.ParseAdd("FaultAnalyzer/1.0");
            client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
            client.DefaultRequestHeaders.Add("X-GitHub-Api-Version", "2026-03-10");
        });
    }

    private static string? GetLab6Mode(IConfiguration configuration, bool tracingEnabled)
    {
        if (!configuration.GetValue<bool>("Observability:Lab6Metrics"))
            return null;

        var verboseLogging = configuration.GetValue<bool>("Observability:VerboseLogging");
        return (tracingEnabled, verboseLogging) switch
        {
            (true, true) => "tracing-verbose",
            (true, false) => "tracing",
            (false, true) => "verbose",
            _ => "baseline"
        };
    }

    private static Serilog.ILogger CreateLogger(IConfiguration configuration)
    {
        var verboseLogging = configuration.GetValue<bool>("Observability:VerboseLogging");
        var logger = new LoggerConfiguration().ReadFrom.Configuration(configuration);
        if (verboseLogging)
        {
            logger.MinimumLevel.Debug()
                .MinimumLevel.Override("Microsoft.AspNetCore", LogEventLevel.Information)
                .MinimumLevel.Override("Microsoft.EntityFrameworkCore", LogEventLevel.Information);
        }
        return logger.CreateLogger();
    }

    private static void ConfigureTelemetry(IServiceCollection services, bool tracingEnabled, bool lab6Metrics, bool runtimeMetrics)
    {
        var telemetry = services.AddOpenTelemetry()
            .WithMetrics(metrics =>
            {
                metrics.AddAspNetCoreInstrumentation();
                if (runtimeMetrics)
                    metrics.AddMeter("System.Runtime");

                if (lab6Metrics)
                {
                    metrics.AddMeter(Lab6MeterName);
                    metrics.AddView("http.server.request.duration", new ExplicitBucketHistogramConfiguration
                    {
                        Boundaries = [0.0005, 0.001, 0.002, 0.003, 0.004, 0.005, 0.0075, 0.01,
                            0.015, 0.025, 0.05, 0.075, 0.1, 0.25, 0.5, 1, 2.5, 5, 10, 30, 60]
                    });
                }
                metrics.AddPrometheusExporter();
            });
        if (tracingEnabled)
        {
            telemetry.ConfigureResource(resource => resource.AddService("analyzer-api"))
                .WithTracing(tracing => tracing
                    .AddAspNetCoreInstrumentation(options =>
                    {
                        options.Filter = context =>
                            !context.Request.Path.StartsWithSegments("/metrics") &&
                            !context.Request.Path.StartsWithSegments("/api/health");
                    })
                    .AddSource(AnalysisService.ActivitySourceName, "Npgsql")
                    .AddOtlpExporter());
        }
    }

    private static void ConfigurePipeline(WebApplication app, string? lab6Mode)
    {
        if (lab6Mode is not null)
        {
            var meter = app.Services.GetRequiredService<IMeterFactory>().Create(Lab6MeterName);
            meter.CreateObservableGauge("lab6.api.working_set",
                () => new Measurement<long>(Environment.WorkingSet, new KeyValuePair<string, object?>("lab6.mode", lab6Mode)),
                unit: "By", description: "Resident memory of the API process on the lab stand.");

            app.Use((HttpContext context, RequestDelegate next) =>
            {
                if (context.Request.Headers["X-Lab6-Phase"] == "measure")
                {
                    context.Features.Get<IHttpMetricsTagsFeature>()?.Tags.Add(new("lab6.mode", lab6Mode));
                }
                return next(context);
            });
        }

        app.UseExceptionHandler();

        if (app.Environment.IsDevelopment() || app.Environment.IsEnvironment("Docker"))
        {
            app.UseSwagger();
            app.UseSwaggerUI(options =>
            {
                options.SwaggerEndpoint("/swagger/v1/swagger.json", "FaultAnalyzer API v1");
                options.SwaggerEndpoint("/swagger/v2/swagger.json", "FaultAnalyzer API v2");
                options.RoutePrefix = string.Empty;
            });
        }

        app.UseHttpsRedirection();

        // Применяем политику CORS
        app.UseCors("BlazorClientPolicy");

        app.UseAuthentication();
        app.UseAuthorization();

        app.MapHealthChecks("/api/health/live", new HealthCheckOptions
        {
            Predicate = _ => false
        });

        app.MapHealthChecks("/api/health/ready", new HealthCheckOptions
        {
            Predicate = _ => true
        });

        app.UseOpenTelemetryPrometheusScrapingEndpoint();

        // Маппинг контроллеров
        app.MapControllers();
    }
}
