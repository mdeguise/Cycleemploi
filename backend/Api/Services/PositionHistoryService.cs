using Microsoft.EntityFrameworkCore;
using TremblantLifecycle.Api.Data;

namespace TremblantLifecycle.Api.Services;

/// <summary>One position an employee has held. <paramref name="Source"/> is 'Workday', 'eEmpACT' or 'Both'.</summary>
public record PositionHistoryItem(string Poste, string? CodeEmploi, string? Departement, string Source, DateOnly? FirstDate, DateOnly? LastDate);

public interface IPositionHistoryService
{
    /// <summary>Every distinct position (by title) the employee has held, most recent first.</summary>
    Task<IReadOnlyList<PositionHistoryItem>> GetAsync(string workdayEmployeeId, CancellationToken ct);
}

/// <summary>The employee's job history, the same list WebShowMe shows under « Historique des emplois »: the
/// WebShowMe.dbo.JobHistory table (Workday + the former eEmpACT system, one row per distinct title) plus whatever
/// Workday itself holds today. JobHistory is a one-time load limited to employees who were active when it was
/// built, so a person it does not know still gets their current Workday position(s) rather than an empty list.
/// Read-only; the app pool's machine account already has SELECT on JobHistory.</summary>
public class PositionHistoryService(WorkdayContext workday) : IPositionHistoryService
{
    private sealed class JobHistoryRow
    {
        public string? Source { get; set; }
        public string? JobCode { get; set; }
        public string? JobTitle { get; set; }
        public DateOnly? FirstDate { get; set; }
        public DateOnly? LastDate { get; set; }
    }

    public async Task<IReadOnlyList<PositionHistoryItem>> GetAsync(string workdayEmployeeId, CancellationToken ct)
    {
        var items = new Dictionary<string, PositionHistoryItem>(StringComparer.OrdinalIgnoreCase);

        var rows = await workday.Database.SqlQuery<JobHistoryRow>(
            $"SELECT Source, JobCode, JobTitle, FirstDate, LastDate FROM WebShowMe.dbo.JobHistory WHERE Employee_ID = {workdayEmployeeId}")
            .ToListAsync(ct);
        foreach (var r in rows)
        {
            var title = r.JobTitle?.Trim();
            if (string.IsNullOrEmpty(title)) continue;
            items[title] = new PositionHistoryItem(title, r.JobCode, null, r.Source ?? "Workday", r.FirstDate, r.LastDate);
        }

        // Everything Workday holds for the person today (all their jobs, not only the primary one).
        var current = await workday.WorkdayDemographics.AsNoTracking()
            .Where(w => w.EmployeeId == workdayEmployeeId && w.PositionTitle != null && w.PositionTitle != "")
            .Select(w => new { w.PositionTitle, w.JobCode, w.JobFamilyGroup })
            .ToListAsync(ct);
        foreach (var w in current)
        {
            var title = w.PositionTitle!.Trim();
            if (!items.ContainsKey(title)) items[title] = new PositionHistoryItem(title, w.JobCode, w.JobFamilyGroup, "Workday", null, null);
        }

        // Department of each title: the one Workday uses most for that position.
        var titles = items.Keys.ToList();
        var departments = await workday.WorkdayDemographics.AsNoTracking()
            .Where(w => w.PositionTitle != null && titles.Contains(w.PositionTitle) && w.JobFamilyGroup != null)
            .Select(w => new { w.PositionTitle, w.JobFamilyGroup })
            .ToListAsync(ct);
        var deptByTitle = departments
            .GroupBy(d => d.PositionTitle!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.GroupBy(x => x.JobFamilyGroup).OrderByDescending(x => x.Count()).First().Key, StringComparer.OrdinalIgnoreCase);

        return items.Values
            .Select(i => i with { Departement = i.Departement ?? deptByTitle.GetValueOrDefault(i.Poste) })
            .OrderByDescending(i => i.LastDate ?? DateOnly.MaxValue) // Workday-only entries (no dates) = current, so first
            .ThenBy(i => i.Poste, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }
}
