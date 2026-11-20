namespace TremblantLifecycle.Api.Models.Dtos;

public class RequestEmployeeDto
{
    public string WorkdayEmployeeId { get; set; } = null!;
    public string NameSnapshot { get; set; } = null!;
    public string? PositionSnapshot { get; set; }
    public string? DepartementSnapshot { get; set; }
    public string? CodeEmploiSnapshot { get; set; }
    public string? TypeEmploiSnapshot { get; set; }
    public string? GestionnaireSnapshot { get; set; }

    /// <summary>Output only (set by the server): the "poste de retour" is not among the employee's regular positions.</summary>
    public bool PositionOutsideHistory { get; set; }

    /// <summary>Input and output: the manager's comment for RH when the poste de retour is « Autre » (the server keeps it
    /// only when the position really is outside the employee's history).</summary>
    public string? PositionAutreCommentaire { get; set; }
}

/// <summary>Full request shape returned by GET/POST — mirrors src/types.ts's OnboardingRequest
/// closely so the frontend's mapping stays close to a 1:1 rename rather than a real transform.
/// CommentairesRH is included ONLY when RequestAuthorizationService.CanReadConfidentialCommentAsync
/// allows it for the calling user — see RequestsController.</summary>
public class RequestDto
{
    public int RequestId { get; set; }
    public string RequestNumber { get; set; } = null!;
    public string RequestType { get; set; } = null!;
    public string Status { get; set; } = null!;
    public string DemandePar { get; set; } = null!;
    public DateTime CreatedAt { get; set; }

    public List<RequestEmployeeDto> Employees { get; set; } = [];

    // Onboarding/Réactivation
    public DateOnly? DateEntreePrevue { get; set; }
    public string? RegleDePaye { get; set; }
    public string? RegleDePayeCommentaire { get; set; }

    // Access
    public List<string> SystemesAcces { get; set; } = [];
    public string? BadgeZones { get; set; }
    public string? CodeAlarmeDetails { get; set; }
    public List<string> SystemePosHebergement { get; set; } = [];
    public string? StationnementRequis { get; set; }
    public string? JustificationAcces { get; set; }

    // Equipment
    public List<string> Equipements { get; set; } = [];
    public string? NotesEquipement { get; set; }

    /// <summary>Monthly $ allowance paid in lieu of issuing a device (e.g. cellphone) —
    /// Télécommunications section of Step4Equipment. Null = no allowance requested.</summary>
    public decimal? AllocationMensuelleEquipement { get; set; }

    /// <summary>Required (server-enforced, see RequestsController.ValidateForSubmitAsync) once
    /// AllocationMensuelleEquipement is set.</summary>
    public bool ApprouveParDirecteurEquipement { get; set; }

    // Applications
    public List<string> Applications { get; set; } = [];
    public string? AutreLogicielRequis { get; set; }

    // Offboarding
    public DateOnly? DerniereJournee { get; set; }
    public string? IndemniteVacances { get; set; }
    public string? RaisonArret { get; set; }
    public string? DetailsRaison { get; set; }
    public string? Reembaucheriez { get; set; }
    public string? CommentairesIT { get; set; }
    public string? CommentairesStationnement { get; set; }
    public string? CommentairesPuceAcces { get; set; }
    public string? CommentairesRedingote { get; set; }
    public string? DateRetourConnue { get; set; }
    public DateOnly? DateRetourTravail { get; set; }
    public string? PreavisRecu { get; set; }
    public string? MotifNonAdmissibilite { get; set; }

    /// <summary>Only populated when the caller passed the RequestAuthorizationService check —
    /// omitted entirely (not just null) from the JSON when access is denied, so its absence itself
    /// doesn't leak whether a comment exists. See RequestsController's serialization.</summary>
    public string? CommentairesRH { get; set; }
}

/// <summary>POST /api/requests body — the ENTIRE request, assembled client-side across every wizard
/// step and sent in one shot at final submission. There is no partial-save/draft state: nothing
/// touches the database until this single call, which creates the Request and submits it
/// atomically (validation failures leave no row behind at all — see RequestsController.Create).
/// Same shape as RequestDto minus server-owned fields (RequestId/RequestNumber/Status/DemandePar/
/// CreatedAt).</summary>
public class SubmitRequestDto
{
    public string RequestType { get; set; } = null!; // "Onboarding" | "Reactivation" | "Offboarding"
    public List<RequestEmployeeDto> Employees { get; set; } = [];

    /// <summary>Onboarding/Réactivation only: e-mail addresses (Workday) to copy on the confirmation e-mail.</summary>
    public List<string> CcEmails { get; set; } = [];
    public DateOnly? DateEntreePrevue { get; set; }
    public string? RegleDePaye { get; set; }
    public string? RegleDePayeCommentaire { get; set; }
    public List<string> SystemesAcces { get; set; } = [];
    public string? BadgeZones { get; set; }
    public string? CodeAlarmeDetails { get; set; }
    public List<string> SystemePosHebergement { get; set; } = [];
    public string? StationnementRequis { get; set; }
    public string? JustificationAcces { get; set; }
    public List<string> Equipements { get; set; } = [];
    public string? NotesEquipement { get; set; }
    public decimal? AllocationMensuelleEquipement { get; set; }
    public bool ApprouveParDirecteurEquipement { get; set; }
    public List<string> Applications { get; set; } = [];
    public string? AutreLogicielRequis { get; set; }
    public DateOnly? DerniereJournee { get; set; }
    public string? IndemniteVacances { get; set; }
    public string? RaisonArret { get; set; }
    public string? DetailsRaison { get; set; }
    public string? Reembaucheriez { get; set; }
    public string? CommentairesIT { get; set; }
    public string? CommentairesStationnement { get; set; }
    public string? CommentairesPuceAcces { get; set; }
    public string? CommentairesRedingote { get; set; }
    public string? DateRetourConnue { get; set; }
    public DateOnly? DateRetourTravail { get; set; }
    public string? PreavisRecu { get; set; }
    public string? MotifNonAdmissibilite { get; set; }

    /// <summary>Write-only from this DTO's perspective — the author can always write this as
    /// normal form entry; whether it can be READ BACK later is a separate check
    /// (RequestAuthorizationService), not enforced here.</summary>
    public string? CommentairesRH { get; set; }

    /// <summary>Filled in by the wizard's own "D365 et Dynaway" step when SystemesAcces includes
    /// "Accès D365" — see D365WizardDetailDto and RequestsController.Create's validation. Null for
    /// Offboarding (that step never runs) and for any Onboarding/Réactivation request that doesn't
    /// need D365 access at all.</summary>
    public D365WizardDetailDto? D365Detail { get; set; }
}

public class MeDto
{
    public string ObjectId { get; set; } = null!;
    public string DisplayName { get; set; } = null!;
    public string? Email { get; set; }
    public bool IsHr { get; set; }

    /// <summary>"Admin", "Lecteur", or null when the caller has no Administration access at all.</summary>
    public string? AdminRole { get; set; }

    /// <summary>Full Administration rights: retry ticket creation, edit ticket templates, manage app
    /// users. A Lecteur gets the Administration section read-only, so this is false for them.</summary>
    public bool IsAppAdmin { get; set; }

    /// <summary>Deprecated alias for <see cref="IsAppAdmin"/>, kept so the existing frontend guards
    /// keep working while the UI migrates to IsAppAdmin/AdminRole. Remove once nothing reads it.</summary>
    public bool IsTicketTemplateAdmin { get; set; }

    /// <summary>True if this identity has ANY D365Approver row (global or scoped to a Position
    /// Title) — gates the "Approbations D365" nav link, a DIFFERENT table from AppUsers. See
    /// D365Approver's doc comment.</summary>
    public bool IsD365Approver { get; set; }
    public bool IsD365Viewer { get; set; }
}

public class HelpUrlDto
{
    public string Url { get; set; } = null!;
}

public class CreateHelpTicketDto
{
    public string Description { get; set; } = null!;
}

public class HelpTicketResultDto
{
    public int TicketId { get; set; }
}

public class AttachmentDto
{
    public string FileName { get; set; } = null!;
    public long SizeBytes { get; set; }
}
