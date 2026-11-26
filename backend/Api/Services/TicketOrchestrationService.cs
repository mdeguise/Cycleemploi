using System.Net;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using TremblantLifecycle.Api.Controllers;
using TremblantLifecycle.Api.Data;
using TremblantLifecycle.Api.Models.Dtos;
using TremblantLifecycle.Api.Models.Entities;

namespace TremblantLifecycle.Api.Services;

/// <summary>The outcome of retrying one ticket.</summary>
public record TicketRetryResult(bool Succeeded, string? TicketNumber, string? Error, string? Notice = null);

public interface ITicketOrchestrationService
{
    /// <summary>Fires every downstream integration for a freshly submitted request. Best-effort by
    /// design: the submission is already committed by the time this runs and must never be failed
    /// by a downstream system being unavailable. d365Detail carries the wizard's own "D365 et
    /// Dynaway" step fields when "Accès D365" was selected — see RequestsController.Create.</summary>
    Task RunAllAsync(Request request, AdUserInfo requester, D365WizardDetailDto? d365Detail, CancellationToken ct);

    /// <summary>Re-runs the ONE integration a RequestTicket row represents. Used by the
    /// Administration screen's Réessayer button.</summary>
    Task<TicketRetryResult> RetryAsync(Request request, RequestTicket ticket, CancellationToken ct);

    /// <summary>Re-sends the AVISARRETDETRAVAIL notice (subject marked RENVOI) for an offboarding
    /// request whose RH Général ticket exists. False if there is no such ticket or the send failed.</summary>
    Task<bool> ResendAvisArretDeTravailAsync(Request request, CancellationToken ct);

    /// <summary>Builds and sends the real TDX "D365 - Access" ticket from a completed approval's
    /// saved fields — called by D365AccessApprovalsController.Complete right after an approver
    /// submits the form.</summary>
    Task<TicketRetryResult> CreateD365AccessTicketAsync(Request request, D365AccessApproval approval, CancellationToken ct);

    /// <summary>Emails the D365Approvers holding <paramref name="role"/> (or IT, if none are
    /// configured) that a fully-filled-out ad-hoc D365 access request is ready for their review —
    /// called by D365AccessApprovalsController.SubmitAdHoc right after it creates the Pending
    /// approval. role is D365ApprovalRoles.Dynaway or .Stage1 depending on the request's own
    /// Dynaway checkbox — SubmitAdHoc never reaches Stage2 directly.</summary>
    Task NotifyD365ApproversOfAdHocRequestAsync(Request request, D365AccessApproval approval, string role, CancellationToken ct);

    /// <summary>Emails the D365ApprovalRoles.Stage2 approvers once Stage1 has completed the form —
    /// called by D365AccessApprovalsController.Complete right after it advances a non-Dynaway
    /// approval to Stage1Approved. No TDX call happens here; ConfirmStage2 is the actual gate.</summary>
    Task NotifyD365Stage2ApproversAsync(Request request, D365AccessApproval approval, CancellationToken ct);

    /// <summary>Tells the original requester why a Stage1 or Stage2 approver declined their D365
    /// request — called by D365AccessApprovalsController.Reject right after it marks the approval
    /// Rejected.</summary>
    Task NotifyRequesterOfD365RejectionAsync(Request request, D365AccessApproval approval, CancellationToken ct);

    /// <summary>Best-effort — catches its own failures, same contract as the Try* methods in
    /// RunAllAsync. Called by RequestsController right after "Documents justificatifs" files are
    /// uploaded (a follow-up request after the main submission, since files are never part of the
    /// atomic create-and-submit call): attaches them to the already-created RH-Général Freshdesk
    /// ticket if one exists, and emails a copy to the requester referencing the request number.</summary>
    Task NotifyAttachmentsUploadedAsync(Request request, IReadOnlyList<Attachment> attachments, CancellationToken ct);
}

/// <summary>All the downstream ticket-system integrations, extracted out of RequestsController so
/// the SAME code runs on submit and on retry — a second copy for retry would drift, and drift here
/// means tickets whose contents differ depending on how they were created.
///
/// The requester is passed IN rather than read from the HTTP caller. At submit time the caller is
/// the requester; on a retry the caller is an administrator, and re-deriving it there would raise
/// the ticket under the wrong person — in Freshdesk the requester drives the whole reply thread.
/// See Request.RequesterEmail.</summary>
public class TicketOrchestrationService : ITicketOrchestrationService
{
    private readonly AppDbContext _db;
    private readonly WorkdayContext _workday;
    private readonly IAdDirectoryService _ad;
    private readonly ITremblantEmailResolver _tremblantEmails;
    private readonly IFreshdeskService _freshdesk;
    private readonly FreshdeskOptions _freshdeskOptions;
    private readonly IDynamicsEamService _dynamics;
    private readonly ITdxService _tdx;
    private readonly TdxOptions _tdxOptions;
    private readonly IEmailNotificationService _email;
    private readonly IRequestTicketService _tickets;
    private readonly ID365ApproverService _d365Approvers;
    private readonly AppOptions _appOptions;
    private readonly OffboardingNotificationOptions _offboardingNotificationOptions;
    private readonly IHebergementLookup _hebergements;
    private readonly ILogger<TicketOrchestrationService> _logger;

    /// <summary>Systèmes junction rows store the catalog's display text directly — these must match
    /// src/data/catalogs.ts's ACCES_BADGE, BESOIN_CODE_ALARME and ACCES_D365 exactly.</summary>
    private const string AccesBadgeSystemeValue = "Badge d'accès aux édifices";
    private const string BesoinCodeAlarmeSystemeValue = "Besoin de code d'alarme";
    private const string AccesD365SystemeValue = "Accès D365";

    /// <summary>Applications junction rows store the catalog's display text directly — must match
    /// src/data/catalogs.ts's DYNAWAY exactly. Selecting Dynaway auto-checks "Accès D365" on the
    /// frontend (see Step3Access.tsx), so the D365 access approval it creates below is pre-commented
    /// with why — the approver has no other way to know it came from Dynaway, not a manual request.</summary>
    private const string DynawayApplicationValue = "Dynaway";

    private const string AccesAdCourrielSystemeValue = "Compte Active Directory / courriel";
    private const string AccesVpnSystemeValue = "Accès VPN";
    private const string Microsoft365ApplicationValue = "Microsoft 365";
    private const string TeamsApplicationValue = "Teams";
    private const string ConfigurationEvoliaSystemeValue = "Configuration dans Evolia";
    private const string StationnementRequisSystemeValue = "Stationnement requis"; // must match STATIONNEMENT_REQUIS in src/data/catalogs.ts
    private const string OrdinateurPortableEquipementValue = "Ordinateur portable";
    private const string OrdinateurBureauEquipementValue = "Ordinateur de bureau";

    /// <summary>Internal (not private) so D365AccessApprovalsController.SubmitAdHoc can prepend the
    /// same wording when its own "Besoin de gestion des actifs (Asset Management) avec Dynaway"
    /// checkbox is ticked — same reasoning as the onboarding wizard's Dynaway checkbox, just a
    /// second, independent trigger for the same fixed comment.</summary>
    internal const string DynawayCommentDefault = "Pour Dynaway Mobile Access";

    public TicketOrchestrationService(
        AppDbContext db,
        WorkdayContext workday,
        IAdDirectoryService ad,
        ITremblantEmailResolver tremblantEmails,
        IFreshdeskService freshdesk,
        IOptions<FreshdeskOptions> freshdeskOptions,
        IDynamicsEamService dynamics,
        ITdxService tdx,
        IOptions<TdxOptions> tdxOptions,
        IEmailNotificationService email,
        IRequestTicketService tickets,
        ID365ApproverService d365Approvers,
        IOptions<AppOptions> appOptions,
        IOptions<OffboardingNotificationOptions> offboardingNotificationOptions,
        IHebergementLookup hebergements,
        ILogger<TicketOrchestrationService> logger)
    {
        _db = db;
        _hebergements = hebergements;
        _workday = workday;
        _ad = ad;
        _tremblantEmails = tremblantEmails;
        _freshdesk = freshdesk;
        _freshdeskOptions = freshdeskOptions.Value;
        _dynamics = dynamics;
        _tdx = tdx;
        _tdxOptions = tdxOptions.Value;
        _email = email;
        _tickets = tickets;
        _d365Approvers = d365Approvers;
        _appOptions = appOptions.Value;
        _offboardingNotificationOptions = offboardingNotificationOptions.Value;
        _logger = logger;
    }

    public async Task RunAllAsync(Request request, AdUserInfo requester, D365WizardDetailDto? d365Detail, CancellationToken ct)
    {
        // Freshdesk runs first so its ticket id (when it succeeded) can be included in the D365
        // webhook payload for cross-referencing.
        var freshdeskTicketId = await TryCreateFreshdeskTicketAsync(request, requester, ct);
        await TryCreateD365BadgeTicketAsync(request, freshdeskTicketId, ct);
        await TryCreateTdxTicketAsync(request, requester, ct);
        await TryCreateD365AccessApprovalRequestAsync(request, d365Detail, ct);
        await TrySendRequesterConfirmationEmailAsync(request, ct);
    }

    private record ConfirmationField(string Label, string Value, string? Url = null);
    private record ConfirmationSection(string Title, List<ConfirmationField> Fields);

    /// <summary>Confirms to the person who submitted the request that it went through, with every
    /// field they entered plus the real ticket number each downstream system returned — unlike
    /// every other email in this file, the recipient here is the requester themselves, not IT or a
    /// D365 approver. Sent last in RunAllAsync, after every TryCreate*TicketAsync call, so the
    /// RequestTicket rows queried below already reflect this submission's real outcomes. Best-effort
    /// like the ticket integrations: a failure here must never surface to the requester as a failed
    /// submission, since the request itself is already committed by the time this runs.
    /// Deliberately excludes the confidential RH comment (OnboardingConfidentialComment/
    /// ConfidentialComment) — that field is kept out of the general request shape everywhere else in
    /// this codebase for the same reason.</summary>
    private async Task TrySendRequesterConfirmationEmailAsync(Request request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.RequesterEmail)) return;
        if (request.RequestType == RequestType.D365AccessOnly) return;

        try
        {
            var tickets = await BuildTicketSummaryAsync(request, ct);
            var sections = BuildConfirmationSections(request);

            var subject = $"[Cycle Emploi] Confirmation de soumission — demande #{request.RequestNumber}";
            var plainText = RenderPlainText(request, tickets, sections);
            var html = RenderHtml(request, tickets, sections);
            var cc = (request.NotificationCc ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            await _email.SendAsync(subject, plainText, html, [request.RequesterEmail], cc, ct);
        }
        catch (Exception emailEx)
        {
            _logger.LogError(emailEx, "Failed to send the requester confirmation email for request {RequestNumber}", request.RequestNumber);
        }
    }

    /// <summary>Copies the RH Général Freshdesk ticket just created for a termination/layoff request
    /// to the fixed AVISARRETDETRAVAIL@tremblant.ca mailbox — same request content as the ticket
    /// (via the shared BuildConfirmationSections/RenderPlainText/RenderHtml helpers), plus that
    /// ticket's own number so the recipient can cross-reference it. Called right after the RH
    /// Général ticket succeeds in TryCreateFreshdeskTicketAsync — best-effort like every other email
    /// in this file.</summary>
    private async Task<bool> TrySendAvisArretDeTravailEmailAsync(Request request, long freshdeskTicketId, CancellationToken ct, bool resend = false)
    {
        try
        {
            var sections = BuildConfirmationSections(request);
            var ticketField = new ConfirmationField(
                "Billet Freshdesk (RH Général)",
                $"#{freshdeskTicketId}",
                TicketUrl(TicketKind.Freshdesk, freshdeskTicketId.ToString()));

            var subject = $"[Cycle Emploi] {(resend ? "RENVOI — " : "")}Avis de terminaison ou mise à pied — demande #{request.RequestNumber}";
            var plainText = RenderPlainText(request, [ticketField], sections);
            var html = RenderHtml(request, [ticketField], sections);
            var recipients = new List<string> { _offboardingNotificationOptions.AvisArretDeTravailAddress };
            recipients.AddRange(_offboardingNotificationOptions.AdditionalAddresses.Where(a => !string.IsNullOrWhiteSpace(a)));
            await _email.SendAsync(subject, plainText, html, recipients.Distinct(StringComparer.OrdinalIgnoreCase).ToList(), ct);
            return true;
        }
        catch (Exception emailEx)
        {
            _logger.LogError(emailEx, "Failed to send the AVISARRETDETRAVAIL@tremblant.ca notice for request {RequestNumber}", request.RequestNumber);
            return false;
        }
    }

    public async Task<bool> ResendAvisArretDeTravailAsync(Request request, CancellationToken ct)
    {
        var main = await _db.RequestTickets.AsNoTracking()
            .FirstOrDefaultAsync(t => t.RequestId == request.RequestId && t.Kind == TicketKind.Freshdesk && t.Outcome == TicketOutcome.Created, ct);
        if (main is null || !long.TryParse(main.TicketNumber, out var ticketId)) return false;
        return await TrySendAvisArretDeTravailEmailAsync(request, ticketId, ct, resend: true);
    }

    /// <summary>One row per RequestTicket already recorded for this request (Created shows the real
    /// ticket number; Failed says so, pointing at Administration), plus a row for a still-Pending
    /// D365 access approval — that one has no ticket yet, only once an approver completes the form
    /// (see D365AccessApprovalsController.Complete).</summary>
    private async Task<List<ConfirmationField>> BuildTicketSummaryAsync(Request request, CancellationToken ct)
    {
        var tickets = await _db.RequestTickets.AsNoTracking()
            .Where(t => t.RequestId == request.RequestId)
            .ToListAsync(ct);

        var rows = tickets
            .Select(t => new ConfirmationField(
                TicketKindLabels.For(t.Kind),
                t.Outcome == TicketOutcome.Created ? $"#{t.TicketNumber}" : "Échec — voir Administration > Demandes",
                t.Outcome == TicketOutcome.Created ? TicketUrl(t.Kind, t.TicketNumber) : null))
            .ToList();

        var d365Access = await _db.D365AccessApprovals.AsNoTracking()
            .FirstOrDefaultAsync(a => a.RequestId == request.RequestId, ct);
        if (d365Access is { Status: D365ApprovalStatus.Pending })
        {
            rows.Add(new ConfirmationField("Accès D365", "En attente d'approbation — aucun billet TDX tant que le formulaire n'est pas complété"));
        }

        return rows;
    }

    private static List<ConfirmationSection> BuildConfirmationSections(Request request)
    {
        var isOffboarding = request.RequestType == RequestType.Offboarding;
        var sections = new List<ConfirmationSection>();

        var multipleEmployees = request.Employees.Count > 1;
        var i = 0;
        foreach (var employee in request.Employees)
        {
            i++;
            var fields = new List<ConfirmationField> { new("Nom", employee.NameSnapshot) };
            AddIfPresent(fields, "Poste", employee.PositionSnapshot);
            AddIfPresent(fields, "Département", employee.DepartementSnapshot);
            AddIfPresent(fields, "Gestionnaire", employee.GestionnaireSnapshot);
            AddIfPresent(fields, "Type d'emploi", employee.TypeEmploiSnapshot);
            sections.Add(new ConfirmationSection(multipleEmployees ? $"Employé {i}" : "Employé", fields));
        }

        if (isOffboarding)
        {
            var d = request.OffboardingDetail;
            var details = new List<ConfirmationField>();
            AddIfPresent(details, "Dernière journée", d?.DerniereJournee?.ToString("yyyy-MM-dd"));
            AddIfPresent(details, "Indemnité de vacances", d?.IndemniteVacances);
            AddIfPresent(details, "Raison de l'arrêt", d?.RaisonArret);
            AddIfPresent(details, "Détails sur la raison", d?.DetailsRaison);
            AddIfPresent(details, "Réembaucheriez-vous", d?.Reembaucheriez);
            AddIfPresent(details, "Motif de non-admissibilité", d?.MotifNonAdmissibilite);
            AddIfPresent(details, "Date de retour connue", d?.DateRetourConnue);
            AddIfPresent(details, "Date de retour au travail", d?.DateRetourTravail?.ToString("yyyy-MM-dd"));
            AddIfPresent(details, "Préavis reçu", d?.PreavisRecu);
            sections.Add(new ConfirmationSection("Détails", details));

            var comments = new List<ConfirmationField>();
            AddIfPresent(comments, "Technologies de l'information", d?.CommentairesIT);
            AddIfPresent(comments, "Stationnement", d?.CommentairesStationnement);
            AddIfPresent(comments, "Carte ou puce d'accès", d?.CommentairesPuceAcces);
            AddIfPresent(comments, "Uniformes et matériel à fournir", d?.CommentairesRedingote);
            if (comments.Count > 0) sections.Add(new ConfirmationSection("Commentaires", comments));
        }
        else
        {
            var d = request.OnboardingDetail;
            var details = new List<ConfirmationField>();
            AddIfPresent(details, "Date d'entrée prévue", d?.DateEntreePrevue?.ToString("yyyy-MM-dd"));
            AddIfPresent(details, "Règle de paye", d?.RegleDePaye);
            AddIfPresent(details, "Commentaire règle de paye", d?.RegleDePayeCommentaire);
            sections.Add(new ConfirmationSection("Détails", details));

            var a = request.AccessDetail;
            var access = new List<ConfirmationField>();
            AddIfPresent(access, "Systèmes", JoinOrNull(a?.Systemes.Select(s => s.Value)));
            AddIfPresent(access, "Zones ou édifices requis (badge)", a?.BadgeZones);
            AddIfPresent(access, "Système POS et hébergement", JoinOrNull(a?.PosHebergement.Select(p => p.Value)));
            AddIfPresent(access, "Stationnement requis", a?.Stationnement);
            AddIfPresent(access, "Justification", a?.Justification);
            AddIfPresent(access, "Précisions - code d'alarme", a?.CodeAlarmeDetails);
            if (access.Count > 0) sections.Add(new ConfirmationSection("Accès et comptes", access));

            var eq = request.EquipmentDetail;
            var equipment = new List<ConfirmationField>();
            AddIfPresent(equipment, "Équipement", JoinOrNull(eq?.Equipements.Select(x => x.Value)));
            AddIfPresent(equipment, "Notes", eq?.Notes);
            if (equipment.Count > 0) sections.Add(new ConfirmationSection("Équipement", equipment));

            var app = request.ApplicationsDetail;
            var applications = new List<ConfirmationField>();
            AddIfPresent(applications, "Applications", JoinOrNull(app?.Applications.Select(x => x.Value)));
            AddIfPresent(applications, "Autre logiciel requis", app?.AutreLogiciel);
            if (applications.Count > 0) sections.Add(new ConfirmationSection("Applications", applications));

            var comments = new List<ConfirmationField>();
            AddIfPresent(comments, "Technologies de l'information", d?.CommentairesIT);
            AddIfPresent(comments, "Stationnement", d?.CommentairesStationnement);
            AddIfPresent(comments, "Carte ou puce d'accès", d?.CommentairesPuceAcces);
            AddIfPresent(comments, "Uniformes et matériel à fournir", d?.CommentairesRedingote);
            if (comments.Count > 0) sections.Add(new ConfirmationSection("Commentaires", comments));
        }

        return sections;
    }

    private static string RenderPlainText(Request request, List<ConfirmationField> tickets, List<ConfirmationSection> sections)
    {
        var lines = new List<string>
        {
            $"Votre demande #{request.RequestNumber} ({request.RequestType.ToFrenchLabel()}) a bien été soumise.",
            $"Demandé par : {request.CreatedByDisplayName}",
            ""
        };

        if (tickets.Count > 0)
        {
            lines.Add("== Billets créés ==");
            foreach (var t in tickets) lines.Add(t.Url is null ? $"{t.Label} : {t.Value}" : $"{t.Label} : {t.Value} — {t.Url}");
            lines.Add("");
        }

        foreach (var section in sections)
        {
            lines.Add($"== {section.Title} ==");
            foreach (var f in section.Fields) lines.Add($"{f.Label} : {f.Value}");
            lines.Add("");
        }

        return string.Join("\n", lines).TrimEnd('\n');
    }

    private const string BrandRed = "#9c1c2e";

    private static string RenderHtml(Request request, List<ConfirmationField> tickets, List<ConfirmationSection> sections)
    {
        string Enc(string s) => WebUtility.HtmlEncode(s);

        string RenderFieldRows(IEnumerable<ConfirmationField> fields, bool highlightValue = false)
        {
            var sb = new StringBuilder();
            var alt = false;
            foreach (var f in fields)
            {
                var bg = alt ? "#f7f4f2" : "#ffffff";
                var valueStyle = highlightValue ? $"font-weight:600;color:{BrandRed};" : "color:#2b2b2b;";
                var valueHtml = f.Url is null
                    ? Enc(f.Value)
                    : $"<a href=\"{Enc(f.Url)}\" style=\"{valueStyle}text-decoration:underline;\">{Enc(f.Value)}</a>";
                sb.Append($"<tr style=\"background:{bg};\">")
                  .Append($"<td style=\"padding:8px 12px;color:#6b6b6b;font-size:13px;white-space:nowrap;vertical-align:top;\">{Enc(f.Label)}</td>")
                  .Append($"<td style=\"padding:8px 12px;font-size:13px;{valueStyle}\">{valueHtml}</td>")
                  .Append("</tr>");
                alt = !alt;
            }
            return sb.ToString();
        }

        string RenderSectionTable(string title, IEnumerable<ConfirmationField> fields, bool highlightValue = false) =>
            $"""
             <h3 style="margin:24px 0 8px;font-size:14px;color:{BrandRed};border-bottom:2px solid {BrandRed};padding-bottom:6px;">{Enc(title)}</h3>
             <table style="width:100%;border-collapse:collapse;border:1px solid #e5dfdc;">{RenderFieldRows(fields, highlightValue)}</table>
             """;

        var html = new StringBuilder();
        html.Append($"""
            <div style="font-family:Arial,Helvetica,sans-serif;max-width:640px;margin:0 auto;background:#ffffff;">
              <div style="background:{BrandRed};color:#ffffff;padding:18px 24px;border-radius:6px 6px 0 0;">
                <div style="font-size:12px;letter-spacing:1px;opacity:0.85;">TREMBLANT — CYCLE EMPLOI</div>
                <div style="font-size:18px;font-weight:700;margin-top:4px;">Confirmation de soumission</div>
              </div>
              <div style="border:1px solid #e5dfdc;border-top:none;border-radius:0 0 6px 6px;padding:20px 24px 28px;">
                <p style="font-size:14px;margin:0 0 4px;">
                  Votre demande <strong>#{Enc(request.RequestNumber)}</strong> ({Enc(request.RequestType.ToFrenchLabel())}) a bien été soumise.
                </p>
                <p style="font-size:13px;color:#6b6b6b;margin:0;">Demandé par : {Enc(request.CreatedByDisplayName)}</p>
            """);

        if (tickets.Count > 0)
        {
            html.Append(RenderSectionTable("Billets créés", tickets, highlightValue: true));
        }

        foreach (var section in sections)
        {
            html.Append(RenderSectionTable(section.Title, section.Fields));
        }

        html.Append("</div></div>");
        return html.ToString();
    }

    private static void AddIfPresent(List<ConfirmationField> fields, string label, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value)) fields.Add(new ConfirmationField(label, value));
    }

    /// <summary>Direct link to the real ticket, for the confirmation email — Freshdesk's own
    /// customer/requester-facing portal path (the requester is a Freshdesk contact, not necessarily
    /// an agent — see CreateTicketAsync's `email = requesterEmail`), and TDX's agent-facing
    /// TDNext ticket-detail path (same host/AppId pattern already used by D365ApprovalsListPage.tsx's
    /// admin screen — both Tdx and D365Access tickets live under the same TDX AppId, just different
    /// FormIDs). D365Badge has no real ticket id (it's a Power Automate job code), so no link.</summary>
    private string? TicketUrl(TicketKind kind, string? ticketNumber)
    {
        if (string.IsNullOrWhiteSpace(ticketNumber)) return null;

        return kind switch
        {
            TicketKind.Freshdesk or TicketKind.FreshdeskChildWithJobCodes or TicketKind.FreshdeskChildWithoutJobCodes or TicketKind.FreshdeskStationnement or TicketKind.FreshdeskHebergement =>
                $"https://{_freshdeskOptions.Subdomain}/support/tickets/{ticketNumber}",
            TicketKind.Tdx or TicketKind.D365Access =>
                $"https://get.alterra.support/TDNext/Apps/{_tdxOptions.AppId}/Tickets/TicketDet?TicketID={ticketNumber}",
            _ => null
        };
    }

    private static string? JoinOrNull(IEnumerable<string>? values)
    {
        var list = values?.ToList();
        return list is null || list.Count == 0 ? null : string.Join(", ", list);
    }


    public async Task<TicketRetryResult> RetryAsync(Request request, RequestTicket ticket, CancellationToken ct)
    {
        // The requester is the person who SUBMITTED the request, never the administrator clicking
        // Réessayer. Re-deriving it from the caller here is the whole reason RequesterEmail is
        // persisted — see Request.RequesterEmail.
        var requester = new AdUserInfo(request.CreatedByDisplayName, request.RequesterEmail);
        if (string.IsNullOrWhiteSpace(requester.Email))
        {
            return new TicketRetryResult(false, null,
                "Cette demande n'a pas de courriel de demandeur enregistré (elle a été soumise avant que ce champ existe). " +
                "Le billet doit être créé manuellement.");
        }

        try
        {
            switch (ticket.Kind)
            {
                case TicketKind.Freshdesk:
                    // Also creates whichever child tickets never got made — they are only attempted
                    // after the parent succeeds, so a failed parent means no child rows exist at all
                    // and there would be nothing for an administrator to click.
                    await TryCreateFreshdeskTicketAsync(request, requester, ct);
                    break;

                case TicketKind.FreshdeskChildWithJobCodes:
                case TicketKind.FreshdeskChildWithoutJobCodes:
                case TicketKind.FreshdeskStationnement:
                case TicketKind.FreshdeskHebergement:
                    // No parent dependency to check — these are independent tickets (no parent_id),
                    // so unlike before, retrying one no longer requires the main ticket to exist.
                    await TryCreateFannedOutFreshdeskTicketAsync(request, requester.Email!, ticket.Kind, ct);
                    break;

                case TicketKind.Tdx:
                    await TryCreateTdxTicketAsync(request, requester, ct, ticket.RequestEmployeeId);
                    break;

                case TicketKind.D365Badge:
                {
                    // Pass the Freshdesk id along when we have one, same as the submit path does, so
                    // the D365 record still cross-references the ticket.
                    var freshdesk = await _db.RequestTickets.AsNoTracking()
                        .FirstOrDefaultAsync(t => t.RequestId == request.RequestId && t.Kind == TicketKind.Freshdesk, ct);
                    long? freshdeskTicketId = freshdesk is { Outcome: TicketOutcome.Created } && long.TryParse(freshdesk.TicketNumber, out var fdId)
                        ? fdId
                        : null;
                    await TryCreateD365BadgeTicketAsync(request, freshdeskTicketId, ct, ticket.RequestEmployeeId);
                    break;
                }

                case TicketKind.D365Access:
                {
                    var approval = await _db.D365AccessApprovals.Include(a => a.Roles)
                        .FirstOrDefaultAsync(a => a.RequestId == request.RequestId, ct);
                    if (approval is null || approval.Status != D365ApprovalStatus.Completed)
                    {
                        return new TicketRetryResult(false, null,
                            "Aucune approbation D365 complétée n'a été trouvée pour cette demande — un approbateur doit d'abord remplir le formulaire (voir Administration > Approbations D365).");
                    }
                    await CreateD365AccessTicketAsync(request, approval, ct);
                    break;
                }

                default:
                    return new TicketRetryResult(false, null, $"Type de billet non pris en charge : {ticket.Kind}.");
            }
        }
        catch (Exception ex)
        {
            // The Try* methods swallow their own failures by design; this only catches something
            // thrown around them.
            _logger.LogError(ex, "Retry of {Kind} for request {RequestNumber} threw", ticket.Kind, request.RequestNumber);
            return new TicketRetryResult(false, null, ex.Message);
        }

        // Report whatever the integration actually recorded rather than assuming it worked — the
        // Try* methods catch their own exceptions and write a Failed row instead of throwing.
        var updated = await _db.RequestTickets.AsNoTracking()
            .FirstOrDefaultAsync(t => t.RequestId == request.RequestId && t.Kind == ticket.Kind && t.RequestEmployeeId == ticket.RequestEmployeeId, ct);

        if (updated is null)
        {
            // The integration decided this kind does not apply to this request (e.g. no D365 access
            // was requested), so nothing was attempted and no row was written.
            return new TicketRetryResult(false, null,
                "Aucune tentative n'a été effectuée : cette intégration ne s'applique pas à cette demande.");
        }

        return updated.Outcome == TicketOutcome.Created
            ? new TicketRetryResult(true, updated.TicketNumber, null)
            : new TicketRetryResult(false, null, updated.ErrorMessage ?? "Échec inconnu.");
    }

    private Task<bool> ChildAlreadyCreatedAsync(int requestId, TicketKind kind, CancellationToken ct) =>
        _db.RequestTickets.AsNoTracking()
            .AnyAsync(t => t.RequestId == requestId && t.Kind == kind && t.Outcome == TicketOutcome.Created, ct);

    private async Task<long?> TryCreateFreshdeskTicketAsync(Request request, AdUserInfo requester, CancellationToken ct)
    {
        string? requesterEmail = null;
        try
        {
            requesterEmail = requester.Email;
            if (string.IsNullOrWhiteSpace(requesterEmail))
            {
                throw new InvalidOperationException("Could not resolve requester email from AD.");
            }

            var ticketId = await _freshdesk.CreateTicketAsync(request, requesterEmail, ct);
            await _tickets.RecordSuccessAsync(request.RequestId, TicketKind.Freshdesk, null, ticketId.ToString(), ct);

            if (request.RequestType == RequestType.Offboarding)
            {
                await TrySendAvisArretDeTravailEmailAsync(request, ticketId, ct);
            }

            // Best-effort, independent of each other and of the main ticket above (which already
            // succeeded and is committed) — fanning the same submission out to three other
            // departments as their own standalone Freshdesk tickets (no parent_id).
            // Skip one that already exists. On the submit path nothing exists yet so all three run;
            // on a RETRY of the main ticket this prevents creating a second copy of one that had
            // already succeeded, while still creating the ones that never got made.
            foreach (var kind in FannedOutKinds)
            {
                if (kind == TicketKind.FreshdeskChildWithJobCodes && !RequiresHorairesTicket(request)) continue;
                if (kind == TicketKind.FreshdeskStationnement && !RequiresStationnementTicket(request)) continue;
                if (kind == TicketKind.FreshdeskHebergement && !await RequiresHebergementTicketAsync(request, ct)) continue;
                if (!await ChildAlreadyCreatedAsync(request.RequestId, kind, ct))
                {
                    await TryCreateFannedOutFreshdeskTicketAsync(request, requesterEmail, kind, ct);
                }
            }

            return ticketId;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to create Freshdesk ticket for request {RequestNumber}", request.RequestNumber);
            await _tickets.RecordFailureAsync(request.RequestId, TicketKind.Freshdesk, null, ex, ct);

            var subject = $"[Cycle Emploi] Échec de création de ticket Freshdesk — demande #{request.RequestNumber}";
            var body =
                $"La demande #{request.RequestNumber} ({request.RequestType.ToFrenchLabel()}) a été soumise avec succès, " +
                "mais la création du ticket Freshdesk correspondant a échoué. Un ticket devra être créé manuellement.\n\n" +
                "== Détails de la demande ==\n" +
                $"Demandé par: {request.CreatedByDisplayName}\n" +
                $"Date de soumission: {request.SubmittedAt:yyyy-MM-dd HH:mm} UTC\n\n" +
                "== Détails de l'erreur ==\n" +
                $"Type: {ex.GetType().Name}\n" +
                $"Message: {ex.Message}\n" +
                (ex.InnerException is not null ? $"Cause interne: {ex.InnerException.Message}\n" : "") +
                $"Survenue: {DateTime.UtcNow:yyyy-MM-dd HH:mm} UTC\n\n" +
                "== Étapes à vérifier ==\n" +
                "1. Consulter les journaux applicatifs sur vm-trm-live (Event Viewer, ou les logs ASP.NET Core du site TremblantOnboardingApi) pour la trace complète, en recherchant le numéro de demande ci-dessus.\n" +
                "2. Si l'erreur mentionne un code HTTP Freshdesk (401/403): la clé API dans appsettings.Production.json sur le serveur a peut-être expiré ou été révoquée — vérifier/régénérer dans Freshdesk (Profil > Paramètres > Clé API).\n" +
                "3. Si l'erreur mentionne \"Could not resolve requester email from AD\": le compte AD du demandeur n'a pas d'adresse courriel valide renseignée — vérifier l'attribut mail dans Active Directory.\n" +
                "4. Si l'erreur indique un problème de connexion/timeout: vérifier que vm-trm-live peut atteindre https://tremblantsmt.freshdesk.com (port 443) — pare-feu ou proxy sortant.\n" +
                "5. Si l'erreur mentionne group_id, email_config_id ou un champ invalide: la configuration Freshdesk (groupe \"RH - Général\", boîte courriel) a peut-être changé côté Freshdesk — comparer avec appsettings.json.\n" +
                "6. Une fois la cause corrigée, créer le ticket manuellement dans Freshdesk (groupe RH - Général) avec les détails de la demande ci-dessus — les données complètes de la demande restent disponibles dans l'application Cycle Emploi.";

            try
            {
                await _email.SendAsync(subject, body, ct);
            }
            catch (Exception emailEx)
            {
                // Nothing more useful to do here — the submission already succeeded and is
                // committed; let this surface in the server logs for someone to notice.
                _logger.LogError(emailEx, "Also failed to send the Freshdesk-failure notification email for request {RequestNumber}", request.RequestNumber);
            }

            return null;
        }
    }

    /// <summary>Every independent (non-main) Freshdesk ticket kind fanned out on every submission —
    /// order here is just iteration order, not significance. FreshdeskChildWithJobCodes (RH -
    /// Horaires) is the one exception: see RequiresHorairesTicket, checked by name at each call
    /// site rather than filtered out of this list, so the list itself stays a simple enumeration of
    /// "every fanned-out kind that exists."</summary>
    private static readonly TicketKind[] FannedOutKinds =
    [
        TicketKind.FreshdeskChildWithJobCodes,
        TicketKind.FreshdeskChildWithoutJobCodes,
        TicketKind.FreshdeskStationnement,
        TicketKind.FreshdeskHebergement
    ];

    /// <summary>Offboarding always gets the RH - Horaires ticket (payroll needs to know regardless).
    /// Onboarding/Réactivation only gets one when "Configuration dans Evolia" was checked — per user
    /// request, RH - Horaires' actual job here is Evolia scheduling setup, so no Evolia checkbox
    /// means nothing for them to do.</summary>
    /// <summary>Motifs de fin d'emploi pour lesquels SAC - ISAC (stationnement) doit être avisé — wording
    /// must match RAISONS_ARRET in src/data/catalogs.ts exactly. Any other motif (congés, maladie,
    /// mise à pied temporaire, etc.) means the person keeps their parking, so no ticket.</summary>
    private static readonly string[] StationnementMotifs =
    [
        "Interruption d'emploi",
        "Mise-à-Pied",
        "Suspension",
        "Démission volontaire",
        "Congédiement",
        "Fin de contrat",
        "Retraite",
    ];

    /// <summary>Onboarding/Réactivation raise the SAC - ISAC ticket only when "Stationnement requis" was
    /// selected among the access systems (the checkbox, not the later type dropdown — that one can keep a stale value
    /// after the box is unticked); an offboarding only does for the motifs in <see cref="StationnementMotifs"/>.</summary>
    private static bool RequiresStationnementTicket(Request request)
    {
        if (request.RequestType != RequestType.Offboarding)
            return request.AccessDetail?.Systemes.Any(s => s.Value == StationnementRequisSystemeValue) ?? false;
        var motif = request.OffboardingDetail?.RaisonArret?.Trim();
        return motif is not null && StationnementMotifs.Contains(motif, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Offboarding only, and only when someone on the request has lodging in the weekly list (the
    /// HebergementEmployes app). If the list cannot be read the failure is recorded as a failed ticket (so
    /// Administration shows Réessayer) instead of silently skipping the housing team.</summary>
    private async Task<bool> RequiresHebergementTicketAsync(Request request, CancellationToken ct)
    {
        if (request.RequestType != RequestType.Offboarding || !_hebergements.Enabled) return false;
        try
        {
            var rows = await _hebergements.ForEmployeesAsync(request.Employees.Select(e => e.WorkdayEmployeeId), ct);
            return rows.Count > 0;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Could not read the lodging list for request {RequestNumber}", request.RequestNumber);
            await _tickets.RecordFailureAsync(request.RequestId, TicketKind.FreshdeskHebergement, null, ex, ct);
            return false;
        }
    }

    private static bool RequiresHorairesTicket(Request request)
    {
        if (request.RequestType == RequestType.Offboarding) return true;
        return request.AccessDetail?.Systemes.Any(s => s.Value == ConfigurationEvoliaSystemeValue) ?? false;
    }

    private static (long GroupId, string GroupName) FannedOutDestination(TicketKind kind, FreshdeskOptions options) => kind switch
    {
        TicketKind.FreshdeskChildWithJobCodes => (options.HorairesGroupId, "RH - Horaires"),
        TicketKind.FreshdeskChildWithoutJobCodes => (options.RedingoteGroupId, "RH - Redingote"),
        TicketKind.FreshdeskStationnement => (options.StationnementGroupId, "SAC - ISAC"),
        TicketKind.FreshdeskHebergement => (options.HebergementGroupId, "RH - Hébergement"),
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Not a fanned-out Freshdesk ticket kind.")
    };

    /// <summary>Creates one independent Freshdesk ticket (no parent_id — NOT Freshdesk's
    /// Parent-child ticketing feature), fanning the submission out to another department's group.
    /// Independent failure handling from the main ticket and from every other fanned-out ticket —
    /// any of them can fail without affecting the others, since the main ticket (and the submission
    /// itself) is already committed by the time any of these run.</summary>
    private async Task TryCreateFannedOutFreshdeskTicketAsync(Request request, string requesterEmail, TicketKind kind, CancellationToken ct)
    {
        var (groupId, groupName) = FannedOutDestination(kind, _freshdeskOptions);
        try
        {
            var ticketId = kind switch
            {
                TicketKind.FreshdeskChildWithJobCodes => await _freshdesk.CreateHorairesTicketAsync(request, requesterEmail, ct),
                TicketKind.FreshdeskChildWithoutJobCodes => await _freshdesk.CreateRedingoteTicketAsync(request, requesterEmail, ct),
                TicketKind.FreshdeskStationnement => await _freshdesk.CreateStationnementTicketAsync(request, requesterEmail, ct),
                TicketKind.FreshdeskHebergement => await _freshdesk.CreateHebergementTicketAsync(request, requesterEmail, ct),
                _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Not a fanned-out Freshdesk ticket kind.")
            };
            await _tickets.RecordSuccessAsync(request.RequestId, kind, null, ticketId.ToString(), ct);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to create fanned-out Freshdesk ticket ({Kind}, group {GroupName}/{GroupId}) for request {RequestNumber}", kind, groupName, groupId, request.RequestNumber);
            await _tickets.RecordFailureAsync(request.RequestId, kind, null, ex, ct);

            var subject = $"[Cycle Emploi] Échec de création de ticket Freshdesk ({groupName}) — demande #{request.RequestNumber}";
            var body =
                $"La demande #{request.RequestNumber} ({request.RequestType.ToFrenchLabel()}) a été soumise avec succès, " +
                $"mais la création du ticket Freshdesk indépendant destiné au groupe {groupName} a échoué. Ce ticket devra être créé manuellement.\n\n" +
                "== Détails de la demande ==\n" +
                $"Demandé par: {request.CreatedByDisplayName}\n" +
                $"Date de soumission: {request.SubmittedAt:yyyy-MM-dd HH:mm} UTC\n\n" +
                "== Détails de l'erreur ==\n" +
                $"Type: {ex.GetType().Name}\n" +
                $"Message: {ex.Message}\n" +
                (ex.InnerException is not null ? $"Cause interne: {ex.InnerException.Message}\n" : "") +
                $"Survenue: {DateTime.UtcNow:yyyy-MM-dd HH:mm} UTC\n\n" +
                "== Étapes à vérifier ==\n" +
                "1. Consulter les journaux applicatifs sur vm-trm-live pour la trace complète, en recherchant le numéro de demande ci-dessus.\n" +
                "2. Si l'erreur mentionne un code HTTP Freshdesk (401/403): la clé API a peut-être expiré ou été révoquée.\n" +
                $"3. Une fois la cause corrigée, créer le ticket manuellement dans Freshdesk (groupe {groupName}) — les données complètes de la demande restent disponibles dans l'application Cycle Emploi.";

            try
            {
                await _email.SendAsync(subject, body, ct);
            }
            catch (Exception emailEx)
            {
                _logger.LogError(emailEx, "Also failed to send the fanned-out-Freshdesk-ticket-failure notification email for request {RequestNumber}, group {GroupName}", request.RequestNumber, groupName);
            }
        }
    }

    /// <summary>Creates a D365 F&amp;O Enterprise Asset Management work order for badge/alarm
    /// activation/deactivation, mirroring the old Freshservice-triggered Power Automate flow this
    /// replaces. For Onboarding/Réactivation, only fires when "Badge d'accès aux édifices" and/or
    /// "Besoin de code d'alarme" was selected, for the single employee on the request. For
    /// Offboarding there's no equivalent selection step, so it always fires — once per employee on
    /// the request, since a termination can target several people at once. Same fail-open,
    /// email-on-failure pattern as the Freshdesk integration above, applied per employee so one
    /// failure in a batch termination doesn't stop the others from being sent.</summary>
    private async Task TryCreateD365BadgeTicketAsync(Request request, long? freshdeskTicketId, CancellationToken ct, int? onlyRequestEmployeeId = null)
    {
        List<RequestEmployee> employeesToProcess;
        if (request.RequestType == RequestType.Offboarding)
        {
            employeesToProcess = request.Employees.ToList();
        }
        else
        {
            var systemes = (request.AccessDetail?.Systemes.Select(s => s.Value) ?? []).ToList();
            if (!systemes.Contains(AccesBadgeSystemeValue) && !systemes.Contains(BesoinCodeAlarmeSystemeValue))
            {
                return;
            }

            var employee = request.Employees.FirstOrDefault(e => e.IsPrimary) ?? request.Employees.FirstOrDefault();
            employeesToProcess = employee is null ? [] : [employee];
        }

        // See TryCreateTdxTicketAsync — a retry must not fan back out to every employee.
        if (onlyRequestEmployeeId is { } onlyBadgeEmployeeId)
        {
            employeesToProcess = employeesToProcess.Where(e => e.RequestEmployeeId == onlyBadgeEmployeeId).ToList();
        }

        foreach (var employee in employeesToProcess)
        {
            try
            {
                var d365JobCode = await _dynamics.CreateBadgeRequestAsync(request, employee, freshdeskTicketId, ct);
                _logger.LogInformation("Created D365 EAM badge request, jobcode {D365JobCode}, for request {RequestNumber}, employee {EmployeeName}", d365JobCode, request.RequestNumber, employee.NameSnapshot);
                await _tickets.RecordSuccessAsync(request.RequestId, TicketKind.D365Badge, employee.RequestEmployeeId, d365JobCode, ct);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to create D365 EAM badge request for request {RequestNumber}, employee {EmployeeName}", request.RequestNumber, employee.NameSnapshot);
                await _tickets.RecordFailureAsync(request.RequestId, TicketKind.D365Badge, employee.RequestEmployeeId, ex, ct);

                var subject = $"[Cycle Emploi] Échec de création de billet D365 (badge/alarme) — demande #{request.RequestNumber} — {employee.NameSnapshot}";
                var body =
                    $"La demande #{request.RequestNumber} ({request.RequestType.ToFrenchLabel()}) a été soumise avec succès, " +
                    $"mais la création du billet D365 (Enterprise Asset Management) correspondant à {employee.NameSnapshot} a échoué. Le billet devra être créé manuellement.\n\n" +
                    "== Détails de la demande ==\n" +
                    $"Employé: {employee.NameSnapshot}\n" +
                    $"Demandé par: {request.CreatedByDisplayName}\n" +
                    $"Date de soumission: {request.SubmittedAt:yyyy-MM-dd HH:mm} UTC\n\n" +
                    "== Détails de l'erreur ==\n" +
                    $"Type: {ex.GetType().Name}\n" +
                    $"Message: {ex.Message}\n" +
                    (ex.InnerException is not null ? $"Cause interne: {ex.InnerException.Message}\n" : "") +
                    $"Survenue: {DateTime.UtcNow:yyyy-MM-dd HH:mm} UTC\n\n" +
                    "== Étapes à vérifier ==\n" +
                    "1. Consulter les journaux applicatifs sur vm-trm-live pour la trace complète, en recherchant le numéro de demande ci-dessus.\n" +
                    "2. Si l'erreur mentionne \"webhook URL not configured\": l'intégration Power Automate n'a pas encore été configurée — voir la section PowerAutomate de appsettings.Production.json.\n" +
                    "3. Si l'erreur mentionne un code HTTP 4xx/5xx du webhook: vérifier dans Power Automate (Mes flux) que le flux qui crée les billets D365 (badge/alarme) est toujours activé et n'a pas d'erreur de connexion (ex. connexion Dynamics expirée).\n" +
                    "4. Si l'erreur indique un problème de connexion/timeout: vérifier que vm-trm-live peut atteindre prod-*.logic.azure.com (les points de terminaison Power Automate, port 443).\n" +
                    "5. Consulter l'historique d'exécution du flux dans Power Automate pour voir si la demande a été reçue et où elle a échoué côté D365.\n" +
                    "6. Une fois la cause corrigée, créer le billet manuellement dans D365 (Enterprise Asset Management, emplacement fonctionnel BF-SEC-GEN) avec les détails ci-dessus — les données complètes de la demande restent disponibles dans l'application Cycle Emploi.";

                try
                {
                    await _email.SendAsync(subject, body, ct);
                }
                catch (Exception emailEx)
                {
                    _logger.LogError(emailEx, "Also failed to send the D365-failure notification email for request {RequestNumber}, employee {EmployeeName}", request.RequestNumber, employee.NameSnapshot);
                }
            }
        }
    }

    /// <summary>Creates a TDX ticket (TeamDynamix, "OneIT" app) for every submitted request,
    /// regardless of type — unlike the D365 badge/alarm integration, there's no gating condition
    /// here. Loops per employee on the request, same as the Freshdesk child tickets and D365
    /// integration, since a termination can target several people at once.</summary>
    /// <summary>Offboarding always gets a TDX ticket (IT still needs to know to deprovision).
    /// Onboarding/Réactivation only gets one when the request actually asks for something IT
    /// Operations would act on — a request with none of these checked (e.g. only a badge or parking)
    /// has nothing for T - IT Operations to do. Kept as an explicit user-approved list rather than
    /// "any access/equipment/application selected" so adding a new catalog item never silently starts
    /// (or stops) triggering a TDX ticket.</summary>
    private static bool RequiresTdxTicket(Request request)
    {
        if (request.RequestType == RequestType.Offboarding) return true;

        var systemes = request.AccessDetail?.Systemes.Select(s => s.Value).ToHashSet() ?? [];
        var applications = request.ApplicationsDetail?.Applications.Select(a => a.Value).ToHashSet() ?? [];
        var equipements = request.EquipmentDetail?.Equipements.Select(e => e.Value).ToHashSet() ?? [];

        return systemes.Contains(AccesAdCourrielSystemeValue)
            || systemes.Contains(AccesVpnSystemeValue)
            || systemes.Contains(AccesD365SystemeValue)
            || applications.Contains(Microsoft365ApplicationValue)
            || applications.Contains(TeamsApplicationValue)
            || applications.Contains(DynawayApplicationValue)
            || !string.IsNullOrWhiteSpace(request.ApplicationsDetail?.AutreLogiciel)
            || (request.AccessDetail?.PosHebergement.Count ?? 0) > 0
            || equipements.Contains(OrdinateurPortableEquipementValue)
            || equipements.Contains(OrdinateurBureauEquipementValue);
    }

    private async Task TryCreateTdxTicketAsync(Request request, AdUserInfo requester, CancellationToken ct, int? onlyRequestEmployeeId = null)
    {
        if (!RequiresTdxTicket(request)) return;

        List<RequestEmployee> employeesToProcess = request.RequestType == RequestType.Offboarding
            ? request.Employees.ToList()
            : (request.Employees.FirstOrDefault(e => e.IsPrimary) ?? request.Employees.FirstOrDefault()) is { } emp
                ? [emp]
                : [];

        // A retry targets ONE row, i.e. one employee — without this the retry would re-fire the
        // integration for every employee on the request and duplicate the ones that had succeeded.
        if (onlyRequestEmployeeId is { } onlyTdxEmployeeId)
        {
            employeesToProcess = employeesToProcess.Where(e => e.RequestEmployeeId == onlyTdxEmployeeId).ToList();
        }

        var requesterInfo = requester;
        var requesterName = requesterInfo.DisplayName ?? request.CreatedByDisplayName;
        var requesterEmail = requesterInfo.Email;

        foreach (var employee in employeesToProcess)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(requesterEmail))
                {
                    throw new InvalidOperationException("Could not resolve requester email from AD.");
                }

                var tdxTicketId = await _tdx.CreateTicketAsync(request, employee, requesterName, requesterEmail, ct);
                _logger.LogInformation("Created TDX ticket {TdxTicketId} for request {RequestNumber}, employee {EmployeeName}", tdxTicketId, request.RequestNumber, employee.NameSnapshot);
                await _tickets.RecordSuccessAsync(request.RequestId, TicketKind.Tdx, employee.RequestEmployeeId, tdxTicketId.ToString(), ct);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to create TDX ticket for request {RequestNumber}, employee {EmployeeName}", request.RequestNumber, employee.NameSnapshot);
                await _tickets.RecordFailureAsync(request.RequestId, TicketKind.Tdx, employee.RequestEmployeeId, ex, ct);

                var subject = $"[Cycle Emploi] Échec de création de billet TDX — demande #{request.RequestNumber} — {employee.NameSnapshot}";
                var body =
                    $"La demande #{request.RequestNumber} ({request.RequestType.ToFrenchLabel()}) a été soumise avec succès, " +
                    $"mais la création du billet TDX correspondant à {employee.NameSnapshot} a échoué. Le billet devra être créé manuellement.\n\n" +
                    "== Détails de la demande ==\n" +
                    $"Employé: {employee.NameSnapshot}\n" +
                    $"Demandé par: {request.CreatedByDisplayName}\n" +
                    $"Date de soumission: {request.SubmittedAt:yyyy-MM-dd HH:mm} UTC\n\n" +
                    "== Détails de l'erreur ==\n" +
                    $"Type: {ex.GetType().Name}\n" +
                    $"Message: {ex.Message}\n" +
                    (ex.InnerException is not null ? $"Cause interne: {ex.InnerException.Message}\n" : "") +
                    $"Survenue: {DateTime.UtcNow:yyyy-MM-dd HH:mm} UTC\n\n" +
                    "== Étapes à vérifier ==\n" +
                    "1. Consulter les journaux applicatifs sur vm-trm-live pour la trace complète, en recherchant le numéro de demande ci-dessus.\n" +
                    "2. Si l'erreur mentionne \"TDX username/password not configured\": l'intégration TDX n'a pas encore été configurée — voir la section Tdx de appsettings.Production.json.\n" +
                    "3. Si l'erreur mentionne un code HTTP 401 sur /api/auth: le mot de passe du compte de service TDX a peut-être expiré ou été changé.\n" +
                    "4. Si l'erreur mentionne \"returned no match\" sur la recherche du demandeur: le compte AD du demandeur n'a pas d'adresse courriel valide, ou cette adresse n'existe pas dans TDX — vérifier l'attribut mail dans Active Directory.\n" +
                    "5. Si l'erreur indique un problème de connexion/timeout: vérifier que vm-trm-live peut atteindre https://get.alterra.support (port 443).\n" +
                    "6. Une fois la cause corrigée, créer le billet manuellement dans TDX (application OneIT, formulaire Quick Incident, groupe IT Operations) avec les détails ci-dessus — les données complètes de la demande restent disponibles dans l'application Cycle Emploi.";

                try
                {
                    await _email.SendAsync(subject, body, ct);
                }
                catch (Exception emailEx)
                {
                    _logger.LogError(emailEx, "Also failed to send the TDX-failure notification email for request {RequestNumber}, employee {EmployeeName}", request.RequestNumber, employee.NameSnapshot);
                }
            }
        }
    }

    /// <summary>The link into the standalone D365Approvals app (its own route is "/approvals/{id}",
    /// not Cycle Emploi's embedded "/admin/d365-approvals/{id}") — approvers use that app directly
    /// and don't need Cycle Emploi Administration access at all, so no email should send them
    /// somewhere that implies they do.</summary>
    private string ApprovalLink(int requestId) =>
        string.IsNullOrWhiteSpace(_appOptions.BaseUrl)
            ? $"/approvals/{requestId}"
            : $"{_appOptions.BaseUrl.TrimEnd('/')}/approvals/{requestId}";

    private static readonly Dictionary<string, string> RoleFrenchLabels = new()
    {
        [D365ApprovalRoles.Dynaway] = "Dynaway",
        [D365ApprovalRoles.Stage1] = "première étape",
        [D365ApprovalRoles.Stage2] = "deuxième étape",
        [D365ApprovalRoles.ProcurementStage1] = "Procurement — première étape",
        [D365ApprovalRoles.ProcurementStage2] = "Procurement — deuxième étape",
        [D365ApprovalRoles.Other] = "Autre",
    };

    /// <summary>Creates the D365AccessApproval "pending" row when "Accès D365" was selected —
    /// Onboarding/Réactivation only, for the primary employee, same gating pattern as the
    /// badge/alarm D365 integration. Replaces the old design (an admin pre-fills a per-job-code
    /// template before anyone needs it — in practice that table shipped and stayed completely
    /// empty). The routing is now purely Dynaway-checkbox-driven (see D365ApprovalRoles) rather
    /// than Workday-Position_Title-based: a Dynaway request goes to the sole Dynaway-role approver
    /// (single stage); every other request starts at Stage1. No TDX call happens here at all —
    /// see CreateD365AccessTicketAsync and D365AccessApprovalsController.Complete/ConfirmStage2.
    ///
    /// d365Detail carries the wizard's own "D365 et Dynaway" step fields (access type, roles,
    /// approval limit, etc. — see RequestsController.Create's validation, which requires it
    /// whenever "Accès D365" is selected, so this is never actually null in practice — the
    /// wizard-driven and ad-hoc-app paths both always arrive here already fully filled out).</summary>
    private async Task TryCreateD365AccessApprovalRequestAsync(Request request, D365WizardDetailDto? d365Detail, CancellationToken ct)
    {
        if (request.RequestType == RequestType.Offboarding) return;

        var systemes = (request.AccessDetail?.Systemes.Select(s => s.Value) ?? []).ToList();
        if (!systemes.Contains(AccesD365SystemeValue)) return;

        var employee = request.Employees.FirstOrDefault(e => e.IsPrimary) ?? request.Employees.FirstOrDefault();
        if (employee is null) return;

        // Idempotent — RunAllAsync only ever runs once per real submission, but guard anyway rather
        // than risk a second Pending row (and a second round of approver emails) for one request.
        if (await _db.D365AccessApprovals.AnyAsync(a => a.RequestId == request.RequestId, ct)) return;

        var applications = (request.ApplicationsDetail?.Applications.Select(a => a.Value) ?? []).ToList();
        var dynawaySelected = applications.Contains(DynawayApplicationValue);

        var workdayInfo = await _workday.WorkdayDemographics
            .Where(w => w.EmployeeId == employee.WorkdayEmployeeId && w.PrimaryJob == true)
            .Select(w => new { w.PositionTitle, w.CostCenter })
            .FirstOrDefaultAsync(ct);

        // Same Dynaway-comment stitching as SubmitAdHoc, just fed from d365Detail.Comments (the
        // requester's free text plus the frontend's own locked "(Asset Management) with Dynaway
        // Mobile" tag) instead of dto.Comments.
        var comments = string.IsNullOrWhiteSpace(d365Detail?.Comments) ? null : d365Detail.Comments.Trim();
        if (dynawaySelected)
        {
            comments = comments is null ? DynawayCommentDefault : $"{DynawayCommentDefault}\n{comments}";
        }

        var approval = new D365AccessApproval
        {
            RequestId = request.RequestId,
            RequestEmployeeId = employee.RequestEmployeeId,
            Status = D365ApprovalStatus.Pending,
            NeedsDynaway = dynawaySelected,
            ApprovalCategory = D365ApprovalCategories.Determine(dynawaySelected, d365Detail?.Roles ?? []),
            AccessType = d365Detail?.AccessType,
            JobTitleEnglish = d365Detail?.JobTitleEnglish,
            LegalEntity = d365Detail is null ? null : D365AccessApprovalsController.FixedLegalEntity,
            DepartmentNumber = string.IsNullOrWhiteSpace(d365Detail?.DepartmentNumber) ? workdayInfo?.CostCenter : d365Detail.DepartmentNumber.Trim(),
            ApprovalLimit = d365Detail?.ApprovalLimit,
            LevyEmployee = d365Detail?.LevyEmployee,
            ApAccessDetails = string.IsNullOrWhiteSpace(d365Detail?.ApAccessDetails) ? null : d365Detail.ApAccessDetails.Trim(),
            AdditionalLegalEntities = string.IsNullOrWhiteSpace(d365Detail?.AdditionalLegalEntities) ? null : d365Detail.AdditionalLegalEntities.Trim(),
            DefaultShippingAddress = string.IsNullOrWhiteSpace(d365Detail?.DefaultShippingAddress) ? null : d365Detail.DefaultShippingAddress.Trim(),
            Comments = comments,
            CreatedAt = DateTime.UtcNow
        };
        foreach (var role in (d365Detail?.Roles ?? []).Distinct())
        {
            approval.Roles.Add(new D365AccessApprovalRole { Role = role });
        }
        _db.D365AccessApprovals.Add(approval);
        await _db.SaveChangesAsync(ct);

        var routingRole = approval.ApprovalCategory switch
        {
            D365ApprovalCategories.Dynaway => D365ApprovalRoles.Dynaway,
            D365ApprovalCategories.Procurement => D365ApprovalRoles.ProcurementStage1,
            _ => D365ApprovalRoles.Other
        };
        await NotifyD365ApproversOfAdHocRequestAsync(request, approval, routingRole, ct);
    }

    /// <summary>Emails whoever holds <paramref name="role"/> that a fully-filled-out D365 access
    /// request is ready for their review — shared by both creation paths (the wizard-driven
    /// TryCreateD365AccessApprovalRequestAsync and the standalone D365AccessRequest app's own
    /// SubmitAdHoc), since both always arrive here already fully filled out. Falls back to emailing
    /// IT when nobody currently holds that role, rather than leaving the request silently stuck.</summary>
    public async Task NotifyD365ApproversOfAdHocRequestAsync(Request request, D365AccessApproval approval, string role, CancellationToken ct)
    {
        var employee = request.Employees.FirstOrDefault(e => e.RequestEmployeeId == approval.RequestEmployeeId)
            ?? request.Employees.FirstOrDefault(e => e.IsPrimary) ?? request.Employees.FirstOrDefault();
        if (employee is null) return;

        var approvers = await _d365Approvers.ByRoleAsync(role, ct);
        var recipients = approvers.Where(a => !string.IsNullOrWhiteSpace(a.Email)).Select(a => a.Email!).ToList();
        var link = ApprovalLink(request.RequestId);
        var roleLabel = RoleFrenchLabels.GetValueOrDefault(role, role);

        if (recipients.Count == 0)
        {
            _logger.LogWarning("No D365Approver holds role {Role} for request {RequestNumber} — emailing IT instead", role, request.RequestNumber);

            var fallbackSubject = $"[Cycle Emploi] Aucun approbateur D365 ({roleLabel}) configuré — demande #{request.RequestNumber} — {employee.NameSnapshot}";
            var fallbackBody =
                $"La demande #{request.RequestNumber} demande l'accès D365 pour {employee.NameSnapshot}, mais aucun approbateur D365 " +
                $"({roleLabel}) n'est configuré pour recevoir la demande.\n\n" +
                $"Ajoutez un approbateur pour ce rôle dans Administration > Approbateurs D365, puis complétez le formulaire vous-même à ce lien :\n{link}\n";

            try
            {
                await _email.SendAsync(fallbackSubject, fallbackBody, ct);
            }
            catch (Exception emailEx)
            {
                _logger.LogError(emailEx, "Also failed to send the no-D365-approver-configured email for request {RequestNumber}", request.RequestNumber);
            }
            return;
        }

        var subject = $"[Cycle Emploi] Approbation D365 requise — demande #{request.RequestNumber} — {employee.NameSnapshot}";
        var body =
            $"{request.CreatedByDisplayName} a soumis une demande d'accès D365 pour {employee.NameSnapshot}, prête pour votre révision ({roleLabel}).\n\n" +
            "== Détails ==\n" +
            $"Employé : {employee.NameSnapshot}\n" +
            $"Poste : {employee.PositionSnapshot}\n" +
            $"Département : {employee.DepartementSnapshot}\n" +
            $"Demandé par : {request.CreatedByDisplayName}\n\n" +
            $"Le formulaire est déjà entièrement rempli — vérifiez-le et appuyez sur « Envoyer » pour créer le billet TDX :\n{link}\n";

        try
        {
            await _email.SendAsync(subject, body, recipients, ct);
        }
        catch (Exception emailEx)
        {
            _logger.LogError(emailEx, "Failed to email D365 approvers for request {RequestNumber}", request.RequestNumber);
        }
    }

    public async Task NotifyD365Stage2ApproversAsync(Request request, D365AccessApproval approval, CancellationToken ct)
    {
        var employee = request.Employees.FirstOrDefault(e => e.RequestEmployeeId == approval.RequestEmployeeId)
            ?? request.Employees.FirstOrDefault(e => e.IsPrimary) ?? request.Employees.FirstOrDefault();
        if (employee is null) return;

        var stage2Role = D365ApprovalCategories.Stage2Role(approval.ApprovalCategory);
        var approvers = await _d365Approvers.ByRoleAsync(stage2Role, ct);
        var recipients = approvers.Where(a => !string.IsNullOrWhiteSpace(a.Email)).Select(a => a.Email!).ToList();
        var link = ApprovalLink(request.RequestId);

        if (recipients.Count == 0)
        {
            _logger.LogWarning("No D365Approver holds role {Role} for request {RequestNumber} — emailing IT instead", stage2Role, request.RequestNumber);

            var fallbackSubject = $"[Cycle Emploi] Aucun approbateur D365 (deuxième étape) configuré — demande #{request.RequestNumber} — {employee.NameSnapshot}";
            var fallbackBody =
                $"La demande #{request.RequestNumber} pour {employee.NameSnapshot} a été approuvée en première étape par " +
                $"{approval.Stage1ApprovedByDisplayName} et attend une confirmation finale, mais aucun approbateur D365 (deuxième étape) " +
                "n'est configuré pour la recevoir.\n\n" +
                $"Ajoutez un approbateur pour ce rôle dans Administration > Approbateurs D365, puis confirmez vous-même à ce lien :\n{link}\n";

            try
            {
                await _email.SendAsync(fallbackSubject, fallbackBody, ct);
            }
            catch (Exception emailEx)
            {
                _logger.LogError(emailEx, "Also failed to send the no-Stage2-approver-configured email for request {RequestNumber}", request.RequestNumber);
            }
            return;
        }

        var subject = $"[Cycle Emploi] Confirmation D365 requise — demande #{request.RequestNumber} — {employee.NameSnapshot}";
        var body =
            $"{approval.Stage1ApprovedByDisplayName} a approuvé la demande d'accès D365 pour {employee.NameSnapshot} en première étape. " +
            "Une confirmation finale de votre part est requise avant la création du billet TDX.\n\n" +
            "== Détails ==\n" +
            $"Employé : {employee.NameSnapshot}\n" +
            $"Poste : {employee.PositionSnapshot}\n" +
            $"Département : {employee.DepartementSnapshot}\n" +
            $"Demandé par : {request.CreatedByDisplayName}\n" +
            $"Approuvé (1re étape) par : {approval.Stage1ApprovedByDisplayName}\n\n" +
            $"Vérifiez la demande et appuyez sur « Confirmer » à ce lien :\n{link}\n";

        try
        {
            await _email.SendAsync(subject, body, recipients, ct);
        }
        catch (Exception emailEx)
        {
            _logger.LogError(emailEx, "Failed to email D365 Stage2 approvers for request {RequestNumber}", request.RequestNumber);
        }
    }

    public async Task NotifyRequesterOfD365RejectionAsync(Request request, D365AccessApproval approval, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.RequesterEmail)) return;

        var employee = request.Employees.FirstOrDefault(e => e.RequestEmployeeId == approval.RequestEmployeeId)
            ?? request.Employees.FirstOrDefault(e => e.IsPrimary) ?? request.Employees.FirstOrDefault();

        var subject = $"[Cycle Emploi] Demande d'accès D365 rejetée — demande #{request.RequestNumber}";
        var body =
            $"Votre demande d'accès D365 #{request.RequestNumber} pour {employee?.NameSnapshot} a été rejetée par {approval.RejectedByDisplayName}.\n\n" +
            $"Motif : {approval.RejectReason}\n\n" +
            "Si vous croyez qu'il s'agit d'une erreur ou souhaitez soumettre une nouvelle demande corrigée, veuillez contacter l'équipe TI.";

        try
        {
            await _email.SendAsync(subject, body, [request.RequesterEmail], ct);
        }
        catch (Exception emailEx)
        {
            _logger.LogError(emailEx, "Failed to email requester of D365 rejection for request {RequestNumber}", request.RequestNumber);
        }
    }

    public async Task NotifyAttachmentsUploadedAsync(Request request, IReadOnlyList<Attachment> attachments, CancellationToken ct)
    {
        if (attachments.Count == 0) return;

        List<AttachmentFile> files;
        try
        {
            files = new List<AttachmentFile>(attachments.Count);
            foreach (var a in attachments)
            {
                var bytes = await File.ReadAllBytesAsync(a.StoragePath, ct);
                files.Add(new AttachmentFile(a.FileName, a.ContentType, bytes));
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to read uploaded attachment files from disk for request {RequestNumber}", request.RequestNumber);
            return;
        }

        // Attach to the RH-Général ticket if it was actually created — a Freshdesk-creation failure
        // is tracked and retried separately (Administration > Demandes); attaching to a ticket that
        // doesn't exist yet isn't something this method waits for or retries on its own.
        var tickets = await _tickets.ListForRequestAsync(request.RequestId, ct);
        var freshdeskTicket = tickets.FirstOrDefault(t => t.Kind == TicketKind.Freshdesk && t.Outcome == TicketOutcome.Created);
        if (freshdeskTicket is not null && long.TryParse(freshdeskTicket.TicketNumber, out var ticketId))
        {
            try
            {
                await _freshdesk.AddAttachmentsAsync(ticketId, files, ct);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to attach uploaded files to Freshdesk ticket {TicketId} for request {RequestNumber}", ticketId, request.RequestNumber);
            }
        }
        else
        {
            _logger.LogWarning("No Created Freshdesk ticket found for request {RequestNumber} — uploaded attachments were not added to any ticket", request.RequestNumber);
        }

        if (!string.IsNullOrWhiteSpace(request.RequesterEmail))
        {
            var subject = $"[Cycle Emploi] Documents justificatifs ajoutés — demande #{request.RequestNumber}";
            var body =
                $"Les documents justificatifs suivants ont été ajoutés à votre demande #{request.RequestNumber} et au billet Freshdesk associé :\n\n" +
                string.Join("\n", files.Select(f => $"- {f.FileName}"));

            try
            {
                await _email.SendAsync(subject, body, [request.RequesterEmail], files, ct);
            }
            catch (Exception emailEx)
            {
                _logger.LogError(emailEx, "Failed to email requester with uploaded attachments for request {RequestNumber}", request.RequestNumber);
            }
        }
    }

    /// <summary>Tells Tremblant IT, on the waiting D365 ticket itself, what to do. Best-effort: the ticket exists.</summary>
    private async Task TryNoteAwaitingAccountAsync(Request request, RequestEmployee employee, int ticketId, CancellationToken ct)
    {
        try
        {
            var hiringTicket = await _db.RequestTickets.AsNoTracking()
                .Where(t => t.RequestId == request.RequestId && t.Kind == TicketKind.Tdx && t.Outcome == TicketOutcome.Created)
                .Select(t => t.TicketNumber)
                .FirstOrDefaultAsync(ct);
            var start = request.OnboardingDetail?.DateEntreePrevue;
            // The date IT may act comes first: this is what a technician must not miss.
            var when = start is not { } arrival
                ? "Date d'arrivée non indiquée dans la demande : créer le compte au plus tôt 48 h avant la première journée de travail."
                : DateOnly.FromDateTime(DateTime.Today) < AdAccountWindow.OpensOn(arrival)
                    ? $"À CRÉER À COMPTER DU {AdAccountWindow.OpensOn(arrival):yyyy-MM-dd}, PAS AVANT (48 h avant l'arrivée du {arrival:yyyy-MM-dd}, date fournie par le gestionnaire)."
                    : $"À CRÉER DÈS MAINTENANT : arrivée le {arrival:yyyy-MM-dd} (date fournie par le gestionnaire), le délai de 48 h est commencé.";
            var note =
                $"EN ATTENTE DU COMPTE AD — TI Tremblant : créer le compte Active Directory et le courriel @tremblant.ca de {employee.NameSnapshot} ({employee.WorkdayEmployeeId}), demande {request.RequestNumber}.\n" +
                when + "\n" +
                (string.IsNullOrWhiteSpace(hiringTicket) ? "" : $"Billet TI de la même demande : {hiringTicket}.\n") +
                "Dès que le compte sera actif, ce billet sera envoyé automatiquement à ENT - FinApp Triage avec l'adresse (aucune autre action requise).\n" +
                "Waiting for the AD account: this ticket will be sent to FinApp automatically once it exists.";
            await _tdx.AddFeedEntryAsync(ticketId, note, ct);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not note the waiting D365 ticket {Ticket} for {Request}", ticketId, request.RequestNumber);
        }
    }

    /// <summary>Builds and sends the real TDX "D365 - Access" ticket from a COMPLETED approval's
    /// saved fields. Called both right after an approver submits the form
    /// (D365AccessApprovalsController.Complete) and by RetryAsync if that TDX call itself failed —
    /// the approver's decisions (which roles, what approval limit, ...) are never re-asked for on a
    /// retry, only the downstream TDX call is re-attempted, same as every other ticket kind.</summary>
    public async Task<TicketRetryResult> CreateD365AccessTicketAsync(Request request, D365AccessApproval approval, CancellationToken ct)
    {
        var employee = request.Employees.FirstOrDefault(e => e.RequestEmployeeId == approval.RequestEmployeeId)
            ?? request.Employees.FirstOrDefault(e => e.IsPrimary) ?? request.Employees.FirstOrDefault();
        if (employee is null)
        {
            return new TicketRetryResult(false, null, "Aucun employé sur cette demande.");
        }

        try
        {
            var requesterName = request.CreatedByDisplayName;
            var requesterEmail = request.RequesterEmail;
            if (string.IsNullOrWhiteSpace(requesterEmail))
            {
                throw new InvalidOperationException("Cette demande n'a pas de courriel de demandeur enregistré (elle a été soumise avant que ce champ existe).");
            }

            var workdayInfo = await _workday.WorkdayDemographics
                .Where(w => w.EmployeeId == employee.WorkdayEmployeeId && w.PrimaryJob == true)
                .Select(w => new { w.ManagerId, w.Manager })
                .FirstOrDefaultAsync(ct);
            if (workdayInfo is null)
            {
                throw new InvalidOperationException($"No active Workday record found for employee {employee.WorkdayEmployeeId}.");
            }

            // D365 needs an ENABLED account with a @tremblant.ca address (never the personal one). Without it the ticket is
            // still created, but ON HOLD for Tremblant IT; PositionWatcher releases it to FinApp once the account exists.
            var activeEmail = await _tremblantEmails.ResolveActiveAccountAsync(employee.WorkdayEmployeeId, ct);
            var awaitingAccount = activeEmail is null;

            var managerName = workdayInfo.Manager;
            if (!string.IsNullOrWhiteSpace(workdayInfo.ManagerId))
            {
                var manager = await _workday.WorkdayDemographics
                    .Where(w => w.EmployeeId == workdayInfo.ManagerId && w.PrimaryJob == true)
                    .Select(w => new { w.FirstName, w.PreferredFirstName, w.LastName })
                    .FirstOrDefaultAsync(ct);
                if (manager is not null)
                {
                    managerName = $"{manager.PreferredFirstName ?? manager.FirstName} {manager.LastName}";
                }
            }

            var input = new D365AccessTicketInput(
                RequesterName: requesterName,
                RequesterEmail: requesterEmail,
                EmployeeName: employee.NameSnapshot,
                EmployeeEmail: activeEmail ?? D365AccessTicketInput.PendingEmailText,
                JobTitle: approval.JobTitleEnglish,
                LegalEntity: approval.LegalEntity ?? "",
                DepartmentNumber: approval.DepartmentNumber ?? "",
                LevyEmployee: approval.LevyEmployee ?? false,
                ManagerName: managerName,
                StartDate: request.OnboardingDetail?.DateEntreePrevue,
                Roles: approval.Roles.Select(r => r.Role).ToList(),
                ApprovalLimit: approval.ApprovalLimit ?? 0,
                ApAccessDetails: approval.ApAccessDetails,
                AdditionalLegalEntities: approval.AdditionalLegalEntities,
                DefaultShippingAddress: approval.DefaultShippingAddress,
                Comments: approval.Comments,
                AccessType: approval.AccessType ?? "New Access",
                AwaitingAccount: awaitingAccount);

            var ticketId = await _tdx.CreateD365AccessTicketAsync(input, ct);
            _logger.LogInformation("Created D365 Access TDX ticket {TicketId} for request {RequestNumber}, employee {EmployeeName}", ticketId, request.RequestNumber, employee.NameSnapshot);
            await _tickets.RecordSuccessAsync(request.RequestId, TicketKind.D365Access, employee.RequestEmployeeId, ticketId.ToString(), ct);
            if (!awaitingAccount) return new TicketRetryResult(true, ticketId.ToString(), null);

            approval.AwaitingAccountSince = DateTime.UtcNow;
            await _db.SaveChangesAsync(ct);
            await TryNoteAwaitingAccountAsync(request, employee, ticketId, ct);
            var opens = request.OnboardingDetail?.DateEntreePrevue is { } arrival
                && DateOnly.FromDateTime(DateTime.Today) < AdAccountWindow.OpensOn(arrival)
                    ? $" Les TI créeront le compte à compter du {AdAccountWindow.OpensOn(arrival):yyyy-MM-dd} (48 h avant l'arrivée)."
                    : "";
            return new TicketRetryResult(true, ticketId.ToString(), null,
                "Aucun compte AD actif pour cet employé : le billet est créé EN ATTENTE (On Hold) chez TR - IT Operations. " +
                "Il sera envoyé automatiquement à FinApp dès que le compte AD sera créé (vérification chaque heure)." + opens);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to create D365 Access TDX ticket for request {RequestNumber}, employee {EmployeeName}", request.RequestNumber, employee.NameSnapshot);
            await _tickets.RecordFailureAsync(request.RequestId, TicketKind.D365Access, employee.RequestEmployeeId, ex, ct);

            var subject = $"[Cycle Emploi] Échec de création de billet TDX D365 Access — demande #{request.RequestNumber} — {employee.NameSnapshot}";
            var body =
                $"Un approbateur D365 a complété le formulaire pour la demande #{request.RequestNumber} ({request.RequestType.ToFrenchLabel()}), " +
                $"mais la création du billet TDX « D365 - Access » pour {employee.NameSnapshot} a échoué. " +
                "Le billet peut être relancé depuis Administration > Demandes (bouton Réessayer) une fois la cause corrigée — " +
                "les informations déjà saisies par l'approbateur sont conservées et ne seront pas redemandées.\n\n" +
                "== Détails de l'erreur ==\n" +
                $"Type: {ex.GetType().Name}\n" +
                $"Message: {ex.Message}\n" +
                (ex.InnerException is not null ? $"Cause interne: {ex.InnerException.Message}\n" : "") +
                $"Survenue: {DateTime.UtcNow:yyyy-MM-dd HH:mm} UTC\n";

            try
            {
                await _email.SendAsync(subject, body, ct);
            }
            catch (Exception emailEx)
            {
                _logger.LogError(emailEx, "Also failed to send the D365-Access-ticket-failure notification email for request {RequestNumber}, employee {EmployeeName}", request.RequestNumber, employee.NameSnapshot);
            }

            return new TicketRetryResult(false, null, ex.Message);
        }
    }
}
