namespace DealDrop.Worker;

internal sealed class ReservationExpirationOptions
{
    public int PollSeconds { get; set; } = 5;
    public int BatchSize { get; set; } = 100;
}
