// Fichier généré depuis D:\Github\Signalements 2ef0301 — ne pas modifier ici (outils\Sync-Signalements.ps1).
using Microsoft.Extensions.DependencyInjection;

namespace TremblantLifecycle.Api.Signalements;

/// <summary>Réglages du module. Seule la chaîne de connexion est obligatoire ; les limites suivent le processus commun
/// (vm-trm-live-infra\SIGNALEMENTS.md) et restent sous la limite de requête d'IIS (30 Mo, base64 compris).</summary>
public sealed class SignalementsOptions
{
    /// <summary>La base de l'application (celle qui porte dbo.IssueReport).</summary>
    public string ChaineConnexion { get; set; } = string.Empty;

    // Où sont les tables, quand l'application ne suit pas le nom par défaut (dbo, singulier). Mêmes valeurs que la
    // section « base » de signalements.app.json, qui fait la même substitution dans les scripts sql copiés.
    // Ex. Prévision : Schema = "Prevision" (base EXACT) ; Montagnard, Cycle Emploi : TableSignalement = "IssueReports",
    // TableImage = "IssueReportImages". Les tables ne sont jamais renommées (la copie vers Le Guichet lit les deux formes).
    public string Schema { get; set; } = "dbo";
    public string TableSignalement { get; set; } = "IssueReport";
    public string TableImage { get; set; } = "IssueReportImage";
    public string TableMessage { get; set; } = "IssueReportMessage";
    public string TableFichierMessage { get; set; } = "IssueReportMessageFile";

    /// <summary>Analyse d'impact approuvée avant de modifier (SIGNALEMENTS.md §5.2 ; GDR) : l'équipe rédige l'analyse
    /// (apport, chiffres, écrans, vérification prévue), la personne qui a signalé l'approuve ou demande des précisions ;
    /// « En cours », « À valider » et « Corrigé » sont refusés tant qu'elle n'est pas approuvée (sauf les questions), et
    /// « À valider » / « Corrigé » exigent la vérification faite. Exige sql\06 ; faux par défaut (rien ne change).</summary>
    public bool AnalyseImpact { get; set; }

    /// <summary>Co-demandeurs (PO Tool #161) : la personne qui signale (ou l'équipe) ajoute des personnes qui reçoivent les mêmes
    /// courriels, voient l'échange, répondent et peuvent cliquer « C'est réglé » (le premier clic vaut pour tous). La liste des
    /// personnes vient de ISignalementsHote.ChercherPersonnesAsync. Exige sql\07 ; faux par défaut (rien ne change).</summary>
    public bool CoDemandeurs { get; set; }

    /// <summary>Les comptes (SamAccountName) de l'équipe qui corrige (PO Tool #188). Vide (défaut) : tout administrateur qui
    /// n'a pas signalé écrit « du côté de l'équipe ». Rempli : seuls ces comptes sont l'équipe — un autre administrateur
    /// qui répond sur le signalement d'un collègue compte comme un demandeur, et sa réponse reste « à traiter ».</summary>
    public List<string> Equipe { get; set; } = new();

    // Signalement : 4 captures de 4 Mo ; 3 documents de 5 Mo ; 15 Mo au total.
    public int MaxCaptures { get; set; } = 4;
    public int MaxOctetsCapture { get; set; } = 4 * 1024 * 1024;
    public int MaxDocuments { get; set; } = 3;
    public int MaxOctetsDocument { get; set; } = 5 * 1024 * 1024;
    public int MaxOctetsTotal { get; set; } = 15 * 1024 * 1024;

    // Échange : 5 fichiers de 10 Mo par message, 20 Mo au total.
    public int MaxFichiersMessage { get; set; } = 5;
    public int MaxOctetsFichierMessage { get; set; } = 10 * 1024 * 1024;
    public int MaxOctetsMessage { get; set; } = 20 * 1024 * 1024;
}

/// <summary>Remplace dans une requête les noms par défaut (dbo.IssueReport, dbo.IssueReportImage, dbo.IssueReportMessage,
/// dbo.IssueReportMessageFile) par ceux de l'application. Rien ne change quand l'application garde les noms par défaut.</summary>
public static class NomsTables
{
    private static readonly System.Text.RegularExpressions.Regex Motif =
        new(@"\bdbo\.(IssueReportCoRequester|IssueReportMessageFile|IssueReportMessage|IssueReportImage|IssueReport)\b", System.Text.RegularExpressions.RegexOptions.Compiled);

    public static bool ParDefaut(SignalementsOptions o) =>
        o.Schema == "dbo" && o.TableSignalement == "IssueReport" && o.TableImage == "IssueReportImage"
        && o.TableMessage == "IssueReportMessage" && o.TableFichierMessage == "IssueReportMessageFile";

    /// <summary>Le nom complet d'une table du module, entre crochets (« [Prevision].[IssueReport] »).</summary>
    public static string Complet(SignalementsOptions o, string table) => $"[{o.Schema}].[{Table(o, table)}]";

    public static string Table(SignalementsOptions o, string table) => table switch
    {
        "IssueReport" => o.TableSignalement,
        "IssueReportImage" => o.TableImage,
        "IssueReportMessage" => o.TableMessage,
        "IssueReportMessageFile" => o.TableFichierMessage,
        "IssueReportCoRequester" => "IssueReportCoRequester",
        _ => throw new ArgumentOutOfRangeException(nameof(table)),
    };

    public static string Appliquer(SignalementsOptions o, string sql) =>
        ParDefaut(o) ? sql : Motif.Replace(sql, m => Complet(o, m.Groups[1].Value));
}

public static class SignalementsExtensions
{
    /// <summary>Enregistre le module : l'adaptateur de l'application (<typeparamref name="THote"/>), l'accès aux données et
    /// les courriels. Le contrôleur <c>/api/issues</c> est trouvé par <c>AddControllers()</c> / <c>MapControllers()</c>
    /// puisque le code du module est copié dans l'assemblage de l'application.</summary>
    public static IServiceCollection AddSignalements<THote>(this IServiceCollection services, Action<SignalementsOptions> configurer)
        where THote : class, ISignalementsHote
    {
        var o = new SignalementsOptions();
        configurer(o);
        if (string.IsNullOrWhiteSpace(o.ChaineConnexion))
            throw new InvalidOperationException("Signalements : la chaîne de connexion de la base de l'application est obligatoire.");
        foreach (var nom in new[] { o.Schema, o.TableSignalement, o.TableImage, o.TableMessage, o.TableFichierMessage })
            if (string.IsNullOrEmpty(nom) || !System.Text.RegularExpressions.Regex.IsMatch(nom, "^[A-Za-z_][A-Za-z0-9_]{0,127}$"))
                throw new InvalidOperationException($"Signalements : nom de schéma ou de table invalide « {nom} ».");
        services.AddSingleton(o);
        services.AddScoped<ISignalementsHote, THote>();
        services.AddScoped<DepotSignalements>();
        services.AddScoped<CourrielsSignalements>();
        return services;
    }
}
