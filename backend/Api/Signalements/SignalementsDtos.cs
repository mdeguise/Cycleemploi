// Fichier généré depuis D:\Github\Signalements bda7dc6 — ne pas modifier ici (outils\Sync-Signalements.ps1).
namespace TremblantLifecycle.Api.Signalements;

// Les noms JSON (camelCase) sont ceux que lisent les SPA, tools\signalements.ps1 des applications et la copie
// centrale vers Le Guichet : ne pas les renommer.

public sealed record ImageDto(int ImageId, string MimeType);

/// <summary>Un document joint (PDF, Word, Excel, texte) : téléchargé, jamais affiché dans la page.</summary>
public sealed record FichierDto(int FileId, string FileName, string MimeType, int Size);

/// <summary>Un signalement. App = sous-application (null si l'application n'en a qu'une). Reference = l'objet ouvert
/// au moment du signalement (« bon de commande PoId 12 »). WorkLog = « Travaux ». Les cinq derniers champs servent à
/// la règle « à qui le tour » (SIGNALEMENTS.md §3).</summary>
public sealed record SignalementDto(
    int IssueId, DateTime CreatedUtc, string CreatedBySam, string? CreatedByName, string? App,
    string Type, string Title, string Description, string? Expected, string? Screen, string? Reference, string? Context,
    string Status, string? Resolution, string? CommitRef, DateTime? HandledUtc, string? HandledBySam, string? WorkLog,
    List<ImageDto> Images, List<FichierDto> Files,
    DateTime? LastEditedUtc, bool EditedSinceReview,
    int MessageCount, DateTime? LastMessageUtc, bool LastMessageFromTeam, bool LastMessageAsks,
    // Analyse d'impact (option AnalyseImpact, sql\06) : toujours null quand l'option n'est pas active.
    string? ImpactApport = null, string? ImpactChiffres = null, string? ImpactEcrans = null, string? ImpactVerification = null,
    DateTime? AnalyseUtc = null, string? AnalyseBySam = null,
    string? Approval = null, DateTime? ApprovalUtc = null, string? ApprovalBySam = null, string? ApprovalNote = null,
    string? VerificationDone = null,
    // Co-demandeurs (option CoDemandeurs, sql\07) : null quand l'option n'est pas active.
    List<Personne>? CoRequesters = null);

/// <summary>Un message du fil « Échange ». FromTeam = écrit par l'équipe ; Channel = APP ou EMAIL (courriel consigné).</summary>
public sealed record MessageDto(
    int MessageId, DateTime CreatedUtc, bool FromTeam, string Channel, string? AuthorSam, string? AuthorName, string Body,
    string? EmailSubject, string? EmailTo, List<FichierDto>? Files,
    // « Livraison » de l'équipe gardée dans le fil : le statut posé (A_VALIDER, FIXED, REJECTED, DUPLICATE) ; null = message ordinaire.
    string? Delivery = null);

/// <summary>Qui est connecté : sert aussi de « réveil » NTLM avant chaque envoi (une lecture légère).
/// AnalyseImpact : l'application a activé l'analyse d'impact approuvée (la SPA affiche alors ses blocs).</summary>
public sealed record MoiDto(string Sam, string? Nom, bool Admin, bool PeutSignaler, bool AnalyseImpact = false, bool CoDemandeurs = false,
    LimitesDto? Limites = null);

/// <summary>Les tailles acceptées par l'application (octets), pour que les écrans disent les mêmes que le serveur.</summary>
public sealed record LimitesDto(int Document, int Total, int FichierMessage, int Message);

public sealed record CaptureEntree(string? DataUrl);
public sealed record FichierEntree(string? FileName, string? DataUrl);

/// <summary>Nouveau signalement. PoId est accepté pour PO Tool (devient la référence « PoId N »).</summary>
public sealed record SignalementEntree(
    string? Type, string? Title, string? Description, string? Expected, string? App, string? Screen, string? Reference,
    string? Context, List<CaptureEntree>? Captures, List<FichierEntree>? Files, int? PoId = null, List<string>? CoRequesters = null);

/// <summary>Option CoDemandeurs : la liste complète voulue (les absents sont retirés).</summary>
public sealed record CoDemandeursEntree(List<string>? Sams);

/// <summary>Correction d'un signalement encore ouvert : pièces retirées (par leur id) ou ajoutées.</summary>
public sealed record ModificationEntree(
    string? Type, string? Title, string? Description, string? Expected, List<int>? RemoveAttachmentIds,
    List<CaptureEntree>? Captures, List<FichierEntree>? Files);

/// <summary>Suivi (admin). WorkLog = ce qui a été modifié dans CE suivi (ajouté, daté). VerificationDone = résultat des
/// contrôles avant / après prévus dans l'analyse d'impact (option AnalyseImpact ; vide = garder celui d'avant).</summary>
public sealed record SuiviEntree(string? Status, string? Resolution, string? CommitRef, string? WorkLog, string? VerificationDone = null);

/// <summary>Analyse d'impact (admin, option AnalyseImpact) : les quatre parties sont obligatoires.</summary>
public sealed record AnalyseEntree(string? Apport, string? Chiffres, string? Ecrans, string? Verification);

/// <summary>Décision de la personne qui a signalé sur l'analyse : APPROUVE (Compris obligatoire) ou PRECISIONS (Note obligatoire).</summary>
public sealed record ApprobationEntree(string? Decision, bool Compris, string? Note);

/// <summary>« C'est réglé » (Regle = true) ou « Ce n'est pas réglé ».</summary>
public sealed record ConfirmationEntree(bool Regle, string? Commentaire, List<FichierEntree>? Files = null);

/// <summary>Notify = aviser l'autre côté par courriel (vrai par défaut).</summary>
public sealed record MessageEntree(string? Body, bool? Notify, List<FichierEntree>? Files);

/// <summary>Un courriel envoyé ou reçu hors de l'application, consigné dans le fil (une seule fois par ExternalId).</summary>
public sealed record CourrielConsigneEntree(
    bool FromTeam, string? AuthorSam, string? AuthorName, string? Body, string? Subject, string? To, string? ExternalId, DateTime? SentUtc);
