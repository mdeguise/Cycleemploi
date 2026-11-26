namespace TremblantLifecycle.Api.Services;

/// <summary>For security, IT only creates an AD account 48 hours before the first day of work. The first day is the one
/// the manager entered on the request (consigne de Marc, 2026-11-26) — not the Workday position date.</summary>
public static class AdAccountWindow
{
    private const int DaysBeforeArrival = 2;

    /// <summary>The first day on which the account may be created.</summary>
    public static DateOnly OpensOn(DateOnly arrival) => arrival.AddDays(-DaysBeforeArrival);
}
