namespace DealDrop.Application.Payments;

public sealed class PaymentReconciliation(IPaymentStore store, IPaymentProvider provider)
{
    private static readonly TimeSpan OverdueAge = TimeSpan.FromMinutes(1);

    public async Task<int> ProcessDueAsync(Action<Guid, int, TimeSpan> reportOverdue, CancellationToken cancellationToken)
    {
        var due = await store.FindDueAsync(cancellationToken);
        var finalized = 0;
        foreach (var attemptId in due)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (await store.LeaseAsync(attemptId, cancellationToken) is not { } lease)
            {
                continue;
            }
            var lookup = await provider.LookupAsync(lease.Payment.Key, cancellationToken);
            var charge = lookup.Missing ? await provider.SubmitAsync(lease.Payment, cancellationToken) : lookup.Charge;
            if (!PaymentService.IsDefinitive(charge))
            {
                if (lease.PendingFor >= OverdueAge &&
                    (lease.PreviouslyPendingFor < OverdueAge || lease.AttemptCount % 10 == 0))
                {
                    reportOverdue(attemptId, lease.AttemptCount, lease.PendingFor);
                }
            }
            else if (await store.FinalizeAsync(attemptId, charge!, cancellationToken))
            {
                finalized++;
            }
        }
        return finalized;
    }
}
