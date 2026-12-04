using System.Diagnostics.Metrics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using OpenTelemetry.Metrics;
using Qodrion.Api.Audit;
using Qodrion.Api.Auth;
using Qodrion.Api.Data;
using Qodrion.Api.Data.Entities;
using Qodrion.Api.Messaging;
using Qodrion.Api.Observability;
using Qodrion.Messaging;
using Qodrion.Tests.Shared;
using RabbitMQ.Client;
using Xunit;

namespace Qodrion.Api.Tests;

/// <summary>QODR-0165 (Faz 5) — korelasyon kimliği, metrikler, OpenTelemetry kaydı.</summary>
public class Phase5ObservabilityTests
{
    /// <summary>Belirli bir sayaç/histogramın ölçümlerini (etiket süzgeciyle) toplar.</summary>
    private sealed class Capture : IDisposable
    {
        private readonly MeterListener _listener = new();
        public List<(long Value, string? Queue)> Longs { get; } = [];
        public List<double> Doubles { get; } = [];

        public Capture(string instrumentName)
        {
            _listener.InstrumentPublished = (instrument, listener) =>
            {
                if (instrument.Name == instrumentName)
                {
                    listener.EnableMeasurementEvents(instrument);
                }
            };
            _listener.SetMeasurementEventCallback<long>((_, value, tags, _) => Longs.Add((value, Queue(tags))));
            _listener.SetMeasurementEventCallback<double>((_, value, _, _) => Doubles.Add(value));
            _listener.Start();
        }

        private static string? Queue(ReadOnlySpan<KeyValuePair<string, object?>> tags)
        {
            foreach (var tag in tags)
            {
                if (tag.Key == "queue")
                {
                    return tag.Value as string;
                }
            }

            return null;
        }

        public void Observe() => _listener.RecordObservableInstruments();

        public void Dispose() => _listener.Dispose();
    }

    private static (QodrionDbContext Db, ServiceProvider Services) NewDb()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddScoped<IAuditLogger, AuditLogger>();
        services.AddDataProtection().SetApplicationName("qodrion-obs-tests");
        var name = Guid.NewGuid().ToString();
        services.AddDbContext<QodrionDbContext>(o => o.UseInMemoryDatabase(name));
        var provider = services.BuildServiceProvider();
        return (provider.GetRequiredService<QodrionDbContext>(), provider);
    }

    private static OutboxDispatcher Dispatcher(TimeProvider time, int maxAttempts = 20) => new(
        null!, Options.Create(new RabbitMqOptions { Host = "127.0.0.1", Port = 1 }),
        Options.Create(new OutboxOptions { MaxAttempts = maxAttempts }), new OutboxSignal(), NullLogger<OutboxDispatcher>.Instance, time);

    // ---------------- Korelasyon kimliği ----------------

    [Theory]
    [InlineData("abc-123_X.y", true)]
    [InlineData("", false)]
    [InlineData("içinde boşluk var", false)]
    [InlineData("a/b", false)]
    public void CorrelationId_Resolve_KeepsValidIds_AndReplacesGarbage(string incoming, bool kept)
    {
        var resolved = CorrelationId.Resolve(incoming);
        if (kept)
        {
            Assert.Equal(incoming, resolved);
        }
        else
        {
            Assert.NotEqual(incoming, resolved);
            Assert.Matches("^[0-9a-f]{32}$", resolved);
        }

        Assert.Matches("^[0-9a-f]{32}$", CorrelationId.Resolve(null));
        Assert.Equal(64, CorrelationId.Resolve(new string('a', 64)).Length);
        Assert.Matches("^[0-9a-f]{32}$", CorrelationId.Resolve(new string('a', 65)));
    }

    [Fact]
    public async Task Api_EchoesAValidCorrelationId_GeneratesOneOtherwise_AndPutsItInErrors()
    {
        using var factory = new CustomWebApplicationFactory();
        var client = factory.CreateClient();

        var request = new HttpRequestMessage(HttpMethod.Get, "/api/auth/status");
        request.Headers.Add("X-Correlation-Id", "istek-42");
        Assert.Equal("istek-42", (await client.SendAsync(request)).Headers.GetValues("X-Correlation-Id").Single());

        var generated = (await client.GetAsync("/api/auth/status")).Headers.GetValues("X-Correlation-Id").Single();
        Assert.Matches("^[0-9a-f]{32}$", generated);

        var bad = new HttpRequestMessage(HttpMethod.Get, "/api/auth/status");
        bad.Headers.Add("X-Correlation-Id", "kötü değer!");
        Assert.NotEqual("kötü değer!", (await client.SendAsync(bad)).Headers.GetValues("X-Correlation-Id").Single());

        // Hata yanıtı da aynı kimliği taşır → kullanıcı/destek loglarda aramak için kullanabilir.
        var failing = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login") { Content = JsonContent.Create(new LoginRequest(new string('u', 101), "x")) };
        failing.Headers.Add("X-Correlation-Id", "hata-7");
        var response = await client.SendAsync(failing);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("hata-7", json.RootElement.GetProperty("correlationId").GetString());
    }

    [Fact]
    public async Task OutboxRow_CarriesTheRequestCorrelationId_FromHttpToTheQueue()
    {
        using var factory = new CustomWebApplicationFactory();
        var client = factory.CreateClient();
        await client.PostAsJsonAsync("/api/setup/first-admin", new FirstAdminSetupRequest("T", "A", "admin", "Str0ngP@ssw0rd!"));
        var login = await (await client.PostAsJsonAsync("/api/auth/login", new LoginRequest("admin", "Str0ngP@ssw0rd!"))).Content.ReadFromJsonAsync<LoginResponse>();
        var dir = Directory.CreateTempSubdirectory("qodrion-p5-");
        try
        {
            var request = new HttpRequestMessage(HttpMethod.Post, "/api/projects")
            {
                Content = JsonContent.Create(new { name = "P", path = dir.FullName, domain = "Other", criticality = "Normal", ignoreRules = Array.Empty<string>() }),
            };
            request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", login!.Token);
            request.Headers.Add("X-Correlation-Id", "izle-bu-12345");
            Assert.Equal(HttpStatusCode.Created, (await client.SendAsync(request)).StatusCode);

            using var scope = factory.Services.CreateScope();
            var row = await scope.ServiceProvider.GetRequiredService<QodrionDbContext>().OutboxMessages.SingleAsync();
            Assert.Equal("izle-bu-12345", row.CorrelationId);
        }
        finally
        {
            dir.Delete(true);
        }
    }

    [RabbitMqFact]
    public async Task Dispatcher_PutsTheCorrelationIdOnTheMessage_AndDeadLetterKeepsIt()
    {
        await RabbitMqTestSupport.PurgeAsync(RabbitMqOptions.ScanRequestedQueue);
        var (db, services) = NewDb();
        await using var _ = services;
        var provider = services.GetRequiredService<IDataProtectionProvider>();
        var protector = provider.CreateProtector(OutboxPublisher.ProtectorPurpose);
        await new OutboxPublisher(db, provider, new OutboxSignal())
            .PublishAsync(new ScanRequested(Guid.NewGuid(), Guid.NewGuid(), "/p", []));
        (await db.OutboxMessages.SingleAsync()).CorrelationId = "kor-999";
        await db.SaveChangesAsync();
        var dispatcher = new OutboxDispatcher(null!, Options.Create(new RabbitMqOptions
        {
            Host = RabbitMqTestSupport.Host, Port = RabbitMqTestSupport.Port, Username = RabbitMqTestSupport.Username, Password = RabbitMqTestSupport.Password,
        }), Options.Create(new OutboxOptions()), new OutboxSignal(), NullLogger<OutboxDispatcher>.Instance);

        Assert.Equal(1, await dispatcher.DispatchPendingAsync(db, protector, CancellationToken.None));

        var factory = new ConnectionFactory
        {
            HostName = RabbitMqTestSupport.Host, Port = RabbitMqTestSupport.Port, UserName = RabbitMqTestSupport.Username, Password = RabbitMqTestSupport.Password,
        };
        await using var connection = await factory.CreateConnectionAsync();
        await using var channel = await connection.CreateChannelAsync();
        var got = await channel.BasicGetAsync(RabbitMqOptions.ScanRequestedQueue, autoAck: false);
        Assert.NotNull(got);
        Assert.Equal("kor-999", Correlation.Read(got.BasicProperties));

        // Poison mesaj → dead-letter; korelasyon kimliği dead kuyruğundaki mesajda korunur.
        await DeadLetter.HandleFailureAsync(channel, RabbitMqOptions.ScanRequestedQueue,
            new RabbitMQ.Client.Events.BasicDeliverEventArgs("t", got.DeliveryTag, false, got.Exchange, got.RoutingKey, got.BasicProperties!, got.Body),
            new JsonException("bozuk"), NullLogger.Instance, CancellationToken.None);
        var dead = await channel.BasicGetAsync(DeadLetter.QueueFor(RabbitMqOptions.ScanRequestedQueue), autoAck: true);
        Assert.NotNull(dead);
        Assert.Equal("kor-999", Correlation.Read(dead.BasicProperties));
    }

    [Fact]
    public void Correlation_Read_HandlesAllHeaderShapes()
    {
        Assert.Null(Correlation.Read(null));
        Assert.Null(Correlation.Read(new BasicProperties()));
        Assert.Equal("a", Correlation.Read(new BasicProperties { Headers = new Dictionary<string, object?> { [Correlation.HeaderName] = "a" } }));
        Assert.Equal("b", Correlation.Read(new BasicProperties { Headers = new Dictionary<string, object?> { [Correlation.HeaderName] = "b"u8.ToArray() } }));
        Assert.Null(Correlation.Read(new BasicProperties { Headers = new Dictionary<string, object?> { [Correlation.HeaderName] = 5 } }));
        Assert.Null(Correlation.BeginScope(NullLogger.Instance, new BasicProperties()));
        Assert.NotNull(Correlation.BeginScope(NullLogger.Instance, new BasicProperties { Headers = new Dictionary<string, object?> { [Correlation.HeaderName] = "x" } }));
    }

    // ---------------- Metrikler ----------------

    [Fact]
    public async Task Metrics_CountOutboxFailuresAbandonmentsAndTrackPendingDepth()
    {
        var (db, services) = NewDb();
        await using var _ = services;
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 12, 4, 10, 0, 0, TimeSpan.Zero));
        var protector = services.GetRequiredService<IDataProtectionProvider>().CreateProtector(OutboxPublisher.ProtectorPurpose);
        var queue = "metrik-" + Guid.NewGuid().ToString("N");
        db.OutboxMessages.Add(new OutboxMessage { Id = Guid.NewGuid(), Queue = queue, ProtectedPayload = "x", CreatedAtUtc = time.GetUtcNow().UtcDateTime, NextAttemptAtUtc = time.GetUtcNow().UtcDateTime });
        await db.SaveChangesAsync();

        using var failed = new Capture("qodrion.outbox.failed");
        using var abandoned = new Capture("qodrion.outbox.abandoned");
        using var pending = new Capture("qodrion.outbox.pending");
        await Dispatcher(time, maxAttempts: 2).DispatchPendingAsync(db, protector, CancellationToken.None); // 1. başarısızlık
        time.Advance(TimeSpan.FromMinutes(1));
        await Dispatcher(time, maxAttempts: 2).DispatchPendingAsync(db, protector, CancellationToken.None); // 2. → vazgeçildi
        pending.Observe();

        Assert.Equal(2, failed.Longs.Count(m => m.Queue == queue));
        Assert.Equal(1, abandoned.Longs.Count(m => m.Queue == queue));
        Assert.Contains(pending.Longs, m => m.Value >= 0); // gauge yayınlandı (son tur sonrası bekleyen sayısı)
    }

    [Fact]
    public async Task Metrics_CountStuckJobsClosedByTheReconciler()
    {
        var (db, services) = NewDb();
        await using var _ = services;
        var tenant = new Tenant { Id = Guid.NewGuid(), Name = "A" };
        var project = new Project { Id = Guid.NewGuid(), TenantId = tenant.Id, Name = "P", LocalPathHash = "h" };
        db.AddRange(tenant, project,
            new ScanRun { Id = Guid.NewGuid(), ProjectId = project.Id, Status = ScanStatus.Queued, CreatedAtUtc = DateTime.UtcNow.AddHours(-9) },
            new ScanRun { Id = Guid.NewGuid(), ProjectId = project.Id, Status = ScanStatus.Queued, CreatedAtUtc = DateTime.UtcNow.AddHours(-9) });
        await db.SaveChangesAsync();
        using var stuck = new Capture("qodrion.stuckjobs.failed");

        await StuckJobReconciler.RunOnceAsync(db, new AuditLogger(db), TimeSpan.FromMinutes(60), DateTime.UtcNow);

        Assert.Contains(stuck.Longs, m => m.Value == 2);
    }

    [Fact]
    public void OpenTelemetry_IsRegistered_WithTheQodrionMeters()
    {
        using var factory = new CustomWebApplicationFactory();
        Assert.NotNull(factory.Services.GetService<MeterProvider>());
        Assert.NotNull(factory.Services.GetService<OpenTelemetry.Trace.TracerProvider>());
    }
}
