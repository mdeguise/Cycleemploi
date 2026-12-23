using Microsoft.EntityFrameworkCore;
using TremblantLifecycle.Api.Data;
using TremblantLifecycle.Api.Models.Entities;

namespace TremblantLifecycle.Api.Services;

public record EamNumberSyncResult(int Pending, int Found, int Errors, List<string> Details);

public interface IEamNumberSync
{
    /// <param name="dryRun">true = only report the numbers found, nothing is saved.</param>
    Task<EamNumberSyncResult> RunOnceAsync(bool dryRun, CancellationToken ct);
}

/// <summary>Puts the EAM task number (WREF…) on the badge/alarm line of a request. The webhook answers « accepted » long
/// before the task exists, so the flow writes the number in a private note of the RH - Général Freshdesk ticket (see
/// EamNoteParser) and this reads it back. A line waits with the « soumis via webhook » text until then.</summary>
public class EamNumberSync(AppDbContext db, IFreshdeskService freshdesk, ILogger<EamNumberSync> logger) : IEamNumberSync
{
    public const string PendingPrefix = "(soumis via webhook";

    /// <summary>The flow takes a few minutes; past a week the note will not come any more.</summary>
    private static readonly TimeSpan Window = TimeSpan.FromDays(7);

    public async Task<EamNumberSyncResult> RunOnceAsync(bool dryRun, CancellationToken ct)
    {
        var since = DateTime.UtcNow - Window;
        var pending = await db.RequestTickets
            .Include(t => t.Request)
            .Include(t => t.RequestEmployee)
            .Where(t => t.Kind == TicketKind.D365Badge && t.Outcome == TicketOutcome.Created
                        && t.TicketNumber != null && t.TicketNumber.StartsWith(PendingPrefix)
                        && t.LastAttemptAt >= since)
            .ToListAsync(ct);

        int found = 0, errors = 0;
        var details = new List<string>();

        foreach (var byRequest in pending.GroupBy(t => t.RequestId))
        {
            var requestNumber = byRequest.First().Request.RequestNumber;
            try
            {
                var ticket = await db.RequestTickets.AsNoTracking().FirstOrDefaultAsync(t =>
                    t.RequestId == byRequest.Key && t.Kind == TicketKind.Freshdesk && t.Outcome == TicketOutcome.Created, ct);
                if (ticket is null || !long.TryParse(ticket.TicketNumber, out var freshdeskId)) continue;

                // Freshdesk allows 100 ticket reads a minute, shared by everything using the same key.
                await Task.Delay(TimeSpan.FromSeconds(1), ct);
                var notes = await freshdesk.GetPrivateNotesAsync(freshdeskId, ct);
                foreach (var line in byRequest)
                {
                    if (line.RequestEmployee is not { } employee) continue;
                    var number = EamNoteParser.Find(notes, requestNumber, employee.NameSnapshot);
                    if (number is null) continue;

                    found++;
                    details.Add($"{(dryRun ? "(simulation) " : "")}{requestNumber}: {employee.NameSnapshot} → {number}");
                    if (!dryRun) line.TicketNumber = number;
                }
                if (!dryRun) await db.SaveChangesAsync(ct);
            }
            catch (OperationCanceledException) { throw; }
            catch (FreshdeskTicketException ex) when (ex.Message.Contains(" 429 "))
            {
                errors++;
                logger.LogWarning("Freshdesk rate limit reached while reading EAM numbers; the rest waits for the next cycle");
                break;
            }
            catch (Exception ex)
            {
                errors++;
                logger.LogWarning(ex, "Could not read the EAM number for request {RequestNumber}", requestNumber);
            }
        }

        if (found > 0 || errors > 0)
            logger.LogInformation("EAM numbers: {Pending} waiting, {Found} found, {Errors} errors", pending.Count, found, errors);
        return new EamNumberSyncResult(pending.Count, found, errors, details);
    }
}

/// <summary>Looks for the numbers every five minutes: one small query, and one Freshdesk call per request still
/// waiting.</summary>
public class EamNumberSyncService(IServiceScopeFactory scopes, ILogger<EamNumberSyncService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try { await Task.Delay(TimeSpan.FromMinutes(5), stoppingToken); } catch (OperationCanceledException) { return; }
            try
            {
                using var scope = scopes.CreateScope();
                await scope.ServiceProvider.GetRequiredService<IEamNumberSync>().RunOnceAsync(dryRun: false, stoppingToken);
            }
            catch (OperationCanceledException) { return; }
            catch (Exception ex) { logger.LogError(ex, "EAM number cycle failed"); }
        }
    }
}
