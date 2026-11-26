using Microsoft.EntityFrameworkCore;
using TremblantLifecycle.Api.Data;

namespace TremblantLifecycle.Api.Services;

public interface ITremblantEmailResolver
{
    /// <summary>The employee's @tremblant.ca address, or null when they have none yet.</summary>
    Task<string?> ResolveAsync(string workdayEmployeeId, CancellationToken ct);

    /// <summary>The @tremblant.ca address of an ENABLED account in enterprise.ad, or null when there is none yet (or the
    /// directory cannot be queried). This is what a D365 ticket needs before it can go to FinApp.</summary>
    Task<string?> ResolveActiveAccountAsync(string workdayEmployeeId, CancellationToken ct);
}

/// <summary>The only address allowed on a D365 request (D365 refuses external addresses — TDX 3166466 went out with a
/// personal Gmail because a new hire had no work address yet). Workday's Work_Email when it is @tremblant.ca, else the
/// mail of the employee's enabled account in enterprise.ad (created before Workday is refreshed). Workday's personal
/// "Email" is never used.</summary>
public class TremblantEmailResolver(WorkdayContext workday, IAdDirectoryService ad) : ITremblantEmailResolver
{
    public const string Domain = "@tremblant.ca";

    public static bool IsTremblant(string? email) =>
        !string.IsNullOrWhiteSpace(email) && email.Trim().EndsWith(Domain, StringComparison.OrdinalIgnoreCase);

    public async Task<string?> ResolveAsync(string workdayEmployeeId, CancellationToken ct)
    {
        var workEmail = await workday.WorkdayDemographics.AsNoTracking()
            .Where(w => w.EmployeeId == workdayEmployeeId && w.PrimaryJob == true)
            .Select(w => w.WorkEmail)
            .FirstOrDefaultAsync(ct);
        if (IsTremblant(workEmail)) return workEmail!.Trim();

        return await ResolveActiveAccountAsync(workdayEmployeeId, ct);
    }

    public async Task<string?> ResolveActiveAccountAsync(string workdayEmployeeId, CancellationToken ct)
    {
        var workEmail = await workday.WorkdayDemographics.AsNoTracking()
            .Where(w => w.EmployeeId == workdayEmployeeId && w.PrimaryJob == true)
            .Select(w => w.WorkEmail)
            .FirstOrDefaultAsync(ct);
        // By employeeID, then by the work address for accounts that do not carry the employee number yet.
        var account = ad.FindSearchDomainAccount(workdayEmployeeId, IsTremblant(workEmail) ? workEmail : null).Account;
        return account is { Enabled: true } && IsTremblant(account.Email) ? account.Email!.Trim() : null;
    }
}
