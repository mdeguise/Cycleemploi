// Fichier généré depuis D:\Github\Signalements 45061ee — ne pas modifier ici (outils\Sync-Signalements.ps1).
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
    int MessageCount, DateTime? LastMessageUtc, bool LastMessageFromTeam, bool LastMessageAsks);

/// <summary>Un message du fil « Échange ». FromTeam = écrit par l'équipe ; Channel = APP ou EMAIL (courriel consigné).</summary>
public sealed record MessageDto(
    int MessageId, DateTime CreatedUtc, bool FromTeam, string Channel, string? AuthorSam, string? AuthorName, string Body,
    string? EmailSubject, string? EmailTo, List<FichierDto>? Files);

/// <summary>Qui est connecté : sert aussi de « réveil » NTLM avant chaque envoi (une lecture légère).</summary>
public sealed record MoiDto(string Sam, string? Nom, bool Admin, bool PeutSignaler);

public sealed record CaptureEntree(string? DataUrl);
public sealed record FichierEntree(string? FileName, string? DataUrl);

/// <summary>Nouveau signalement. PoId est accepté pour PO Tool (devient la référence « PoId N »).</summary>
public sealed record SignalementEntree(
    string? Type, string? Title, string? Description, string? Expected, string? App, string? Screen, string? Reference,
    string? Context, List<CaptureEntree>? Captures, List<FichierEntree>? Files, int? PoId = null);

/// <summary>Correction d'un signalement encore ouvert : pièces retirées (par leur id) ou ajoutées.</summary>
public sealed record ModificationEntree(
    string? Type, string? Title, string? Description, string? Expected, List<int>? RemoveAttachmentIds,
    List<CaptureEntree>? Captures, List<FichierEntree>? Files);

/// <summary>Suivi (admin). WorkLog = ce qui a été modifié dans CE suivi (ajouté, daté).</summary>
public sealed record SuiviEntree(string? Status, string? Resolution, string? CommitRef, string? WorkLog);

/// <summary>« C'est réglé » (Regle = true) ou « Ce n'est pas réglé ».</summary>
public sealed record ConfirmationEntree(bool Regle, string? Commentaire);

/// <summary>Notify = aviser l'autre côté par courriel (vrai par défaut).</summary>
public sealed record MessageEntree(string? Body, bool? Notify, List<FichierEntree>? Files);

/// <summary>Un courriel envoyé ou reçu hors de l'application, consigné dans le fil (une seule fois par ExternalId).</summary>
public sealed record CourrielConsigneEntree(
    bool FromTeam, string? AuthorSam, string? AuthorName, string? Body, string? Subject, string? To, string? ExternalId, DateTime? SentUtc);
