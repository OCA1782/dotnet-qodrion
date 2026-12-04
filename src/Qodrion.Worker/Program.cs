using Qodrion.Worker;
using Qodrion.Worker.Isolation;

// QODR-0168 — çocuk süreç modu: tek bir analyzer çalıştırıp çıkar (Host kurulmaz, RabbitMQ/DB'ye dokunulmaz).
if (args.Length > 0 && args[0] == AnalyzerChildHost.Flag)
{
    return await AnalyzerChildHost.RunAsync(Console.In, Console.Out);
}

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddQodrionWorker(builder.Configuration);
builder.Build().Run();
return 0;
