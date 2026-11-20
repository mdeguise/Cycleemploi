using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using TremblantLifecycle.Api.Data;
using TremblantLifecycle.Api.Models.Dtos;
using TremblantLifecycle.Api.Models.Entities;
using TremblantLifecycle.Api.Services;

namespace TremblantLifecycle.Api.Controllers;

[ApiController]
[Route("api/requests")]
[Authorize]
public class RequestsController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly WorkdayContext _workday;
    private readonly RequestNumberService _requestNumbers;
    private readonly RequestAuthorizationService _authz;
    private readonly IAdDirectoryService _ad;
    private readonly IPositionHistoryService _positionHistory;
    private readonly ITicketOrchestrationService _orchestration;
    private readonly IWebHostEnvironment _env;
    private readonly ILogger<RequestsController> _logger;

    /// <summary>Systèmes junction rows store the catalog's display text directly (see
    /// AccessDetail's doc comment) — these must match src/data/catalogs.ts's ACCES_BADGE,
    /// BESOIN_CODE_ALARME and ACCES_D365 exactly.</summary>
    private const string AccesBadgeSystemeValue = "Badge d'accès aux édifices";
    private const string BesoinCodeAlarmeSystemeValue = "Besoin de code d'alarme";
    private const string AccesD365SystemeValue = "Accès D365";

    /// <summary>Employees in this Workday Pay_Group don't need to answer "Règle de paye" on the
    /// Nouvelle intégration/Réactivation step — mirrored on the frontend in
    /// src/data/catalogs.ts's PAY_GROUP_NON_UNION.</summary>
    private const string PayGroupNonUnion = "CAN Tremblant-Non Union";

    public RequestsController(
        AppDbContext db,
        WorkdayContext workday,
        RequestNumberService requestNumbers,
        RequestAuthorizationService authz,
        IAdDirectoryService ad,
        IPositionHistoryService positionHistory,
        ITicketOrchestrationService orchestration,
        IWebHostEnvironment env,
        ILogger<RequestsController> logger)
    {
        _db = db;
        _workday = workday;
        _requestNumbers = requestNumbers;
        _authz = authz;
        _ad = ad;
        _positionHistory = positionHistory;
        _orchestration = orchestration;
        _env = env;
        _logger = logger;
    }

    /// <summary>Creates AND submits a request in one atomic call — there is no partial-save/draft
    /// state. The wizard collects everything client-side across its steps and only calls the
    /// server once, at final submission. Server-side validation (ValidateForSubmitAsync) runs
    /// BEFORE anything is added to the DbContext, so a validation failure leaves no row behind at
    /// all — unlike the old Create-then-PUT-then-Submit flow, a failed attempt here is invisible to
    /// everyone, including the requester's own abandoned browser tab.</summary>
    [HttpPost]
    public async Task<ActionResult<RequestDto>> Create(SubmitRequestDto dto, CancellationToken ct)
    {
        if (!Enum.TryParse<RequestType>(dto.RequestType, out var requestType))
        {
            return BadRequest($"Unknown requestType '{dto.RequestType}'.");
        }

        var now = DateTime.UtcNow;
        var requester = _ad.GetUserInfo(User.GetSamAccountName());
        var request = new Request
        {
            RequestType = requestType,
            Status = RequestStatus.Soumise,
            CreatedByObjectId = User.GetObjectId(),
            CreatedByDisplayName = requester.DisplayName ?? User.GetObjectId(),
            CreatedAt = now,
            UpdatedAt = now
        };

        request.Employees = dto.Employees.Select((e, i) => new RequestEmployee
        {
            WorkdayEmployeeId = e.WorkdayEmployeeId,
            NameSnapshot = e.NameSnapshot,
            PositionSnapshot = e.PositionSnapshot,
            DepartementSnapshot = e.DepartementSnapshot,
            CodeEmploiSnapshot = e.CodeEmploiSnapshot,
            TypeEmploiSnapshot = e.TypeEmploiSnapshot,
            GestionnaireSnapshot = e.GestionnaireSnapshot,
            IsPrimary = i == 0
        }).ToList();

        if (requestType == RequestType.Reactivation)
        {
            // Workday often still shows the OLD primary position at this point (RH corrects it afterwards).
            // Remember what it showed (read here, never trusted from the browser) so the tickets can say when the
            // manager asked for a different "poste de retour", and so PositionWatchService can follow the change.
            foreach (var emp in request.Employees)
            {
                var wdTitle = await _workday.WorkdayDemographics.AsNoTracking()
                    .Where(w => w.EmployeeId == emp.WorkdayEmployeeId && w.PrimaryJob == true)
                    .Select(w => w.PositionTitle).FirstOrDefaultAsync(ct);
                emp.PositionWorkdayAtSubmit = wdTitle;
                emp.PositionLastFollowed = wdTitle;

                // A "poste de retour" that is neither what Workday shows nor a position the employee has held (their
                // history, as WebShowMe shows it) is « Autre »: RH must approve the request before any account is
                // created, and the tickets say so. Decided here from the server's own data, never from the browser.
                // The title itself is free text: one Workday does not know yet (a new position) is accepted as typed.
                var chosen = emp.PositionSnapshot?.Trim();
                if (!string.IsNullOrEmpty(chosen) && !string.Equals(chosen, wdTitle?.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    var history = await _positionHistory.GetAsync(emp.WorkdayEmployeeId, ct);
                    emp.PositionOutsideHistory = !history.Any(h => string.Equals(h.Poste, chosen, StringComparison.OrdinalIgnoreCase));
                }
                // The manager's comment about an « Autre » position only means something when it really is one.
                var comment = dto.Employees.FirstOrDefault(d => d.WorkdayEmployeeId == emp.WorkdayEmployeeId)?.PositionAutreCommentaire?.Trim();
                emp.PositionAutreCommentaire = emp.PositionOutsideHistory && !string.IsNullOrEmpty(comment)
                    ? (comment.Length > 2000 ? comment[..2000] : comment)
                    : null;
            }
        }

        if (requestType is RequestType.Onboarding or RequestType.Reactivation)
        {
            request.OnboardingDetail = new OnboardingDetail
            {
                DateEntreePrevue = dto.DateEntreePrevue,
                RegleDePaye = dto.RegleDePaye,
                RegleDePayeCommentaire = dto.RegleDePayeCommentaire,
                CommentairesIT = dto.CommentairesIT,
                CommentairesStationnement = dto.CommentairesStationnement,
                CommentairesPuceAcces = dto.CommentairesPuceAcces,
                CommentairesRedingote = dto.CommentairesRedingote
            };

            if (dto.CommentairesRH is not null)
            {
                request.OnboardingConfidentialComment = new OnboardingConfidentialComment
                {
                    CommentaireRH = dto.CommentairesRH,
                    UpdatedAt = now,
                    UpdatedByObjectId = User.GetObjectId()
                };
            }
        }

        request.AccessDetail = new AccessDetail
        {
            BadgeZones = dto.BadgeZones,
            CodeAlarmeDetails = dto.CodeAlarmeDetails,
            Justification = dto.JustificationAcces,
            Stationnement = dto.StationnementRequis,
            Systemes = dto.SystemesAcces.Distinct().Select(v => new RequestAccessSysteme { Value = v }).ToList(),
            PosHebergement = dto.SystemePosHebergement.Distinct().Select(v => new RequestAccessPos { Value = v }).ToList()
        };

        request.EquipmentDetail = new EquipmentDetail
        {
            Notes = dto.NotesEquipement,
            AllocationMensuelle = dto.AllocationMensuelleEquipement,
            ApprouveParDirecteur = dto.ApprouveParDirecteurEquipement,
            Equipements = dto.Equipements.Distinct().Select(v => new RequestEquipment { Value = v }).ToList()
        };

        request.ApplicationsDetail = new ApplicationsDetail
        {
            AutreLogiciel = dto.AutreLogicielRequis,
            Applications = dto.Applications.Distinct().Select(v => new RequestApplication { Value = v }).ToList()
        };

        if (requestType == RequestType.Offboarding)
        {
            request.OffboardingDetail = new OffboardingDetail
            {
                DerniereJournee = dto.DerniereJournee,
                IndemniteVacances = dto.IndemniteVacances,
                RaisonArret = dto.RaisonArret,
                DetailsRaison = dto.DetailsRaison,
                Reembaucheriez = dto.Reembaucheriez,
                CommentairesIT = dto.CommentairesIT,
                CommentairesStationnement = dto.CommentairesStationnement,
                CommentairesPuceAcces = dto.CommentairesPuceAcces,
                CommentairesRedingote = dto.CommentairesRedingote,
                DateRetourConnue = dto.DateRetourConnue,
                DateRetourTravail = dto.DateRetourTravail,
                PreavisRecu = dto.PreavisRecu,
                MotifNonAdmissibilite = dto.MotifNonAdmissibilite
            };

            if (dto.CommentairesRH is not null)
            {
                request.ConfidentialComment = new OffboardingConfidentialComment
                {
                    CommentaireRH = dto.CommentairesRH,
                    UpdatedAt = now,
                    UpdatedByObjectId = User.GetObjectId()
                };
            }
        }

        // Server-side re-validation mirroring WizardContext.validateStep on the frontend — client
        // validation must never be trusted alone. Runs before the entity ever touches _db, so a
        // failure here leaves nothing behind.
        var errors = await ValidateForSubmitAsync(request, dto, requester, ct);
        if (errors.Count > 0)
        {
            return BadRequest(new { errors });
        }

        // Every downstream ticket integration below is awaited sequentially (Freshdesk, TDX, D365
        // badge, confirmation email — several real network calls), so this whole request can easily
        // take much longer than a requester expects from a "Soumettre" click. A requester who thinks
        // it hung/failed and clicks again (or reloads and refills the form) produces a second,
        // otherwise-identical Request row — this happened for real with INT-2026-00090/00091 (same
        // employee, 49 seconds apart, same requester). Block an exact repeat (same requester, same
        // request type, same set of employees) submitted in the last 5 minutes rather than silently
        // creating a duplicate and duplicate downstream tickets.
        var duplicateWindowStart = now.AddMinutes(-5);
        var candidateEmployeeIds = request.Employees.Select(e => e.WorkdayEmployeeId).OrderBy(id => id).ToList();
        var recentOwnRequests = await _db.Requests.AsNoTracking()
            .Include(r => r.Employees)
            .Where(r => r.RequestType == requestType && r.CreatedByObjectId == request.CreatedByObjectId && r.CreatedAt >= duplicateWindowStart)
            .ToListAsync(ct);
        var duplicate = recentOwnRequests.FirstOrDefault(r =>
            r.Employees.Select(e => e.WorkdayEmployeeId).OrderBy(id => id).SequenceEqual(candidateEmployeeIds));
        if (duplicate is not null)
        {
            return Conflict(new
            {
                error = $"Une demande identique a déjà été soumise il y a moins de 5 minutes (#{duplicate.RequestNumber}). " +
                    "Vérifiez vos courriels avant de soumettre à nouveau — si ce n'est pas une erreur, réessayez dans quelques minutes."
            });
        }

        // People copied on the confirmation e-mail (a manager covering during the requester's absence). Only for an
        // embauche / réactivation, only real Workday addresses (the server never mails an address typed by hand),
        // never the requester again, at most 5.
        if (requestType is RequestType.Onboarding or RequestType.Reactivation && dto.CcEmails.Count > 0)
        {
            var wanted = dto.CcEmails
                .Where(e => !string.IsNullOrWhiteSpace(e))
                .Select(e => e.Trim().ToLowerInvariant())
                .Where(e => !string.Equals(e, requester.Email?.Trim(), StringComparison.OrdinalIgnoreCase))
                .Distinct()
                .ToList();
            if (wanted.Count > 5) return BadRequest("Vous pouvez mettre au plus 5 personnes en copie.");
            var known = await _workday.WorkdayDemographics.AsNoTracking()
                .Where(w => (w.WorkEmail != null && wanted.Contains(w.WorkEmail.ToLower())) || (w.Email != null && wanted.Contains(w.Email.ToLower())))
                .Select(w => (w.WorkEmail ?? w.Email)!.ToLower())
                .ToListAsync(ct);
            var unknown = wanted.Where(e => !known.Contains(e)).ToList();
            if (unknown.Count > 0) return BadRequest($"Adresse(s) en copie introuvable(s) dans Workday : {string.Join(", ", unknown)}.");
            request.NotificationCc = wanted.Count == 0 ? null : string.Join(';', wanted);
        }

        request.RequestNumber = await _requestNumbers.GenerateAsync(requestType, ct);
        request.SubmittedAt = now;

        // Captured now, while the caller IS the requester. Every downstream ticket is raised under
        // this address (in Freshdesk it drives the reply thread), and a retry is performed by an
        // administrator — so re-deriving it from the caller later would misattribute the ticket.
        request.RequesterEmail = requester.Email;

        _db.Requests.Add(request);
        await _db.SaveChangesAsync(ct);

        // Best-effort: the submission has already succeeded and is committed by this point.
        // Downstream ticket-system integrations (Freshdesk now, TDX later) must never be able to
        // fail a submission the requester already completed — a failure here notifies IT support by
        // email instead, so a ticket can be created manually. Freshdesk runs first so its ticket id
        // (if it succeeded) can be included in the D365 webhook payload for cross-referencing.
        await _orchestration.RunAllAsync(request, requester, dto.D365Detail, ct);

        return Ok(MapToDto(request));
    }

    [HttpGet("{id:int}")]
    public async Task<ActionResult<RequestDto>> Get(int id, CancellationToken ct) => await GetInternal(id, ct);

    private async Task<ActionResult<RequestDto>> GetInternal(int id, CancellationToken ct)
    {
        var request = await LoadFullRequestAsync(id, ct);
        if (request is null) return NotFound();

        var dto = MapToDto(request);

        // RH comment is loaded separately and only attached to the DTO if the authorization check
        // passes — never inferred from the presence of OffboardingConfidentialComment/
        // OnboardingConfidentialComment alone. A request only ever has one of the two.
        if (_authz.CanReadConfidentialComment(request, User.GetObjectId()))
        {
            dto.CommentairesRH = request.ConfidentialComment?.CommentaireRH ?? request.OnboardingConfidentialComment?.CommentaireRH;
        }

        return Ok(dto);
    }

    /// <summary>Uploads "Documents justificatifs" for an already-submitted request — a follow-up
    /// call from the wizard right after Create returns, never part of the atomic submit itself (see
    /// Create's doc comment on why nothing else is partial-save). Best-effort from here on: files
    /// are saved and recorded regardless of whether the Freshdesk/email follow-up succeeds — see
    /// NotifyAttachmentsUploadedAsync.</summary>
    [HttpPost("{id:int}/attachments")]
    [RequestSizeLimit(25_000_000)]
    public async Task<ActionResult<List<AttachmentDto>>> UploadAttachments(int id, List<IFormFile> files, CancellationToken ct)
    {
        var request = await _db.Requests.Include(r => r.Employees).FirstOrDefaultAsync(r => r.RequestId == id, ct);
        if (request is null) return NotFound();
        if (request.CreatedByObjectId != User.GetObjectId()) return Forbid();
        if (files.Count == 0) return BadRequest("Aucun fichier fourni.");

        // App_Data needs BUILTIN\IIS_IUSRS granted Modify on vm-trm-live (not there by default —
        // confirmed via a real UnauthorizedAccessException the first time this endpoint ran; see
        // powerapp_canvas_build_state.md).
        var dir = Path.Combine(_env.ContentRootPath, "App_Data", "attachments", id.ToString());
        Directory.CreateDirectory(dir);

        var saved = new List<Attachment>();
        foreach (var file in files)
        {
            var safeName = Path.GetFileName(file.FileName);
            var storagePath = Path.Combine(dir, $"{Guid.NewGuid()}_{safeName}");
            await using (var stream = System.IO.File.Create(storagePath))
            {
                await file.CopyToAsync(stream, ct);
            }

            var attachment = new Attachment
            {
                RequestId = id,
                FileName = safeName,
                ContentType = string.IsNullOrWhiteSpace(file.ContentType) ? "application/octet-stream" : file.ContentType,
                SizeBytes = file.Length,
                StoragePath = storagePath,
                UploadedAt = DateTime.UtcNow,
                UploadedByObjectId = User.GetObjectId()
            };
            _db.Attachments.Add(attachment);
            saved.Add(attachment);
        }

        await _db.SaveChangesAsync(ct);

        await _orchestration.NotifyAttachmentsUploadedAsync(request, saved, ct);

        return Ok(saved.Select(a => new AttachmentDto { FileName = a.FileName, SizeBytes = a.SizeBytes }).ToList());
    }

    private async Task<List<string>> ValidateForSubmitAsync(Request request, SubmitRequestDto dto, AdUserInfo requester, CancellationToken ct)
    {
        var errors = new List<string>();

        if (request.Employees.Count == 0)
        {
            errors.Add("At least one employee is required.");
        }

        // Mirrors D365AccessApprovalsController.SubmitAdHoc's own validation — the wizard's "D365 et
        // Dynaway" step is a second entry point into the exact same D365AccessApproval fields, so it
        // must be gated by the exact same rules. The frontend only ever shows the matching catalogs,
        // but a client can submit whatever it wants — this is the actual control, not the dropdowns.
        if (dto.SystemesAcces.Contains(AccesD365SystemeValue))
        {
            if (dto.D365Detail is null)
            {
                errors.Add("D365Detail is required when Accès D365 is selected.");
            }
            else
            {
                if (!D365AccessApprovalsController.AllowedAccessTypes.Contains(dto.D365Detail.AccessType))
                {
                    errors.Add("Le type d'accès D365 est requis.");
                }
                if (string.IsNullOrWhiteSpace(dto.D365Detail.JobTitleEnglish))
                {
                    errors.Add("Le titre du poste (anglais) est requis pour l'accès D365.");
                }
                var invalidRoles = dto.D365Detail.Roles.Except(TdxD365RoleCheckboxes.All).ToList();
                if (invalidRoles.Count > 0)
                {
                    errors.Add($"Rôle(s) D365 inconnu(s) : {string.Join(", ", invalidRoles)}");
                }
                var allowedLimits = !string.IsNullOrWhiteSpace(requester.Email) &&
                    D365AccessApprovalsController.ElevatedApprovalLimitEmails.Contains(requester.Email, StringComparer.OrdinalIgnoreCase)
                    ? D365AccessApprovalsController.ElevatedApprovalLimits
                    : D365AccessApprovalsController.StandardApprovalLimits;
                if (!allowedLimits.Contains(dto.D365Detail.ApprovalLimit))
                {
                    errors.Add($"Limite d'approbation D365 invalide : {dto.D365Detail.ApprovalLimit} $.");
                }
            }
        }

        if (dto.AllocationMensuelleEquipement is > 0 && !dto.ApprouveParDirecteurEquipement)
        {
            errors.Add("L'approbation du directeur ou de la directrice du département est requise pour une allocation d'équipement.");
        }

        if (request.RequestType is RequestType.Onboarding or RequestType.Reactivation)
        {
            if (request.OnboardingDetail is null || request.OnboardingDetail.DateEntreePrevue == default)
            {
                errors.Add("DateEntreePrevue is required.");
            }

            // Not required for CAN Tremblant-Non Union employees (see PayGroupNonUnion) — looked
            // up live rather than trusting a client-supplied flag, same reasoning as every other
            // check here: client validation must never be trusted alone.
            var primaryEmployee = request.Employees.FirstOrDefault(e => e.IsPrimary) ?? request.Employees.FirstOrDefault();
            var payGroup = primaryEmployee is null
                ? null
                : await _workday.WorkdayDemographics
                    .Where(w => w.EmployeeId == primaryEmployee.WorkdayEmployeeId && w.PrimaryJob == true)
                    .Select(w => w.PayGroup)
                    .FirstOrDefaultAsync(ct);
            var regleDePayeRequired = payGroup != PayGroupNonUnion;

            if (regleDePayeRequired && string.IsNullOrWhiteSpace(request.OnboardingDetail?.RegleDePaye))
            {
                errors.Add("RegleDePaye is required.");
            }
            else if (request.OnboardingDetail?.RegleDePaye == "AUTRES – Précisez le quart de travail" &&
                     string.IsNullOrWhiteSpace(request.OnboardingDetail.RegleDePayeCommentaire))
            {
                errors.Add("RegleDePayeCommentaire is required when RegleDePaye is 'AUTRES...'.");
            }
        }

        if (request.RequestType == RequestType.Offboarding)
        {
            var d = request.OffboardingDetail;
            if (d is null || d.DerniereJournee == default) errors.Add("DerniereJournee is required.");
            if (string.IsNullOrWhiteSpace(d?.IndemniteVacances)) errors.Add("IndemniteVacances is required.");
            if (string.IsNullOrWhiteSpace(d?.RaisonArret)) errors.Add("RaisonArret is required.");
            if (string.IsNullOrWhiteSpace(d?.DetailsRaison)) errors.Add("DetailsRaison is required.");
            if (string.IsNullOrWhiteSpace(d?.Reembaucheriez)) errors.Add("Reembaucheriez is required.");
        }

        return errors;
    }

    private async Task<Request?> LoadFullRequestAsync(int id, CancellationToken ct) =>
        await _db.Requests
            .Include(r => r.Employees)
            .Include(r => r.OnboardingDetail)
            .Include(r => r.AccessDetail).ThenInclude(a => a!.Systemes)
            .Include(r => r.AccessDetail).ThenInclude(a => a!.PosHebergement)
            .Include(r => r.EquipmentDetail).ThenInclude(e => e!.Equipements)
            .Include(r => r.ApplicationsDetail).ThenInclude(a => a!.Applications)
            .Include(r => r.OffboardingDetail)
            .Include(r => r.ConfidentialComment)
            .Include(r => r.OnboardingConfidentialComment)
            .FirstOrDefaultAsync(r => r.RequestId == id, ct);

    private static RequestDto MapToDto(Request r) => RequestMapper.ToDto(r);
}
