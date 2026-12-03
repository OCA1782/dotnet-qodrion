using Qodrion.WindowsAgent;

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddQodrionWindowsAgent(builder.Configuration);
builder.Build().Run();
