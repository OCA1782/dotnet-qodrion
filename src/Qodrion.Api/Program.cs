using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Qodrion.Api.Ai;
using Qodrion.Api.Audit;
using Qodrion.Api.Auth;
using Qodrion.Api.Data;
using Qodrion.Api.Data.Entities;
using Qodrion.Api.Findings;
using Qodrion.Api.Messaging;
using Qodrion.Api.PolicyLite;
using Qodrion.Api.Projects;
using Qodrion.Api.Remediation;
using Qodrion.Api.Reports;
using Qodrion.Api.Risk;
using Qodrion.Api.Scans;
using Qodrion.Api.Users;
using Qodrion.Api.WindowsAgent;
using QuestPDF.Infrastructure;

QuestPDF.Settings.License = LicenseType.Community;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOpenApi();

builder.Services.AddDbContext<QodrionDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("Postgres")));

builder.Services.Configure<JwtOptions>(builder.Configuration.GetSection(JwtOptions.SectionName));
builder.Services.AddSingleton<JwtTokenService>();

var jwtSection = builder.Configuration.GetSection(JwtOptions.SectionName);
var jwtSecret = jwtSection["Secret"]
    ?? throw new InvalidOperationException("Jwt:Secret configuration is required.");
var jwtIssuer = jwtSection["Issuer"] ?? "qodrion";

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

builder.Services.AddAuthorizationBuilder()
    .AddPolicy(Policies.AdminOnly, policy => policy.RequireRole(nameof(UserRole.Admin)))
    .AddPolicy(Policies.AdminOrApprover, policy => policy.RequireRole(nameof(UserRole.Admin), nameof(UserRole.Approver)))
    .AddPolicy(Policies.AdminOrReviewer, policy => policy.RequireRole(nameof(UserRole.Admin), nameof(UserRole.Reviewer)))
    .AddPolicy(Policies.AdminOrReviewerOrApprover, policy => policy.RequireRole(nameof(UserRole.Admin), nameof(UserRole.Reviewer), nameof(UserRole.Approver)));

builder.Services.AddScoped<IAuditLogger, AuditLogger>();

builder.Services.Configure<RabbitMqOptions>(builder.Configuration.GetSection(RabbitMqOptions.SectionName));
builder.Services.AddSingleton<IProjectFingerprintPublisher, RabbitMqProjectFingerprintPublisher>();
builder.Services.AddHostedService<ProjectFingerprintResultConsumer>();
builder.Services.AddSingleton<IScanRequestPublisher, RabbitMqScanRequestPublisher>();
builder.Services.AddHostedService<ScanResultConsumer>();
builder.Services.AddHostedService<SuppressionExpiryJob>();

builder.Services.Configure<RemediationOptions>(builder.Configuration.GetSection(RemediationOptions.SectionName));
builder.Services.AddSingleton<IRemediationDryRunPublisher, RabbitMqRemediationDryRunPublisher>();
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
builder.Services.AddDataProtection();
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
builder.Services.AddHostedService<PromptRunRetentionJob>();

builder.Services.AddHostedService<WindowsAgentHeartbeatConsumer>();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.UseDeveloperExceptionPage();
}

app.UseHttpsRedirection();

app.UseCors("WebConsole");

app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/health", () => Results.Ok(new
{
    status = "healthy",
    service = "Qodrion.Api",
    timestamp = DateTime.UtcNow
}))
.WithName("Health");

app.MapAuthEndpoints();
app.MapUserEndpoints();
app.MapAuditEndpoints();
app.MapProjectEndpoints();
app.MapScanEndpoints();
app.MapFindingEndpoints();
app.MapRiskEndpoints();
app.MapReportEndpoints();
app.MapPolicyEndpoints();
app.MapAiEndpoints();
app.MapAiSettingsEndpoints();
app.MapRemediationPlanEndpoints();
app.MapPatchRunEndpoints();
app.MapWindowsAgentEndpoints();

app.Run();

public partial class Program;
