namespace DealDrop.Application.Payments;

public sealed class PaymentReconciliation(IPaymentStore store, IPaymentProvider provider)
{
    public async Task<int> ProcessDueAsync(Action<Guid> reportUnresolved, CancellationToken cancellationToken)
    {
        var due = await store.FindDueAsync(cancellationToken);
        var finalized = 0;
        foreach (var attemptId in due)
        {
            if (await store.LeaseAsync(attemptId, cancellationToken) is not { } payment)
            {
                continue;
            }
            var lookup = await provider.LookupAsync(payment.Key, cancellationToken);
            var charge = lookup.Missing ? await provider.SubmitAsync(payment, cancellationToken) : lookup.Charge;
            if (!PaymentService.IsDefinitive(charge))
            {
                reportUnresolved(attemptId);
            }
            else if (await store.FinalizeAsync(attemptId, charge!, cancellationToken))
            {
                finalized++;
            }
        }
        return finalized;
    }
}
