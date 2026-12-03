using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Qodrion.Api.Data;
using Qodrion.Api.Remediation;
using Qodrion.Api.Reports;

namespace Qodrion.Api.Tests;

public class CustomWebApplicationFactory : WebApplicationFactory<Program>
{
    private readonly string _databaseName = Guid.NewGuid().ToString();
    private readonly string _reportsStorageRoot = Path.Combine(Path.GetTempPath(), "qodrion-tests-reports-" + Guid.NewGuid());
    private readonly string _remediationStorageRoot = Path.Combine(Path.GetTempPath(), "qodrion-tests-remediation-" + Guid.NewGuid());

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<DbContextOptions<QodrionDbContext>>();
            services.RemoveAll<IDbContextOptionsConfiguration<QodrionDbContext>>();
            services.AddDbContext<QodrionDbContext>(options =>
                options.UseInMemoryDatabase(_databaseName));

            // QODR-0160 — testlerde gerçek bir broker'a (CI'da localhost) mesaj sızmasın.
            services.PostConfigure<Qodrion.Api.Messaging.OutboxOptions>(options => options.Enabled = false);
            services.PostConfigure<Qodrion.Api.Messaging.ReconcilerOptions>(options => options.Enabled = false);
            services.PostConfigure<ReportsOptions>(options => options.StorageRoot = _reportsStorageRoot);
            services.PostConfigure<RemediationOptions>(options => options.StorageRoot = _remediationStorageRoot);
        });
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        DeleteBestEffort(_reportsStorageRoot);
        DeleteBestEffort(_remediationStorageRoot);
    }

    private static void DeleteBestEffort(string path)
    {
        if (Directory.Exists(path))
        {
            try
            {
                Directory.Delete(path, recursive: true);
            }
            catch (IOException)
            {
                // Best-effort test cleanup; leftover temp dirs are harmless.
            }
        }
    }
}
