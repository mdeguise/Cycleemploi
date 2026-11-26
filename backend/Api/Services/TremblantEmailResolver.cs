using Microsoft.EntityFrameworkCore;
using TremblantLifecycle.Api.Data;

namespace TremblantLifecycle.Api.Services;

public interface ITremblantEmailResolver
{
    /// <summary>The employee's @tremblant.ca address, or null when they have none yet.</summary>
    Task<string?> ResolveAsync(string workdayEmployeeId, CancellationToken ct);
}

/// <summary>The only address allowed on a D365 request (D365 refuses external addresses — TDX 3166466 went out with a
/// personal Gmail because a new hire had no work address yet). Workday's Work_Email when it is @tremblant.ca, else the
/// mail of the employee's enabled account in enterprise.ad (created before Workday is refreshed). Workday's personal
/// "Email" is never used.</summary>
public class TremblantEmailResolver(WorkdayContext workday, IAdDirectoryService ad) : ITremblantEmailResolver
{
    public const string Domain = "@tremblant.ca";

    public const string MissingMessage =
        "Cet employé n'a pas encore d'adresse courriel @tremblant.ca (ni dans Workday, ni sur un compte AD actif). " +
        "D365 n'accepte pas d'adresse externe : le billet n'est pas envoyé à TDX. " +
        "Faites créer le compte et le courriel de l'employé, puis confirmez à nouveau.";

    public static bool IsTremblant(string? email) =>
        !string.IsNullOrWhiteSpace(email) && email.Trim().EndsWith(Domain, StringComparison.OrdinalIgnoreCase);

    public async Task<string?> ResolveAsync(string workdayEmployeeId, CancellationToken ct)
    {
        var workEmail = await workday.WorkdayDemographics.AsNoTracking()
            .Where(w => w.EmployeeId == workdayEmployeeId && w.PrimaryJob == true)
            .Select(w => w.WorkEmail)
            .FirstOrDefaultAsync(ct);
        if (IsTremblant(workEmail)) return workEmail!.Trim();

        var account = ad.FindSearchDomainAccount(workdayEmployeeId, null).Account;
        return account is { Enabled: true } && IsTremblant(account.Email) ? account.Email!.Trim() : null;
    }
}
