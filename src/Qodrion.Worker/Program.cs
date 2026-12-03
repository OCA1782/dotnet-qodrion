using Qodrion.Worker;

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddQodrionWorker(builder.Configuration);
builder.Build().Run();
