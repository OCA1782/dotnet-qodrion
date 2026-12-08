using System.Text;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.DataProtection.Repositories;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Qodrion.Api.Ai;
using Qodrion.Api.Audit;
using Qodrion.Api.Auth;
using Qodrion.Api.Data;
using Qodrion.Api.Data.Entities;
using Qodrion.Api.Findings;
using Qodrion.Api.Git;
using Qodrion.Api.Messaging;
using Qodrion.Api.PolicyLite;
using Qodrion.Api.Projects;
using Qodrion.Api.Remediation;
using Qodrion.Api.Reports;
using Qodrion.Api.Risk;
using Qodrion.Api.Scans;
using Qodrion.Api.Users;
using Qodrion.Api.WindowsAgent;
using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using QuestPDF.Infrastructure;

QuestPDF.Settings.License = LicenseType.Community;

var builder = WebApplication.CreateBuilder(args);

// QODR-0162 — yanlış/eksik yapılandırma servis ayağa kalkmadan, tüm hatalar birlikte raporlanarak reddedilir.
Qodrion.Api.Config.StartupConfigValidator.ValidateOrThrow(builder.Configuration, builder.Environment.IsDevelopment());

builder.Services.AddOpenApi();

// QODR-0163 — .NET 10 minimal API doğrulaması: request DTO'larındaki DataAnnotations (uzunluk üst sınırları) otomatik
// uygulanır; ihlalde 400 + problem+json döner. Hata yanıtları `message` alanını da taşır (web arayüzü bunu okur).
builder.Services.AddValidation();
builder.Services.AddProblemDetails(options => options.CustomizeProblemDetails = context =>
{
    var problem = context.ProblemDetails;
    problem.Extensions["traceId"] = context.HttpContext.TraceIdentifier;
    problem.Extensions["correlationId"] = context.HttpContext.Items[Qodrion.Api.Observability.CorrelationId.ItemKey];
    problem.Extensions["message"] = problem is Microsoft.AspNetCore.Http.HttpValidationProblemDetails { Errors.Count: > 0 } validation
        ? validation.Errors.First().Value.FirstOrDefault() ?? problem.Title
        : problem.Detail ?? problem.Title;
});
builder.WebHost.ConfigureKestrel(kestrel => kestrel.Limits.MaxRequestBodySize = 10 * 1024 * 1024); // policy YAML içe aktarımı dahil makul üst sınır

builder.Services.AddDbContext<QodrionDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("Postgres"))
        // QODR-0161 — tenant global filtresi hem Project hem onun bağlı olduğu varlıklarda aynı kapsamla uygulanır;
        // "gerekli ilişkinin filtrelenmesi" uyarısı (10622) bu tasarımda bilinçli/beklenen, log gürültüsü olmasın.
        .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.CoreEventId.PossibleIncorrectRequiredNavigationWithQueryFilterInteractionWarning)));

builder.Services.Configure<JwtOptions>(builder.Configuration.GetSection(JwtOptions.SectionName));
builder.Services.AddSingleton<JwtTokenService>();

builder.Services.Configure<ScanPathOptions>(builder.Configuration.GetSection(ScanPathOptions.SectionName));

var jwtSection = builder.Configuration.GetSection(JwtOptions.SectionName);
var jwtSecret = jwtSection["Secret"]
    ?? throw new InvalidOperationException("Jwt:Secret configuration is required.");
var jwtIssuer = jwtSection["Issuer"] ?? "qodrion";

// QODR-0126 — appsettings.json'daki `Jwt:Secret`, bilinen bir placeholder
// string'idir (`appsettings.Development.json` bunu dev'de override eder).
// Development DIŞINDA bu placeholder'la (veya yeterince güçlü olmayan bir
// secret'la) başlatmak, herkesin bildiği bir JWT imzalama key'iyle
// çalışmak anlamına gelir — fail-fast ile engellenir.
const string PlaceholderJwtSecret = "REPLACE_WITH_A_STRONG_SECRET_VIA_ENV_VAR_OR_USER_SECRETS";
if (!builder.Environment.IsDevelopment() && (jwtSecret == PlaceholderJwtSecret || jwtSecret.Length < 32))
{
    throw new InvalidOperationException(
        "Jwt:Secret must be overridden with a strong, unique secret (at least 32 characters) outside the Development environment.");
}

builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = jwtIssuer,
            ValidateAudience = true,
            ValidAudience = jwtIssuer,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtSecret)),
            ValidateLifetime = true,
        };
    });

// QODR-0061 — Web Console UI (Faz 2), farklı bir origin'den (ör.
// http://localhost:3000) tarayıcı tabanlı fetch çağrıları için CORS
// gereklidir; bugüne kadar hiçbir gerçek tarayıcıdan test edilmediğinden
// (yalnızca curl/gh api/sunucu-sunucu çağrıları) bu boşluk fark
// edilmemişti — tarayıcı OPTIONS preflight'ı olmadan 405 dönüyordu.
var corsAllowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>()
    ?? ["http://localhost:3000"];
builder.Services.AddCors(options =>
{
    options.AddPolicy("WebConsole", policy =>
        policy.WithOrigins(corsAllowedOrigins).AllowAnyHeader().AllowAnyMethod());
});

// QODR-0128 — `/api/auth/login`'de daha önce hiç brute-force koruması
// yoktu. IP-bazlı partitioned fixed-window: `AddFixedWindowLimiter`'ın
// varsayılanı GLOBAL bir pencere paylaştırır (tüm çağıranlar aynı
// sayaç) — bu yüzden `AddPolicy` + özel bir partition key (IP) kullanılır.
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.OnRejected = async (context, cancellationToken) =>
    {
        context.HttpContext.Response.ContentType = "application/json";
        await context.HttpContext.Response.WriteAsJsonAsync(
            new { message = "Too many requests. Please try again later." }, cancellationToken);
    };

    options.AddPolicy("login", httpContext => RateLimitPartition.GetFixedWindowLimiter(
        partitionKey: httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        factory: _ => new FixedWindowRateLimiterOptions
        {
            Window = TimeSpan.FromMinutes(1),
            PermitLimit = 5,
            QueueLimit = 0,
        }));

    // QODR-0155 — `/api/tenants` bilinçli olarak gate'lenmemiş (QODR-0095:
    // yeni bir tenant'ın kendi admin'ini kaydedebilmesinin tek yolu), ama
    // kimlik doğrulamasız ve önceden hiçbir hız sınırı yoktu — otomatik,
    // kitlesel tenant/kullanıcı oluşturmaya açıktı. `login` ile aynı desen,
    // daha sıkı bir pencere (saatte birkaç kayıt, bir self-serve kurulum
    // akışı için yeterli).
    options.AddPolicy("tenant-signup", httpContext => RateLimitPartition.GetFixedWindowLimiter(
        partitionKey: httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        factory: _ => new FixedWindowRateLimiterOptions
        {
            Window = TimeSpan.FromHours(1),
            PermitLimit = 3,
            QueueLimit = 0,
        }));
});

builder.Services.AddAuthorizationBuilder()
    .AddPolicy(Policies.AdminOnly, policy => policy.RequireRole(nameof(UserRole.Admin)))
    .AddPolicy(Policies.ApproverOnly, policy => policy.RequireRole(nameof(UserRole.Approver)))
    .AddPolicy(Policies.AdminOrApprover, policy => policy.RequireRole(nameof(UserRole.Admin), nameof(UserRole.Approver)))
    .AddPolicy(Policies.AdminOrReviewer, policy => policy.RequireRole(nameof(UserRole.Admin), nameof(UserRole.Reviewer)))
    .AddPolicy(Policies.AdminOrReviewerOrApprover, policy => policy.RequireRole(nameof(UserRole.Admin), nameof(UserRole.Reviewer), nameof(UserRole.Approver)));

builder.Services.AddHealthChecks()
    .AddCheck<Qodrion.Api.Health.DatabaseHealthCheck>("database", tags: ["ready"])
    .AddCheck<Qodrion.Api.Health.RabbitMqHealthCheck>("rabbitmq", tags: ["ready"])
    .AddCheck<Qodrion.Api.Health.OutboxHealthCheck>("outbox", tags: ["ready"]);
builder.Services.AddSingleton(TimeProvider.System); // QODR-0164 — zaman bağımlılığı enjekte edilebilir
builder.Services.AddHttpContextAccessor();

// QODR-0165 — OpenTelemetry: metrikler (ASP.NET Core, HTTP istemci, runtime, Qodrion outbox/dead-letter) ve izler.
// `OTEL_EXPORTER_OTLP_ENDPOINT` verilirse OTLP ile dışa aktarılır; verilmezse toplanır ama dışarı gönderilmez.
var openTelemetry = builder.Services.AddOpenTelemetry()
    .ConfigureResource(resource => resource.AddService("qodrion-api"))
    .WithMetrics(metrics => metrics
        .AddAspNetCoreInstrumentation().AddHttpClientInstrumentation().AddRuntimeInstrumentation()
        .AddMeter(Qodrion.Api.Observability.QodrionMetrics.MeterName, "Qodrion.Messaging"))
    // QODR-0178: "Qodrion.Api" kaynağı — outbox yayını ve sonuç tüketicileri span üretir (traceparent/korelasyonla Worker izine bağlanır).
    .WithTracing(tracing => tracing.AddAspNetCoreInstrumentation().AddHttpClientInstrumentation().AddSource(Qodrion.Api.Observability.QodrionMetrics.ActivitySourceName));
if (!string.IsNullOrWhiteSpace(builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]))
{
    openTelemetry.UseOtlpExporter();
}
builder.Services.AddScoped<ICurrentTenant, HttpContextCurrentTenant>();
builder.Services.AddScoped<IAuditLogger, AuditLogger>();

builder.Services.Configure<RabbitMqOptions>(builder.Configuration.GetSection(RabbitMqOptions.SectionName));
// QODR-0160 — publish'ler broker'a doğrudan değil, dayanıklı outbox tablosuna yazılır;
// OutboxDispatcher teslim eder (RabbitMQ geçici erişilemese de mesaj kaybolmaz).
builder.Services.Configure<OutboxOptions>(builder.Configuration.GetSection(OutboxOptions.SectionName));
builder.Services.AddSingleton<OutboxSignal>();
builder.Services.AddScoped<OutboxPublisher>();
builder.Services.AddScoped<IProjectFingerprintPublisher>(sp => sp.GetRequiredService<OutboxPublisher>());
builder.Services.AddScoped<IScanRequestPublisher>(sp => sp.GetRequiredService<OutboxPublisher>());
builder.Services.AddScoped<IRemediationDryRunPublisher>(sp => sp.GetRequiredService<OutboxPublisher>());
builder.Services.AddHostedService<OutboxDispatcher>();
builder.Services.AddHostedService<ProjectFingerprintResultConsumer>();
builder.Services.AddHostedService<ScanResultConsumer>();
builder.Services.Configure<GovernanceOptions>(builder.Configuration.GetSection(GovernanceOptions.SectionName)); // QODR-0172/0174
builder.Services.AddHostedService<SuppressionExpiryJob>();
// QODR-0161 — takılı iş bekçisi.
builder.Services.Configure<RetentionOptions>(builder.Configuration.GetSection(RetentionOptions.SectionName)); // QODR-0166
builder.Services.Configure<ReconcilerOptions>(builder.Configuration.GetSection(ReconcilerOptions.SectionName));
builder.Services.AddHostedService<StuckJobReconciler>();

builder.Services.Configure<RemediationOptions>(builder.Configuration.GetSection(RemediationOptions.SectionName));
builder.Services.AddHostedService<RemediationResultConsumer>();
builder.Services.AddHostedService<PatchRunRetentionJob>();

builder.Services.Configure<ReportsOptions>(builder.Configuration.GetSection(ReportsOptions.SectionName));
builder.Services.AddSingleton<ReportGenerationQueue>();
builder.Services.AddHostedService<ReportGenerationWorker>();
builder.Services.AddHostedService<ReportRetentionJob>();
builder.Services.AddHostedService<ArtifactRetentionJob>();

// QODR-0071 — sağlayıcı seçimi `IOptions<AiOptions>` üzerinden, IAiProvider
// ilk çözümlendiğinde (host tamamen kurulduktan sonra) tembel olarak
// yapılır — `builder.Configuration`'ı burada senkron okuyup karar vermek,
// `WebApplicationFactory` tabanlı testlerin `ConfigureAppConfiguration` ile
// eklediği override'ların henüz görünür olmaması riskini taşır. Bu ayrıca
// `AnthropicAiProvider`'ın yalnızca gerçekten seçildiğinde (API anahtarı
// zorunluluğu dahil) inşa edilmesini sağlar — Stub varsayılanken hiç
// oluşturulmaz.
builder.Services.Configure<AiOptions>(builder.Configuration.GetSection(AiOptions.SectionName));
// QODR-0158 — şifreli Git PAT'leri ve tenant AI API anahtarları
// DataProtection ile korunur. Konteynerde varsayılan anahtar deposu
// kalıcı değildir: konteyner yeniden oluşturulunca eski anahtar kaybolur ve
// DB'deki şifreli değerler çözülemez olur. `DataProtection:KeysPath`
// verilirse (docker-compose bunu kalıcı bir volume'a bağlar) anahtarlar
// orada saklanır; boşsa framework varsayılanı (geliştirici makinesinde
// kullanıcı profili — kalıcı) kullanılır. Yol, host tamamen kurulduktan
// sonra (QODR-0071'deki gibi) tembel okunur; böylece test
// `ConfigureAppConfiguration` override'ları da görünür.
var dataProtection = builder.Services.AddDataProtection().SetApplicationName("Qodrion");

// QODR-0165 — ANAHTARLAR DİSKTE ŞİFRELİ. Varsayılan anahtar halkası XML'de düz metin master key tutar (volume'a
// erişen herkes DB'deki şifreli Git PAT / AI anahtarlarını çözebilir). `DataProtection:CertificatePath`
// verilirse anahtarlar X509 sertifikasıyla şifrelenir; sertifika ROTASYONU için eski sertifikalar
// `DataProtection:PreviousCertificatePaths` ile verilir (eski anahtarlar çözülmeye devam eder).
// Bkz. docs: operations/dataprotection-anahtar-rotasyonu.md.
var dpCertificatePath = builder.Configuration["DataProtection:CertificatePath"];
if (!string.IsNullOrWhiteSpace(dpCertificatePath))
{
    var dpCertificatePassword = builder.Configuration["DataProtection:CertificatePassword"];
    var current = System.Security.Cryptography.X509Certificates.X509CertificateLoader.LoadPkcs12FromFile(dpCertificatePath, dpCertificatePassword);
    var previous = (builder.Configuration.GetSection("DataProtection:PreviousCertificatePaths").Get<string[]>() ?? [])
        .Select(path => System.Security.Cryptography.X509Certificates.X509CertificateLoader.LoadPkcs12FromFile(
            path, builder.Configuration["DataProtection:PreviousCertificatePassword"] ?? dpCertificatePassword));
    dataProtection.ProtectKeysWithCertificate(current);
    dataProtection.UnprotectKeysWithAnyCertificate([current, .. previous]);
}

builder.Services.AddOptions<KeyManagementOptions>().Configure<IConfiguration, ILoggerFactory>(
    (options, configuration, loggerFactory) =>
    {
        var keysPath = configuration["DataProtection:KeysPath"];
        if (!string.IsNullOrWhiteSpace(keysPath))
        {
            options.XmlRepository = new FileSystemXmlRepository(new DirectoryInfo(keysPath), loggerFactory);
        }
    });
builder.Services.AddSingleton<StubAiProvider>();
builder.Services.AddSingleton<IAiProvider>(sp =>
{
    var aiOptions = sp.GetRequiredService<IOptions<AiOptions>>().Value;
    return aiOptions.Provider switch
    {
        AiOptions.AnthropicProvider => new AnthropicAiProvider(aiOptions.AnthropicApiKey!, aiOptions.AnthropicModel!, aiOptions.TimeoutSeconds),
        AiOptions.OpenAiProvider => new OpenAiAiProvider(aiOptions.OpenAiApiKey!, aiOptions.OpenAiModel!),
        _ => sp.GetRequiredService<StubAiProvider>(),
    };
});
// QODR-0109 — `AiEndpoints`/`ReportGenerationWorker` bu resolver'ı
// enjekte eder; yukarıdaki `IAiProvider` singleton'ı, hiçbir
// `TenantAiConfig`'i olmayan tenant'lar için düşülen global varsayılan
// olarak kalır (geriye dönük uyumlu).
builder.Services.AddScoped<IAiProviderResolver, AiProviderResolver>();
// Ayarlar > AI Sağlayıcı: "Modelleri Listele" için sağlayıcının model listesi uç noktası (anahtarla).
builder.Services.AddHttpClient<IAiModelCatalog, AiModelCatalog>(client => client.Timeout = TimeSpan.FromSeconds(30));
builder.Services.AddScoped<GitCredentialResolver>();
builder.Services.AddHostedService<PromptRunRetentionJob>();

builder.Services.AddHostedService<WindowsAgentHeartbeatConsumer>();

var app = builder.Build();

// QODR-0159 — API daha önce hiçbir yerde EF migration uygulamıyordu ve README'de de bir
// "database update" adımı yoktu: temiz bir `docker compose up` sonrası şema oluşmadığından
// her istek 'relation "Users" does not exist' ile düşüyordu (v6.1 Sprint 0 DoD: "Local stack
// tek komutla kalkar"). Artık bekleyen migration'lar başlangıçta uygulanır. Yalnızca ilişkisel
// sağlayıcıda çalışır (testlerin InMemory'sinde atlanır); `Database:MigrateOnStartup=false` ile kapatılabilir.
if (app.Configuration.GetValue("Database:MigrateOnStartup", true))
{
    using var migrationScope = app.Services.CreateScope();
    var migrationDb = migrationScope.ServiceProvider.GetRequiredService<QodrionDbContext>();
    // QODR-0162 — çoklu kopya yarışına karşı advisory lock ile.
    await MigrationRunner.MigrateWithLockAsync(migrationDb);
}

// QODR-0163 — yakalanmamış istisnalar TÜM ortamlarda tutarlı problem+json'a çevrilir (stack trace sızmaz):
// geçersiz/eksik gövde → 400, diğerleri → 500 + traceId (ayrıntı yalnızca loglarda).
app.UseMiddleware<Qodrion.Api.Observability.CorrelationIdMiddleware>();
app.UseExceptionHandler(errorApp => errorApp.Run(async context =>
{
    var error = context.Features.Get<Microsoft.AspNetCore.Diagnostics.IExceptionHandlerFeature>()?.Error;
    var isClientError = error is BadHttpRequestException or System.Text.Json.JsonException;
    var status = isClientError ? StatusCodes.Status400BadRequest : StatusCodes.Status500InternalServerError;
    if (!isClientError)
    {
        context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("Qodrion.Api.Unhandled")
            .LogError(error, "Yakalanmamış istisna (TraceId={TraceId}).", context.TraceIdentifier);
    }

    context.Response.StatusCode = status;
    await context.RequestServices.GetRequiredService<IProblemDetailsService>().TryWriteAsync(new ProblemDetailsContext
    {
        HttpContext = context,
        ProblemDetails =
        {
            Status = status,
            Title = isClientError ? "Geçersiz istek" : "Sunucu hatası",
            Detail = isClientError ? "İstek gövdesi geçersiz veya eksik." : "Beklenmeyen bir hata oluştu.",
        },
    });
}));

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseHttpsRedirection();

// QODR-0127 — saf bir JSON API olduğundan (hiçbir gömülü/render edilen
// içerik yok) `default-src 'none'` güvenle uygulanabilir.
app.Use(async (context, next) =>
{
    context.Response.Headers["X-Content-Type-Options"] = "nosniff";
    context.Response.Headers["X-Frame-Options"] = "DENY";
    context.Response.Headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
    context.Response.Headers["Content-Security-Policy"] = "default-src 'none'";
    await next();
});

app.UseCors("WebConsole");

app.UseRateLimiter();

app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/health", () => Results.Ok(new
{
    status = "healthy",
    service = "Qodrion.Api",
    timestamp = DateTime.UtcNow
}))
.WithName("Health");

// QODR-0162 — liveness: süreç ayakta mı (bağımlılık kontrolü yok). Readiness: DB (Unhealthy→503), RabbitMQ/outbox (Degraded→200).
app.MapHealthChecks("/health/live", new Microsoft.AspNetCore.Diagnostics.HealthChecks.HealthCheckOptions { Predicate = _ => false });
app.MapHealthChecks("/health/ready", new Microsoft.AspNetCore.Diagnostics.HealthChecks.HealthCheckOptions
{
    Predicate = check => check.Tags.Contains("ready"),
    ResponseWriter = async (context, report) =>
    {
        context.Response.ContentType = "application/json";
        await context.Response.WriteAsJsonAsync(new
        {
            status = report.Status.ToString(),
            checks = report.Entries.ToDictionary(e => e.Key, e => new { status = e.Value.Status.ToString(), description = e.Value.Description }),
        });
    },
});
app.MapAuthEndpoints();
app.MapUserEndpoints();
app.MapAuditEndpoints();
app.MapMessagingOpsEndpoints();
app.MapProjectEndpoints();
app.MapScanEndpoints();
app.MapFolderBrowseEndpoints();
app.MapFindingEndpoints();
app.MapRiskEndpoints();
app.MapReportEndpoints();
app.MapPolicyEndpoints();
app.MapAiEndpoints();
app.MapAiSettingsEndpoints();
app.MapGitCredentialEndpoints();
app.MapRemediationPlanEndpoints();
app.MapPatchRunEndpoints();
app.MapWindowsAgentEndpoints();

app.Run();

public partial class Program;
