using Project.Jobs;
using Project.Options;

namespace Project;

public class Worker(ILogger<Worker> logger, ScheduleService scheduleService) : BackgroundService
{
    private readonly ILogger<Worker> _logger = logger;
    private readonly ScheduleService _scheduleService = scheduleService;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await _scheduleService.Initialize();
            await _scheduleService.StartScheduler();

            ColorfulConsole.WriteGreen("Расписание запустилось");

            while (!stoppingToken.IsCancellationRequested)
            {
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
            }
        }
        catch (Exception)
        {
            throw;
        }
        
    }
    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await _scheduleService.ShutdownScheduler();
        await base.StopAsync(cancellationToken);
    }
}
