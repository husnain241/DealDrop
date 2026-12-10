namespace DealDrop.Worker;

internal sealed class DealLifecycleOptions
{
    public int PollSeconds { get; set; } = 5;
    public int BatchSize { get; set; } = 100;
}
