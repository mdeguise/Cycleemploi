// Fichier généré depuis D:\Github\Signalements 837cb4d — ne pas modifier ici (outils\Sync-Signalements.ps1).
using System.Net;
using Microsoft.Extensions.Logging;

namespace TremblantLifecycle.Api.Signalements;

/// <summary>
/// Les avis par courriel, envoyés par le service de l'application (ISignalementsHote.EnvoyerCourrielAsync → SendGrid).
/// Meilleur effort : le signalement ou le message est déjà enregistré ; un échec est inscrit au journal, jamais montré.
/// Consigne de Marc (2026-11-10) : la réponse se fait DANS le signalement. Tout courriel au demandeur commence par
/// l'encadré « ⚠ NE RÉPONDEZ PAS À CE COURRIEL » et porte le lien direct vers SON signalement.
/// </summary>
public sealed class CourrielsSignalements
{
    private readonly ISignalementsHote _hote;
    private readonly ILogger<CourrielsSignalements> _log;

    public CourrielsSignalements(ISignalementsHote hote, ILogger<CourrielsSignalements> log) { _hote = hote; _log = log; }

    public static string NePasRepondreTexte(string lien) =>
        "============================================================\n"
        + "⚠ NE RÉPONDEZ PAS À CE COURRIEL : votre réponse ne serait pas gardée avec le signalement.\n"
        + $"Répondez dans l'application, dans le signalement : {lien}\n"
        + "============================================================\n\n";

    public static string NePasRepondreHtml(string lien) =>
        "<div style=\"margin:0 0 1em;padding:.75em 1em;border:2px solid #b45309;background:#fff7ed;color:#7c2d12;font-weight:600\">"
        + "⚠ NE RÉPONDEZ PAS À CE COURRIEL : votre réponse ne serait pas gardée avec le signalement.<br>"
        + $"<a href=\"{E(lien)}\" style=\"color:#7c2d12\">Répondez dans l'application, dans le signalement</a>.</div>";

    private static string E(string? v) => WebUtility.HtmlEncode(v ?? string.Empty).Replace("\n", "<br>");
    private const string Debut = "<div style=\"font-family:Segoe UI,Arial,sans-serif;font-size:14px;color:#1c2333\">";
    private const string Citation = "<blockquote style=\"margin:0 0 1em;padding:.5em 1em;border-left:3px solid #2f4f8f;background:#f6f8fc\">";

    private string AppLibelle(string? app) =>
        app is null ? string.Empty : _hote.Applications.FirstOrDefault(a => string.Equals(a.Code, app, StringComparison.OrdinalIgnoreCase))?.Libelle ?? app;

    private string Ou(SignalementDto s) => AppLibelle(s.App) is { Length: > 0 } l ? $"{_hote.NomComplet} — {l}" : _hote.NomComplet;

    /// <summary>Nouveau signalement (ou modifié par son auteur) : à l'équipe.</summary>
    public async Task NouveauAsync(SignalementDto s, string lienEquipe, bool modifie, CancellationToken ct)
    {
        var a = _hote.CourrielsEquipe;
        if (a.Count == 0) return;
        var qui = s.CreatedByName ?? s.CreatedBySam;
        var app = AppLibelle(s.App);
        var sujet = $"{_hote.NomCourt} — signalement #{s.IssueId} {(modifie ? "MODIFIÉ " : "")}({TypeSignalement.Libelle(s.Type).ToLowerInvariant()}{(app.Length > 0 ? ", " + app : "")}) : {s.Title}";
        var intro = modifie
            ? $"{qui} a modifié son signalement (le statut est inchangé) : la version ci-dessous remplace la précédente."
            : $"{qui} a signalé un problème dans {Ou(s)}.";
        var docs = s.Files.Count > 0 ? string.Join(", ", s.Files.Select(f => f.FileName)) : null;
        var texte = $"{intro}\n\n{s.Title}\nÉcran : {s.Screen}\n" + (s.Reference is null ? "" : $"Lié à : {s.Reference}\n") + $"\n{s.Description}\n\n"
            + (string.IsNullOrWhiteSpace(s.Expected) ? "" : $"Attendu : {s.Expected}\n\n")
            + $"Captures jointes : {s.Images.Count}\n" + (docs is null ? "" : $"Documents joints : {docs}\n")
            + $"\nOuvrir : {lienEquipe}\n";
        var html = Debut + $"<p>{E(intro)}</p>"
            + $"<p><b>{E(s.Title)}</b><br><span style=\"color:#6b7280\">Écran : {E(s.Screen)}{(s.Reference is null ? "" : " · lié à : " + E(s.Reference))}</span></p>"
            + $"<p>{E(s.Description)}</p>"
            + (string.IsNullOrWhiteSpace(s.Expected) ? "" : $"<p><b>Attendu :</b> {E(s.Expected)}</p>")
            + $"<p>Captures jointes : {s.Images.Count}" + (docs is null ? "" : $"<br>Documents joints : {E(docs)}") + "</p>"
            + $"<p><a href=\"{E(lienEquipe)}\">Ouvrir le signalement #{s.IssueId}</a></p></div>";
        await EnvoyerAsync(new CourrielSignalement(a, sujet, texte, html), s.IssueId, "nouveau signalement", ct);
    }

    /// <summary>Un message de l'échange : au demandeur si l'équipe a écrit (encadré « ne répondez pas »), sinon à l'équipe.</summary>
    public async Task MessageAsync(SignalementDto s, MessageDto m, string lien, CancellationToken ct)
    {
        var a = m.FromTeam ? await DemandeursAsync(s, null, ct) : _hote.CourrielsEquipe;
        if (a.Count == 0) return;
        var auteur = m.AuthorName ?? (m.FromTeam ? "L'équipe" : s.CreatedByName ?? s.CreatedBySam);
        var corps = m.Body;
        if (m.Files is { Count: > 0 } f)
            corps = (corps.Length > 0 ? corps + "\n\n" : "") + $"[{f.Count} pièce(s) jointe(s) : {string.Join(", ", f.Select(x => x.FileName))} — à ouvrir dans le signalement]";
        var sujet = $"{_hote.NomCourt} — signalement #{s.IssueId} : {(m.FromTeam ? "réponse de l'équipe" : "réponse de " + auteur)} — {s.Title}";
        var texte = (m.FromTeam ? NePasRepondreTexte(lien) : "")
            + $"{auteur} a écrit dans le signalement #{s.IssueId} « {s.Title} » :\n\n{corps}\n\n"
            + $"Pour répondre (la réponse est gardée avec le signalement) : {lien}\n";
        var html = Debut + (m.FromTeam ? NePasRepondreHtml(lien) : "")
            + $"<p><b>{E(auteur)}</b> a écrit dans le signalement #{s.IssueId} « {E(s.Title)} » :</p>"
            + Citation + E(corps) + "</blockquote>"
            + $"<p><a href=\"{E(lien)}\">Répondre dans l'application</a> (la réponse est gardée avec le signalement).</p></div>";
        await EnvoyerAsync(new CourrielSignalement(a, sujet, texte, html), s.IssueId, "message de l'échange", ct);
    }

    /// <summary>Les adresses du côté demandeur : la personne qui a signalé et ses co-demandeurs, sauf <paramref name="sauf"/>.</summary>
    private async Task<IReadOnlyList<string>> DemandeursAsync(SignalementDto s, string? sauf, CancellationToken ct)
    {
        var l = new List<string>();
        foreach (var sam in new[] { s.CreatedBySam }.Concat(s.CoRequesters?.Select(p => p.Sam) ?? Enumerable.Empty<string>()))
        {
            if (string.Equals(sam, sauf, StringComparison.OrdinalIgnoreCase)) continue;
            if (await _hote.CourrielAsync(sam, ct) is { Length: > 0 } c && !l.Contains(c, StringComparer.OrdinalIgnoreCase)) l.Add(c);
        }
        return l;
    }

    /// <summary>Avec des co-demandeurs : ce qu'une personne du côté demandeur écrit est aussi envoyé aux autres.</summary>
    public async Task AuxAutresDemandeursAsync(SignalementDto s, MessageDto m, string lien, CancellationToken ct)
    {
        if (s.CoRequesters is not { Count: > 0 }) return;
        var a = await DemandeursAsync(s, m.AuthorSam, ct);
        if (a.Count == 0) return;
        var auteur = m.AuthorName ?? m.AuthorSam ?? "Un demandeur";
        var sujet = $"{_hote.NomCourt} — signalement #{s.IssueId} : réponse de {auteur} — {s.Title}";
        var texte = NePasRepondreTexte(lien) + $"{auteur} a écrit dans le signalement #{s.IssueId} « {s.Title} » :\n\n{m.Body}\n\nOuvrir : {lien}\n";
        var html = Debut + NePasRepondreHtml(lien) + $"<p><b>{E(auteur)}</b> a écrit dans le signalement #{s.IssueId} « {E(s.Title)} » :</p>"
            + Citation + E(m.Body) + $"</blockquote><p><a href=\"{E(lien)}\">Ouvrir le signalement #{s.IssueId}</a></p></div>";
        await EnvoyerAsync(new CourrielSignalement(a, sujet, texte, html), s.IssueId, "message aux autres demandeurs", ct);
    }

    /// <summary>Personnes à aviser qu'elles suivent ce signalement (création avec co-demandeurs, ou ajout ensuite).</summary>
    public async Task CoDemandeursAsync(SignalementDto s, IReadOnlyList<string> sams, string lien, CancellationToken ct)
    {
        var a = new List<string>();
        foreach (var sam in sams) if (await _hote.CourrielAsync(sam, ct) is { Length: > 0 } c) a.Add(c);
        if (a.Count == 0) return;
        var qui = s.CreatedByName ?? s.CreatedBySam;
        var noms = string.Join(", ", s.CoRequesters?.Select(p => p.Nom) ?? Enumerable.Empty<string>());
        var sujet = $"{_hote.NomCourt} — vous suivez le signalement #{s.IssueId} « {s.Title} »";
        var intro = $"Signalement #{s.IssueId} « {s.Title} » de {qui}, suivi avec : {noms}. Vous recevez les réponses et les avis, "
            + "et vous pouvez répondre ou cliquer « C'est réglé » (le premier clic vaut pour tous).";
        var texte = NePasRepondreTexte(lien) + $"{intro}\n\n{s.Description}\n\nOuvrir : {lien}\n";
        var html = Debut + NePasRepondreHtml(lien) + $"<p>{E(intro)}</p>" + Citation + E(s.Description)
            + $"</blockquote><p><a href=\"{E(lien)}\">Ouvrir le signalement #{s.IssueId}</a></p></div>";
        await EnvoyerAsync(new CourrielSignalement(a, sujet, texte, html), s.IssueId, "avis aux co-demandeurs", ct);
    }

    /// <summary>Correctif livré (« À valider ») : le demandeur vérifie et clique « C'est réglé » dans l'application.</summary>
    public async Task LivreAsync(SignalementDto s, string lien, CancellationToken ct)
    {
        var a = await DemandeursAsync(s, null, ct);
        if (a.Count == 0) return;
        var sujet = $"{_hote.NomCourt} — à vérifier : signalement #{s.IssueId} « {s.Title} »";
        var texte = NePasRepondreTexte(lien)
            + $"Le signalement #{s.IssueId} « {s.Title} » a été corrigé.\n\n"
            + (string.IsNullOrWhiteSpace(s.Resolution) ? "" : $"Ce qui a été fait :\n{s.Resolution}\n\n")
            + "Vérifiez, puis cliquez « C'est réglé » ou « Ce n'est pas réglé » dans le signalement :\n"
            + $"{lien}\n";
        var html = Debut + NePasRepondreHtml(lien)
            + $"<p>Le signalement #{s.IssueId} « {E(s.Title)} » a été corrigé.</p>"
            + (string.IsNullOrWhiteSpace(s.Resolution) ? "" : $"<p><b>Ce qui a été fait :</b></p>{Citation}{E(s.Resolution)}</blockquote>")
            + "<p>Vérifiez, puis cliquez <b>« C'est réglé »</b> ou <b>« Ce n'est pas réglé »</b> dans le signalement : "
            + $"<a href=\"{E(lien)}\">ouvrir le signalement #{s.IssueId}</a>.</p></div>";
        await EnvoyerAsync(new CourrielSignalement(a, sujet, texte, html), s.IssueId, "avis de livraison", ct);
    }

    /// <summary>Analyse d'impact soumise (option AnalyseImpact) : au demandeur, qui la lit et l'approuve dans l'application.</summary>
    public async Task AnalyseAsync(SignalementDto s, string lien, bool revisee, CancellationToken ct)
    {
        var c = await _hote.CourrielAsync(s.CreatedBySam, ct);
        if (string.IsNullOrWhiteSpace(c)) return;
        var sujet = $"{_hote.NomCourt} — analyse à approuver : signalement #{s.IssueId} « {s.Title} »";
        var intro = revisee
            ? $"L'analyse d'impact du signalement #{s.IssueId} « {s.Title} » a été complétée : la nouvelle version remplace la précédente et attend votre approbation."
            : $"Avant de modifier quoi que ce soit pour votre signalement #{s.IssueId} « {s.Title} », voici ce que le changement va apporter et ce qu'il va toucher.";
        var parties = new (string Titre, string? Texte)[]
        {
            ("Ce que le changement va apporter", s.ImpactApport), ("Conséquences sur les chiffres", s.ImpactChiffres),
            ("Écrans, rapports et courriels touchés", s.ImpactEcrans), ("Vérification prévue, avant et après", s.ImpactVerification),
        };
        var texte = NePasRepondreTexte(lien) + intro + "\nRien ne sera commencé avant votre approbation.\n\n"
            + string.Concat(parties.Select(p => $"{p.Titre} :\n{p.Texte}\n\n"))
            + "Lisez-la dans l'application, cochez « J'ai lu et je comprends les conséquences », puis cliquez « J'approuve » "
            + $"— ou « Demander des précisions » :\n{lien}\n";
        var html = Debut + NePasRepondreHtml(lien) + $"<p>{E(intro)}<br><b>Rien ne sera commencé avant votre approbation.</b></p>"
            + string.Concat(parties.Select(p => $"<p><b>{E(p.Titre)} :</b></p>{Citation}{E(p.Texte)}</blockquote>"))
            + "<p>Lisez-la dans l'application, cochez <b>« J'ai lu et je comprends les conséquences »</b>, puis cliquez <b>« J'approuve »</b> "
            + $"— ou <b>« Demander des précisions »</b> : <a href=\"{E(lien)}\">ouvrir le signalement #{s.IssueId}</a>.</p></div>";
        await EnvoyerAsync(new CourrielSignalement(new[] { c }, sujet, texte, html), s.IssueId, "analyse à approuver", ct);
    }

    /// <summary>Décision du demandeur sur l'analyse d'impact (approuvée, ou précisions demandées) : à l'équipe.</summary>
    public async Task DecisionAnalyseAsync(SignalementDto s, string lienEquipe, CancellationToken ct)
    {
        var a = _hote.CourrielsEquipe;
        if (a.Count == 0) return;
        var qui = s.CreatedByName ?? s.CreatedBySam;
        var approuvee = s.Approval == "APPROUVE";
        var sujet = $"{_hote.NomCourt} — signalement #{s.IssueId} : analyse {(approuvee ? "approuvée" : "— précisions demandées")} par {qui} — {s.Title}";
        var intro = approuvee
            ? $"{qui} a lu l'analyse d'impact du signalement #{s.IssueId} « {s.Title} », en comprend les conséquences et l'approuve. Le changement peut être fait, dans les limites de l'analyse."
            : $"{qui} demande des précisions sur l'analyse d'impact du signalement #{s.IssueId} « {s.Title} ». Complétez l'analyse et soumettez-la de nouveau.";
        var texte = $"{intro}\n\n" + (string.IsNullOrWhiteSpace(s.ApprovalNote) ? "" : $"Commentaire :\n{s.ApprovalNote}\n\n") + $"Ouvrir : {lienEquipe}\n";
        var html = Debut + $"<p>{E(intro)}</p>"
            + (string.IsNullOrWhiteSpace(s.ApprovalNote) ? "" : $"<p><b>Commentaire :</b></p>{Citation}{E(s.ApprovalNote)}</blockquote>")
            + $"<p><a href=\"{E(lienEquipe)}\">Ouvrir le signalement #{s.IssueId}</a></p></div>";
        await EnvoyerAsync(new CourrielSignalement(a, sujet, texte, html), s.IssueId, "décision sur l'analyse", ct);
    }

    private async Task EnvoyerAsync(CourrielSignalement c, int id, string quoi, CancellationToken ct)
    {
        try
        {
            if (!await _hote.EnvoyerCourrielAsync(c, ct))
                _log.LogWarning("Signalement {Id} : {Quoi} enregistré, mais le courriel n'est pas parti.", id, quoi);
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "Signalement {Id} : {Quoi} enregistré, mais le courriel a échoué.", id, quoi);
        }
    }
}
