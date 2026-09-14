using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Qodrion.Api.Data;
using Qodrion.Api.Reports;

namespace Qodrion.Api.Tests;

public class CustomWebApplicationFactory : WebApplicationFactory<Program>
{
    private readonly string _databaseName = Guid.NewGuid().ToString();
    private readonly string _reportsStorageRoot = Path.Combine(Path.GetTempPath(), "qodrion-tests-reports-" + Guid.NewGuid());

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<DbContextOptions<QodrionDbContext>>();
            services.RemoveAll<IDbContextOptionsConfiguration<QodrionDbContext>>();
            services.AddDbContext<QodrionDbContext>(options =>
                options.UseInMemoryDatabase(_databaseName));

            services.PostConfigure<ReportsOptions>(options => options.StorageRoot = _reportsStorageRoot);
        });
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (Directory.Exists(_reportsStorageRoot))
        {
            try
            {
                Directory.Delete(_reportsStorageRoot, recursive: true);
            }
            catch (IOException)
            {
                // Best-effort test cleanup; leftover temp dirs are harmless.
            }
        }
    }
}
