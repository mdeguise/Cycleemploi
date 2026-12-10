// Fichier généré depuis D:\Github\Signalements 2ef0301 — ne pas modifier ici (outils\Sync-Signalements.ps1).
using System.Security.Claims;
using Microsoft.Data.SqlClient;

namespace TremblantLifecycle.Api.Signalements;

/// <summary>
/// Tout ce qui est propre à l'application qui héberge le module « Signalements » : qui peut signaler, qui administre,
/// les noms et adresses des personnes, les liens vers l'application et l'envoi des courriels (le SendGrid de l'app,
/// jamais SMTP ; la clé reste dans appsettings.Production.json du serveur). Une seule classe à écrire par application,
/// enregistrée avec <c>services.AddSignalements&lt;MonHote&gt;(...)</c>.
/// </summary>
public interface ISignalementsHote
{
    /// <summary>Nom court, en tête des sujets de courriel : « EOD », « PO Tool ».</summary>
    string NomCourt { get; }

    /// <summary>Nom complet, dans le texte des courriels et le Markdown : « Fermeture de caisse (EOD) ».</summary>
    string NomComplet { get; }

    /// <summary>Les sous-applications (SPA) qui envoient des signalements, avec leur libellé. Vide = une seule SPA :
    /// la colonne App reste vide. Sinon le code envoyé par la SPA doit être dans cette liste.</summary>
    IReadOnlyList<SousApplication> Applications => Array.Empty<SousApplication>();

    /// <summary>Où vit le code, pour « Copier pour Claude » : « repo mdeguise/EOD — backend/Api + apps/caissier + shared ».</summary>
    string DescriptionDepot(string? app);

    /// <summary>La commande qui ferme le suivi d'un signalement, rappelée à la fin du Markdown (null = l'API PUT).</summary>
    string? OutilSuivi => @".\tools\signalements.ps1";

    /// <summary>La personne peut-elle utiliser l'application (donc signaler et voir SES signalements) ?</summary>
    Task<bool> PeutSignalerAsync(ClaimsPrincipal usager, CancellationToken ct);

    /// <summary>La personne administre-t-elle les signalements (voit tout, change les statuts) ?</summary>
    Task<bool> EstAdminAsync(ClaimsPrincipal usager, CancellationToken ct);

    /// <summary>Le sAMAccountName, sans domaine. Par défaut : la partie après « DOMAINE\ » de Identity.Name.</summary>
    string Sam(ClaimsPrincipal usager)
    {
        var n = usager.Identity?.Name ?? string.Empty;
        var i = n.IndexOf('\\');
        return (i >= 0 ? n[(i + 1)..] : n).Trim();
    }

    /// <summary>Le nom affiché d'une personne (table des usagers de l'app, sinon l'annuaire) ; null = son sam.</summary>
    Task<string?> NomAsync(string sam, CancellationToken ct);

    /// <summary>L'adresse courriel d'une personne (annuaire, ou sam@tremblant.ca) ; null = aucun avis.</summary>
    Task<string?> CourrielAsync(string sam, CancellationToken ct);

    /// <summary>Option CoDemandeurs : les personnes qu'on peut ajouter comme co-demandeurs (celles qui peuvent ouvrir
    /// l'application). <paramref name="recherche"/> vide = les premières ; sinon nom ou sam contenant le texte.</summary>
    Task<IReadOnlyList<Personne>> ChercherPersonnesAsync(string? recherche, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<Personne>>(Array.Empty<Personne>());

    /// <summary>Les adresses de l'équipe qui reçoit les nouveaux signalements et les réponses des demandeurs.</summary>
    IReadOnlyList<string> CourrielsEquipe { get; }

    /// <summary>L'adresse de la SPA d'une sous-application (sans « / » final) ; null ou vide = l'adresse de la requête.
    /// <paramref name="app"/> null = l'écran de l'équipe (l'écran admin des signalements).</summary>
    string? UrlApplication(string? app);

    /// <summary>Envoie un courriel par le service de l'application (SendGrid). Ne doit jamais lever d'exception :
    /// le signalement est déjà enregistré. Retourne false si rien n'est parti.</summary>
    Task<bool> EnvoyerCourrielAsync(CourrielSignalement courriel, CancellationToken ct);

    /// <summary>Journal d'audit de l'application (facultatif).</summary>
    Task JournaliserAsync(string action, int issueId, string resume, CancellationToken ct) => Task.CompletedTask;

    /// <summary>Appelé à l'ouverture de chaque connexion SQL du module, par exemple pour dire à SQL Server qui agit
    /// (SESSION_CONTEXT lu par les déclencheurs d'audit). Facultatif.</summary>
    Task PreparerConnexionAsync(SqlConnection connexion, CancellationToken ct) => Task.CompletedTask;
}

/// <summary>Une personne (co-demandeur) : sam sans domaine et nom affiché.</summary>
public sealed record Personne(string Sam, string Nom);

/// <summary>Une SPA de l'application : code enregistré dans IssueReport.App (CAISSIER) et libellé (Caissier).</summary>
public sealed record SousApplication(string Code, string Libelle);

/// <summary>Un courriel prêt à partir : texte et HTML, sans pièce jointe.</summary>
public sealed record CourrielSignalement(IReadOnlyList<string> A, string Sujet, string Texte, string Html);
