namespace DealDrop.Domain.Common;

internal static class DomainValidation
{
    internal const decimal MaxMoney = 9_999_999_999_999_999.99m;

    internal static Guid Id(Guid value, string paramName)
    {
        if (value == Guid.Empty)
        {
            throw new ArgumentException("An identifier must be non-empty.", paramName);
        }

        return value;
    }

    internal static string Text(string value, string paramName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value, paramName);
        return value;
    }

    internal static decimal Money(decimal value, string paramName)
    {
        if (value <= 0 || value > MaxMoney || decimal.Round(value, 2) != value)
        {
            throw new ArgumentOutOfRangeException(
                paramName, "An amount must be positive and fit in a decimal with 18 digits and scale 2.");
        }

        return value;
    }

    internal static string Currency(string value, string paramName)
    {
        if (value is not { Length: 3 } || value.Any(character => character is < 'A' or > 'Z'))
        {
            throw new ArgumentException("A currency code must contain three uppercase ASCII letters.", paramName);
        }

        return value;
    }

    internal static DateTimeOffset Utc(DateTimeOffset value) => value.ToUniversalTime();

    internal static DateTimeOffset EventTime(DateTimeOffset now, DateTimeOffset updatedAt, string paramName)
    {
        if (now < updatedAt)
        {
            throw new DomainRuleException($"The {paramName} timestamp must not precede the last update.");
        }

        return Utc(now);
    }

    internal static void Actor(ActorType actorType, Guid? actorUserId)
    {
        switch (actorType)
        {
            case ActorType.User when actorUserId is not null:
                Id(actorUserId.Value, nameof(actorUserId));
                break;
            case ActorType.System when actorUserId is null:
                break;
            case ActorType.User:
            case ActorType.System:
                throw new ArgumentException("A user action requires a user identifier and a system action requires none.", nameof(actorUserId));
            default:
                throw new ArgumentOutOfRangeException(nameof(actorType), "The actor type is invalid.");
        }
    }
}
