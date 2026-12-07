using System.Security.Claims;
using DealDrop.Application.Accounts;
using DealDrop.Application.Authorization;
using DealDrop.Domain.Reservations;
using Microsoft.AspNetCore.Authorization;

namespace DealDrop.Api.Security;

public static class AccessPolicies
{
    public const string AdminOnly = nameof(AdminOnly);
    public const string StaffOnly = nameof(StaffOnly);
    public const string CustomerOnly = nameof(CustomerOnly);
    public const string StaffDeal = nameof(StaffDeal);
    public const string CustomerRecord = nameof(CustomerRecord);
    public const string CustomerHeldReservation = nameof(CustomerHeldReservation);

    internal static void Configure(AuthorizationOptions options)
    {
        options.FallbackPolicy = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build();
        options.AddPolicy(AdminOnly, policy => policy.RequireRole(BusinessRoles.Admin));
        options.AddPolicy(StaffOnly, policy => policy.RequireRole(BusinessRoles.Admin, BusinessRoles.DealManager));
        options.AddPolicy(CustomerOnly, policy => policy.RequireRole(BusinessRoles.Customer));
        options.AddPolicy(StaffDeal, policy => policy.RequireRole(BusinessRoles.Admin, BusinessRoles.DealManager)
            .AddRequirements(new ResourceAccessRequirement(StaffDeal)));
        options.AddPolicy(CustomerRecord, policy => policy.RequireRole(BusinessRoles.Customer)
            .AddRequirements(new ResourceAccessRequirement(CustomerRecord)));
        options.AddPolicy(CustomerHeldReservation, policy => policy.RequireRole(BusinessRoles.Customer)
            .AddRequirements(new ResourceAccessRequirement(CustomerHeldReservation)));
    }
}

internal sealed record ResourceAccessRequirement(string Policy) : IAuthorizationRequirement;

internal sealed class ResourceAccessHandler : AuthorizationHandler<ResourceAccessRequirement>
{
    protected override Task HandleRequirementAsync(
        AuthorizationHandlerContext context, ResourceAccessRequirement requirement)
    {
        if (context.User.Identity?.IsAuthenticated != true ||
            !Guid.TryParse(context.User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId) || userId == Guid.Empty)
        {
            return Task.CompletedTask;
        }

        bool CanAccessDeal(Guid ownerId) => ownerId != Guid.Empty &&
            (context.User.IsInRole(BusinessRoles.Admin) ||
                (context.User.IsInRole(BusinessRoles.DealManager) && ownerId == userId));

        var allowed = (requirement.Policy, context.Resource) switch
        {
            (AccessPolicies.StaffDeal, DealResource deal) => CanAccessDeal(deal.CreatedByUserId),
            (AccessPolicies.StaffDeal, DealRelatedResource record) => CanAccessDeal(record.DealCreatedByUserId),
            (AccessPolicies.CustomerRecord, CustomerResource record) => record.CustomerId == userId,
            (AccessPolicies.CustomerRecord, ReservationResource reservation) => reservation.CustomerId == userId,
            (AccessPolicies.CustomerHeldReservation, ReservationResource { Status: ReservationStatus.Held } reservation)
                => reservation.CustomerId == userId,
            _ => false
        };
        if (allowed)
        {
            context.Succeed(requirement);
        }

        return Task.CompletedTask;
    }
}
