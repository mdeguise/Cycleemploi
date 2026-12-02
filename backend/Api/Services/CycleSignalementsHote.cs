using System.Security.Claims;
using Microsoft.Extensions.Options;
using TremblantLifecycle.Api.Signalements;

namespace TremblantLifecycle.Api.Services;

/// <summary>Section « Issues » : qui est avisé des signalements (MailTo, séparées par ;) et l'adresse de la SPA pour les
/// liens des courriels (AppUrl ; la SPA et l'API sont deux sites IIS).</summary>
public class IssuesOptions
{
    public string MailTo { get; set; } = "";
    public string AppUrl { get; set; } = "";
}

/// <summary>
/// Ce qui est propre à Cycle Emploi pour le module « Signalements » (copié dans backend/Api/Signalements, voir
/// signalements.app.json) : une seule SPA ; toute personne connectée (Windows) signale et voit ses signalements, le rôle
/// Admin de dbo.AppUsers (IAppUserService, administrateurs d'amorçage compris) administre — comme l'ancien
/// IssueReportsController ; le sam en minuscules (AppUserService.Normalize, la forme déjà en base) ; le nom et l'adresse
/// de l'annuaire ; les adresses Issues:MailTo et Issues:AppUrl ; le SendGrid de l'application
/// (IEmailNotificationService, clé seulement dans appsettings.Production.json du serveur).
/// Les tables restent au pluriel (dbo.IssueReports, dbo.IssueReportImages) : Program.cs donne ces noms au module.
/// </summary>
public sealed class CycleSignalementsHote : ISignalementsHote
{
    private readonly IAppUserService _appUsers;
    private readonly IAdDirectoryService _ad;
    private readonly IEmailNotificationService _mail;
    private readonly IssuesOptions _issues;
    private readonly ILogger<CycleSignalementsHote> _log;

    public CycleSignalementsHote(IAppUserService appUsers, IAdDirectoryService ad, IEmailNotificationService mail,
        IOptions<IssuesOptions> issues, ILogger<CycleSignalementsHote> log)
    {
        _appUsers = appUsers; _ad = ad; _mail = mail; _issues = issues.Value; _log = log;
    }

    public string NomCourt => "Cycle Emploi";
    public string NomComplet => "Cycle Emploi (embauche, réactivation et avis d'arrêt de travail)";

    public string DescriptionDepot(string? app) => "repo mdeguise/PowerApp — backend/Api + src ; API vm-trm-live:8091, écran :8090 (cycleemploi)";

    // Toute personne connectée, comme avant (la politique par défaut de l'API exige déjà une identité Windows).
    public Task<bool> PeutSignalerAsync(ClaimsPrincipal usager, CancellationToken ct) =>
        Task.FromResult(usager.Identity?.IsAuthenticated == true);

    public Task<bool> EstAdminAsync(ClaimsPrincipal usager, CancellationToken ct) =>
        usager.Identity?.IsAuthenticated == true ? _appUsers.IsAdminAsync(usager.Identity.Name, ct) : Task.FromResult(false);

    /// <summary>« mdeguise » : sans domaine, en minuscules — la forme des signalements déjà en base.</summary>
    public string Sam(ClaimsPrincipal usager) => AppUserService.Normalize(usager.Identity?.Name);

    public Task<string?> NomAsync(string sam, CancellationToken ct)
    {
        try { return Task.FromResult(_ad.GetUserInfo(sam).DisplayName is { Length: > 0 } n ? n : null); }
        catch { return Task.FromResult<string?>(null); }
    }

    public Task<string?> CourrielAsync(string sam, CancellationToken ct)
    {
        try { return Task.FromResult(_ad.GetUserInfo(sam).Email is { Length: > 0 } c ? c : null); }
        catch { return Task.FromResult<string?>(null); }
    }

    public IReadOnlyList<string> CourrielsEquipe =>
        (_issues.MailTo ?? string.Empty).Split(new[] { ';', ',' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>Une seule SPA (Issues:AppUrl, http://cycleemploi) ; l'écran de l'équipe y est aussi (/admin/issues).</summary>
    public string? UrlApplication(string? app) => _issues.AppUrl;

    public async Task<bool> EnvoyerCourrielAsync(CourrielSignalement c, CancellationToken ct)
    {
        try
        {
            await _mail.SendAsync(c.Sujet, c.Texte, c.Html, c.A, ct);
            return true;
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "Signalements : le courriel « {Sujet} » n'est pas parti.", c.Sujet);
            return false;
        }
    }
}
