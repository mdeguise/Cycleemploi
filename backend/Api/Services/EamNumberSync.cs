using Microsoft.EntityFrameworkCore;
using TremblantLifecycle.Api.Data;
using TremblantLifecycle.Api.Models.Entities;

namespace TremblantLifecycle.Api.Services;

public record EamNumberSyncResult(int Pending, int Found, int Errors, int Alerted, List<string> Details);

public interface IEamNumberSync
{
    /// <param name="dryRun">true = only report: nothing is saved and no e-mail is sent.</param>
    Task<EamNumberSyncResult> RunOnceAsync(bool dryRun, CancellationToken ct);
}

/// <summary>Puts the EAM task number (WREF…) on the badge/alarm line of a request. The webhook answers « accepted » long
/// before the task exists, so the flow writes the number in a private note of the RH - Général Freshdesk ticket (see
/// EamNoteParser) and this reads it back. A line waits with the « soumis via webhook » text until then. Still no number
/// after an hour = one e-mail (EamAlert:MailTo): the flow can report « succeeded » and have created nothing, which only a
/// check from here can see. It goes through SendGrid, so it does not depend on Power Automate or its account.</summary>
public class EamNumberSync(AppDbContext db, IFreshdeskService freshdesk, IEmailNotificationService email,
    IConfiguration config, ILogger<EamNumberSync> logger) : IEamNumberSync
{
    public const string PendingPrefix = "(soumis via webhook";

    /// <summary>The flow takes a few minutes; past a week the note will not come any more.</summary>
    private static readonly TimeSpan Window = TimeSpan.FromDays(7);

    private static readonly TimeSpan AlertAfter = TimeSpan.FromHours(1);

    /// <summary>When the notes cannot be read we do not know whether the number is there, so wait longer.</summary>
    private static readonly TimeSpan AlertAfterWhenUnreadable = TimeSpan.FromHours(6);

    /// <summary>The flow has written the note since 2026-12-23; older lines will never get one. EamAlert:From overrides
    /// it.</summary>
    private static readonly DateTime DefaultAlertFrom = new(2026, 12, 23, 15, 45, 0, DateTimeKind.Utc);

    /// <summary>Still starts with PendingPrefix, so a late note is picked up; also how a line is alerted only once.</summary>
    public const string AlertedText = PendingPrefix + ", aucun numéro EAM après 1 h — alerte envoyée)";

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
        var waiting = pending.ToDictionary(t => t.RequestTicketId);
        var freshdeskIds = new Dictionary<int, long>();   // request → RH - Général ticket
        var checkedRequests = new HashSet<int>();         // we know no number is there for these

        foreach (var byRequest in pending.GroupBy(t => t.RequestId))
        {
            var requestNumber = byRequest.First().Request.RequestNumber;
            try
            {
                var ticket = await db.RequestTickets.AsNoTracking().FirstOrDefaultAsync(t =>
                    t.RequestId == byRequest.Key && t.Kind == TicketKind.Freshdesk && t.Outcome == TicketOutcome.Created, ct);
                if (ticket is null || !long.TryParse(ticket.TicketNumber, out var freshdeskId))
                {
                    checkedRequests.Add(byRequest.Key);
                    continue;
                }
                freshdeskIds[byRequest.Key] = freshdeskId;

                // Freshdesk allows 100 ticket reads a minute, shared by everything using the same key.
                await Task.Delay(TimeSpan.FromSeconds(1), ct);
                var notes = await freshdesk.GetPrivateNotesAsync(freshdeskId, ct);
                foreach (var line in byRequest)
                {
                    if (line.RequestEmployee is not { } employee) continue;
                    var number = EamNoteParser.Find(notes, requestNumber, employee.NameSnapshot);
                    if (number is null) continue;

                    found++;
                    waiting.Remove(line.RequestTicketId);
                    details.Add($"{(dryRun ? "(simulation) " : "")}{requestNumber}: {employee.NameSnapshot} → {number}");
                    if (!dryRun) line.TicketNumber = number;
                }
                checkedRequests.Add(byRequest.Key);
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

        var now = DateTime.UtcNow;
        var alertFrom = config.GetValue<DateTimeOffset?>("EamAlert:From")?.UtcDateTime ?? DefaultAlertFrom;
        var overdue = waiting.Values
            .Where(t => t.TicketNumber != AlertedText && t.LastAttemptAt >= alertFrom
                        && now - t.LastAttemptAt >= (checkedRequests.Contains(t.RequestId) ? AlertAfter : AlertAfterWhenUnreadable))
            .OrderBy(t => t.LastAttemptAt)
            .ToList();
        var alerted = 0;
        if (overdue.Count > 0)
        {
            var lines = overdue.Select(t => Describe(t, freshdeskIds, checkedRequests)).ToList();
            if (dryRun)
            {
                details.AddRange(lines.Select(l => "(simulation, alerte) " + l));
            }
            else
            {
                try
                {
                    await SendAlertAsync(lines, ct);
                    foreach (var t in overdue) t.TicketNumber = AlertedText;
                    await db.SaveChangesAsync(ct);
                    alerted = overdue.Count;
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex)
                {
                    errors++;
                    logger.LogError(ex, "Could not send the EAM alert for {Count} line(s); it will be tried again", overdue.Count);
                }
            }
        }

        if (found > 0 || errors > 0 || alerted > 0)
            logger.LogInformation("EAM numbers: {Pending} waiting, {Found} found, {Alerted} alerted, {Errors} errors", pending.Count, found, alerted, errors);
        return new EamNumberSyncResult(pending.Count, found, errors, alerted, details);
    }

    private static string Describe(RequestTicket line, Dictionary<int, long> freshdeskIds, HashSet<int> checkedRequests)
    {
        var sentAt = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(line.LastAttemptAt, DateTimeKind.Utc), TimeZoneInfo.Local);
        var freshdeskNote = !freshdeskIds.TryGetValue(line.RequestId, out var id)
            ? (checkedRequests.Contains(line.RequestId)
                ? "aucun billet Freshdesk : le numéro ne peut pas revenir"
                : "billet Freshdesk non vérifié")
            : checkedRequests.Contains(line.RequestId)
                ? $"billet Freshdesk #{id}"
                : $"billet Freshdesk #{id} illisible pour le moment";
        return $"{line.Request.RequestNumber} — {line.RequestEmployee?.NameSnapshot} — envoyée au flux le {sentAt:yyyy-MM-dd HH:mm} — {freshdeskNote}";
    }

    private Task SendAlertAsync(List<string> lines, CancellationToken ct)
    {
        var subject = lines.Count == 1
            ? "[Cycle Emploi] Aucun numéro de tâche EAM — " + lines[0].Split(" — ")[0]
            : $"[Cycle Emploi] Aucun numéro de tâche EAM — {lines.Count} lignes";
        var body =
            "Un badge ou un code d'alarme a été demandé, mais le flux « CYCLE EMPLOI WEBHOOK » n'a renvoyé aucun numéro WREF.\n\n" +
            string.Join("\n", lines.Select(l => "• " + l)) + "\n\n" +
            "À vérifier :\n" +
            "1. Dans D365 (Enterprise Asset Management), la tâche existe-t-elle?\n" +
            "2. Dans Power Automate, l'historique d'exécution du flux (une exécution « réussie » peut n'avoir rien créé).\n\n" +
            "Chaque ligne n'est signalée qu'une fois. Détail : http://vm-trm-live:8090, section Demandes.";
        var to = config["EamAlert:MailTo"];
        return string.IsNullOrWhiteSpace(to)
            ? email.SendAsync(subject, body, ct)
            : email.SendAsync(subject, body, [to], ct);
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
