using Serilog;
using Serilog.Core;
using Serilog.Events;
using ZoneDefender.Service;

var levelSwitch = new LoggingLevelSwitch(LogEventLevel.Error);

Log.Logger = new LoggerConfiguration()
    .MinimumLevel.ControlledBy(levelSwitch)
    .WriteTo.File(
        Path.Combine(@"C:\ProgramData\ZoneDefender\logs", "service-.log"),
        rollingInterval: RollingInterval.Day,
        retainedFileCountLimit: 30)
    .CreateLogger();

try
{
    var host = Host.CreateDefaultBuilder(args)
        .UseWindowsService(o => o.ServiceName = "ZoneDefender")
        .ConfigureServices(s =>
        {
            s.AddSingleton(levelSwitch);
            s.AddHostedService<ZoneDefenderWorker>();
        })
        .Build();

    await host.RunAsync();
}
catch (Exception ex)
{
    Log.Fatal(ex, "Host terminated unexpectedly");
}
finally
{
    Log.CloseAndFlush();
}
