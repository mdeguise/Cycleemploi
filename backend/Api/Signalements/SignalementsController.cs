// Fichier généré depuis D:\Github\Signalements bda7dc6 — ne pas modifier ici (outils\Sync-Signalements.ps1).
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace TremblantLifecycle.Api.Signalements;

/// <summary>
/// « Signaler un problème » depuis l'application, et son suivi jusqu'au correctif (processus commun :
/// vm-trm-live-infra\SIGNALEMENTS.md). Toute personne qui peut utiliser l'application signale et voit SES signalements ;
/// seuls les administrateurs des signalements voient tout et changent les statuts. « Résolution » et « Travaux » sont
/// obligatoires pour « À valider » et « Corrigé ».
/// </summary>
[ApiController]
[Route("api/issues")]
[Authorize]
public sealed class SignalementsController : ControllerBase
{
    private readonly DepotSignalements _depot;
    private readonly ISignalementsHote _hote;
    private readonly CourrielsSignalements _courriels;
    private readonly SignalementsOptions _o;

    public SignalementsController(DepotSignalements depot, ISignalementsHote hote, CourrielsSignalements courriels, SignalementsOptions o)
    {
        _depot = depot; _hote = hote; _courriels = courriels; _o = o;
    }

    private CancellationToken Ct => HttpContext.RequestAborted;
    private string Sam => _hote.Sam(User);
    private Task<bool> AdminAsync() => _hote.EstAdminAsync(User, Ct);
    private Task<bool> UsagerAsync() => _hote.PeutSignalerAsync(User, Ct);
    private static BadRequestObjectResult Refus(string erreur) => new(new { error = erreur });

    private async Task<string> NomAsync(string sam) => await _hote.NomAsync(sam, Ct) is { Length: > 0 } n ? n : sam;

    /// <summary>Qui est connecté et ses droits. Sert aussi de « réveil » NTLM avant chaque envoi.</summary>
    [HttpGet("moi")]
    public async Task<ActionResult<MoiDto>> Moi()
    {
        var sam = Sam;
        return Ok(new MoiDto(sam, await _hote.NomAsync(sam, Ct), await AdminAsync(), await UsagerAsync(), _o.AnalyseImpact, _o.CoDemandeurs,
            new LimitesDto(_o.MaxOctetsDocument, _o.MaxOctetsTotal, _o.MaxOctetsFichierMessage, _o.MaxOctetsMessage)));
    }

    [HttpPost]
    public async Task<ActionResult<SignalementDto>> Creer([FromBody] SignalementEntree e)
    {
        if (!await UsagerAsync()) return Forbid();
        var type = (e.Type ?? string.Empty).Trim().ToUpperInvariant();
        if (!TypeSignalement.Tous.Contains(type)) return Refus("Type de signalement inconnu.");
        string? app = null;
        if (_hote.Applications.Count > 0)
        {
            app = _hote.Applications.FirstOrDefault(a => string.Equals(a.Code, e.App?.Trim(), StringComparison.OrdinalIgnoreCase))?.Code;
            if (app is null) return Refus("Application inconnue.");
        }
        if (string.IsNullOrWhiteSpace(e.Title)) return Refus("Donnez un titre court au problème.");
        if (string.IsNullOrWhiteSpace(e.Description)) return Refus("Décrivez ce qui s'est passé.");
        var pieces = Pieces(e.Captures, e.Files, Array.Empty<(int, string, int)>(), out var erreur);
        if (pieces is null) return Refus(erreur);

        var sam = Sam;
        var (co, refus) = await PersonnesAsync(e.CoRequesters, sam);
        if (refus is not null) return Refus(refus);
        var reference = Couper(string.IsNullOrWhiteSpace(e.Reference) ? (e.PoId is { } po ? $"PoId {po}" : null) : e.Reference.Trim(), 400);
        var id = await _depot.CreerAsync(sam, Couper(await NomAsync(sam), 256), app, type, Couper(e.Title.Trim(), 200)!, e.Description.Trim(),
            Vide(e.Expected), Couper(e.Screen?.Trim(), 400), reference, e.Context, pieces, Ct);
        if (co.Count > 0) await _depot.DefinirCoDemandeursAsync(id, co, sam, Ct);
        var s = (await _depot.LireAsync(id, Ct))!;
        await _hote.JournaliserAsync("Issue.Create", id, $"Signalement #{id} ({TypeSignalement.Libelle(type)}) : {s.Title}"
            + (co.Count > 0 ? $" ; co-demandeur(s) : {string.Join(", ", co.Select(p => p.Nom))}" : ""), Ct);
        await _courriels.NouveauAsync(s, LienEquipe(id), false, Ct);
        // Avec des co-demandeurs, tout le côté demandeur reçoit l'avis de création (la personne et ceux qu'elle ajoute).
        if (co.Count > 0) await _courriels.CoDemandeursAsync(s, co.Select(p => p.Sam).Prepend(s.CreatedBySam).ToList(), LienDemandeur(s.App, id), Ct);
        return Ok(s);
    }

    /// <summary>Option CoDemandeurs : les personnes qu'on peut ajouter.</summary>
    [HttpGet("personnes")]
    public async Task<ActionResult<IEnumerable<Personne>>> Personnes([FromQuery] string? q)
    {
        if (!_o.CoDemandeurs) return NotFound();
        if (!await UsagerAsync() && !await AdminAsync()) return Forbid();
        var moi = Sam;
        return Ok((await _hote.ChercherPersonnesAsync(q?.Trim(), Ct)).Where(p => !string.Equals(p.Sam, moi, StringComparison.OrdinalIgnoreCase)).Take(50));
    }

    /// <summary>Option CoDemandeurs : ajouter ou retirer des co-demandeurs après la création — la personne qui a signalé
    /// ou un administrateur. Les personnes ajoutées sont avisées.</summary>
    [HttpPut("{id:int}/codemandeurs")]
    public async Task<ActionResult<SignalementDto>> DefinirCoDemandeurs(int id, [FromBody] CoDemandeursEntree e)
    {
        if (!_o.CoDemandeurs) return NotFound();
        var entete = await _depot.EnteteAsync(id, Ct);
        if (entete is null) return NotFound();
        var sam = Sam;
        var auteur = string.Equals(entete.Value.Auteur, sam, StringComparison.OrdinalIgnoreCase);
        if (!(auteur && await UsagerAsync()) && !await AdminAsync()) return Forbid();
        var avant = (await _depot.LireAsync(id, Ct))!.CoRequesters ?? new();
        var (co, refus) = await PersonnesAsync(e.Sams, entete.Value.Auteur, avant);
        if (refus is not null) return Refus(refus);
        await _depot.DefinirCoDemandeursAsync(id, co, sam, Ct);
        var s = (await _depot.LireAsync(id, Ct))!;
        await _hote.JournaliserAsync("Issue.CoRequesters", id, $"Signalement #{id} : co-demandeur(s) = {(co.Count == 0 ? "aucun" : string.Join(", ", co.Select(p => p.Nom)))}", Ct);
        var ajoutes = co.Where(p => !avant.Any(a => string.Equals(a.Sam, p.Sam, StringComparison.OrdinalIgnoreCase))).Select(p => p.Sam).ToList();
        if (ajoutes.Count > 0) await _courriels.CoDemandeursAsync(s, ajoutes, LienDemandeur(s.App, id), Ct);
        return Ok(s);
    }

    /// <summary>Corriger un signalement tant qu'il n'est pas fermé (Nouveau, En cours, À valider) : son auteur ou un
    /// administrateur. Le statut ne change pas ; l'écran et le contexte captés au départ non plus. L'équipe reçoit un
    /// courriel « MODIFIÉ ».</summary>
    [HttpPut("{id:int}/edit")]
    public async Task<ActionResult<SignalementDto>> Modifier(int id, [FromBody] ModificationEntree e)
    {
        var entete = await _depot.EnteteAsync(id, Ct);
        if (entete is null) return NotFound();
        var auteur = string.Equals(entete.Value.Auteur, Sam, StringComparison.OrdinalIgnoreCase);
        if (!(auteur && await UsagerAsync()) && !await AdminAsync()) return Forbid();
        if (Statut.EstFerme(entete.Value.Statut))
            return Conflict(new { error = "Ce signalement est fermé : il ne peut plus être modifié. Faites-en un nouveau pour ajouter une information." });
        var type = (e.Type ?? string.Empty).Trim().ToUpperInvariant();
        if (!TypeSignalement.Tous.Contains(type)) return Refus("Type de signalement inconnu.");
        if (string.IsNullOrWhiteSpace(e.Title)) return Refus("Donnez un titre court au problème.");
        if (string.IsNullOrWhiteSpace(e.Description)) return Refus("Décrivez ce qui s'est passé.");

        var retirer = (e.RemoveAttachmentIds ?? new()).ToHashSet();
        var gardees = (await _depot.PiecesAsync(id, Ct)).Where(p => !retirer.Contains(p.Id)).ToList();
        var pieces = Pieces(e.Captures, e.Files, gardees, out var erreur);
        if (pieces is null) return Refus(erreur);

        await _depot.ModifierAsync(id, type, Couper(e.Title.Trim(), 200)!, e.Description.Trim(), Vide(e.Expected), retirer, pieces, auteur, Ct);
        var s = (await _depot.LireAsync(id, Ct))!;
        await _hote.JournaliserAsync("Issue.Edit", id, $"Signalement #{id} modifié ({Statut.Libelle(s.Status)}) : {s.Title}", Ct);
        await _courriels.NouveauAsync(s, LienEquipe(id), true, Ct);
        return Ok(s);
    }

    /// <summary>Les signalements de la personne connectée.</summary>
    [HttpGet("mine")]
    public async Task<ActionResult<IEnumerable<SignalementDto>>> Mine()
    {
        if (!await UsagerAsync() && !await AdminAsync()) return Forbid();
        return Ok(await _depot.ListerAsync(DepotSignalements.Filtre.DeLaPersonne(Sam, _o.CoDemandeurs), Ct));
    }

    /// <summary>Tous les signalements (admin). <c>status=open</c> = à traiter (Nouveau + En cours + réponses reçues du demandeur) ; <c>rejected</c> = Rejeté + Doublon ;
    /// un code ; rien = tous. <c>q</c> = mots-clés.</summary>
    [HttpGet]
    public async Task<ActionResult<IEnumerable<SignalementDto>>> Lister([FromQuery] string? status, [FromQuery] string? q)
    {
        if (!await AdminAsync()) return Forbid();
        return Ok(await _depot.ListerAsync(new DepotSignalements.Filtre().Etat(status).Recherche(q), Ct));
    }

    /// <summary>Nombre de signalements à traiter (Nouveau + En cours + réponses reçues) : la pastille du menu de l'équipe.</summary>
    [HttpGet("open-count")]
    public async Task<ActionResult<object>> NombreOuverts()
    {
        if (!await AdminAsync()) return Forbid();
        return Ok(new { count = await _depot.NombreOuvertsAsync(Ct) });
    }

    [HttpGet("{id:int}")]
    public async Task<ActionResult<SignalementDto>> Lire(int id)
    {
        if (!await PeutVoirAsync(id)) return Forbid();
        var s = await _depot.LireAsync(id, Ct);
        if (s is null) return NotFound();
        // Un responsable (autre que l'auteur) ouvre le dossier : la modification est « révisée », l'indicateur tombe.
        if (s.EditedSinceReview && !string.Equals(s.CreatedBySam, Sam, StringComparison.OrdinalIgnoreCase) && await AdminAsync())
            await _depot.MarquerReviseAsync(id, Ct);
        return Ok(s);
    }

    [HttpGet("{id:int}/images/{imageId:int}")]
    public async Task<IActionResult> Image(int id, int imageId)
    {
        if (!await PeutVoirAsync(id)) return Forbid();
        var p = await _depot.PieceAsync(id, imageId, image: true, Ct);
        if (p is null) return NotFound();
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        return File(p.Value.Contenu, p.Value.Mime);
    }

    /// <summary>Un document joint, toujours en téléchargement (jamais affiché dans la page) : il vient d'un usager.</summary>
    [HttpGet("{id:int}/files/{fileId:int}")]
    public async Task<IActionResult> Document(int id, int fileId)
    {
        if (!await PeutVoirAsync(id)) return Forbid();
        var p = await _depot.PieceAsync(id, fileId, image: false, Ct);
        if (p is null) return NotFound();
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        return File(p.Value.Contenu, p.Value.Mime, p.Value.Nom ?? $"document-{fileId}");
    }

    /// <summary>Les signalements en Excel (admin), selon le même filtre d'état que l'écran.</summary>
    [HttpGet("export")]
    public async Task<IActionResult> Exporter([FromQuery] string? status)
    {
        if (!await AdminAsync()) return Forbid();
        var libelle = string.Equals(status, "open", StringComparison.OrdinalIgnoreCase) ? "À traiter (nouveaux, en cours et réponses reçues)"
            : string.Equals(status, "rejected", StringComparison.OrdinalIgnoreCase) ? "Rejetés et doublons"
            : string.IsNullOrWhiteSpace(status) ? "Tous les signalements" : Statut.Libelle(status.Trim().ToUpperInvariant());
        var lignes = await _depot.ListerAsync(new DepotSignalements.Filtre().Etat(status), Ct);
        return File(ExcelSignalements.Construire(_hote, lignes, libelle, _o.AnalyseImpact), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            $"Signalements_{DateTime.Today:yyyy-MM-dd}.xlsx");
    }

    /// <summary>Le signalement en Markdown pour une session Claude. <c>captures=files</c> nomme les pièces comme
    /// tools\signalements.ps1 les enregistre (capture-1.png, document-1-nom.pdf) ; sinon des URL absolues.</summary>
    [HttpGet("{id:int}/markdown")]
    public async Task<IActionResult> Markdown(int id, [FromQuery] string? captures)
    {
        if (!await AdminAsync()) return Forbid();
        var s = await _depot.LireAsync(id, Ct);
        if (s is null) return NotFound();
        var api = $"{Request.Scheme}://{Request.Host}{Request.PathBase}/api/issues/{id}";
        var local = captures == "files";
        var md = MarkdownSignalement.Construire(_hote, s,
            (n, img) => local ? $"capture-{n}{PiecesJointes.ExtensionImage(img.MimeType)}" : $"{api}/images/{img.ImageId}",
            (n, f) => local ? $"document-{n}-{f.FileName}" : $"{f.FileName} — {api}/files/{f.FileId}",
            await _depot.MessagesAsync(id, Ct),
            (m, f) => $"{f.FileName} — {api}/messages/{m.MessageId}/files/{f.FileId}", _o.AnalyseImpact);
        return Content(md, "text/markdown; charset=utf-8");
    }

    /// <summary>Suivi (admin) : statut, résolution (lue par le demandeur), commit, et « Travaux » ajoutés au journal.
    /// Résolution et Travaux sont obligatoires pour « À valider » et « Corrigé » (les travaux peuvent venir d'un suivi
    /// précédent). Passer à « À valider » avise le demandeur.</summary>
    [HttpPut("{id:int}")]
    public async Task<ActionResult<SignalementDto>> Suivre(int id, [FromBody] SuiviEntree e)
    {
        if (!await AdminAsync()) return Forbid();
        var statut = (e.Status ?? string.Empty).Trim().ToUpperInvariant();
        if (!Statut.Tous.Contains(statut)) return Refus("Statut inconnu.");
        var entete = await _depot.EnteteAsync(id, Ct);
        if (entete is null) return NotFound();
        var travaux = Vide(e.WorkLog);
        var verification = _o.AnalyseImpact ? Vide(e.VerificationDone) : null;
        // Analyse d'impact (option) : rien ne commence ni ne se livre sans l'approbation de la personne qui a signalé ;
        // les questions ne changent rien et en sont exemptées.
        var analyse = _o.AnalyseImpact && entete.Value.Type != "QUESTION";
        if (analyse && statut is Statut.EnCours or Statut.AValider or Statut.Corrige && statut != entete.Value.Statut
            && entete.Value.Approval != DepotSignalements.AnalyseApprouvee)
            return Refus(entete.Value.Approval switch
            {
                DepotSignalements.AnalyseEnAttente => "L'analyse d'impact attend l'approbation de la personne qui a signalé : rien ne peut être commencé ni livré avant.",
                DepotSignalements.AnalysePrecisions => "La personne qui a signalé a demandé des précisions sur l'analyse d'impact (voir l'échange) : complétez l'analyse et soumettez-la de nouveau.",
                _ => "Rédigez d'abord l'analyse d'impact (ce que le changement apporte, conséquences sur les chiffres et les écrans, vérification prévue) et faites-la approuver par la personne qui a signalé.",
            });
        if (statut is Statut.Corrige or Statut.AValider)
        {
            if (string.IsNullOrWhiteSpace(e.Resolution))
                return Refus("Expliquez ce qui a été fait dans « Résolution » : c'est ce que la personne qui a signalé lira.");
            if (travaux is null && string.IsNullOrWhiteSpace(entete.Value.WorkLog))
                return Refus("Décrivez les modifications apportées (fichiers, logique, raison) dans « Travaux » : c'est le journal technique de la correction, obligatoire pour « À valider » et « Corrigé ».");
            if (analyse && verification is null && string.IsNullOrWhiteSpace(entete.Value.VerificationDone))
                return Refus("Indiquez le résultat de la vérification prévue dans l'analyse (chiffres et écrans contrôlés avant et après) dans « Vérification faite » : obligatoire pour « À valider » et « Corrigé ».");
        }
        var commit = Couper(Vide(e.CommitRef), 40);
        var entree = travaux is null ? null : $"[{DateTime.Now:yyyy-MM-dd HH:mm}{(commit is null ? "" : $" · commit {commit}")}]\n{travaux}";
        var livre = statut == Statut.AValider && entete.Value.Statut != Statut.AValider;
        var resolution = Vide(e.Resolution);
        // La livraison est gardée à sa date dans le fil (chronologie) : nouveau « À valider », ou résolution nouvelle d'un
        // signalement livré ou fermé. « Corrigé » après « À valider » avec le même texte n'en ajoute pas.
        var gardee = resolution is not null && statut is not (Statut.Nouveau or Statut.EnCours)
            && (livre || resolution != Vide((await _depot.LireAsync(id, Ct))!.Resolution));
        await _depot.SuivreAsync(id, statut, resolution, commit, entree, Sam, Ct, verification);
        if (gardee)
            await _depot.AjouterMessageAsync(id, true, "APP", Sam, Couper(await NomAsync(Sam), 200), resolution!, null, null,
                $"{DepotSignalements.PrefixeLivraison}{statut}:{DateTime.UtcNow.Ticks}", null, Array.Empty<DepotSignalements.Piece>(), Ct);
        var s = (await _depot.LireAsync(id, Ct))!;
        await _hote.JournaliserAsync("Issue.Update", id, $"Signalement #{id} → {Statut.Libelle(statut)}" + (commit is null ? "" : $" (commit {commit})"), Ct);
        if (livre) await _courriels.LivreAsync(s, LienDemandeur(s.App, id), Ct);
        return Ok(s);
    }

    /// <summary>La réponse du demandeur à un correctif livré : « C'est réglé » → Corrigé (fermé) ; « Ce n'est pas réglé » →
    /// En cours (retour à l'équipe). Inscrit dans l'échange ; l'équipe est avisée. La personne qui a signalé répond, ou un
    /// co-demandeur : le premier clic vaut pour tous.</summary>
    [HttpPost("{id:int}/confirmation")]
    [RequestSizeLimit(40 * 1024 * 1024)]
    public async Task<ActionResult<SignalementDto>> Confirmer(int id, [FromBody] ConfirmationEntree e)
    {
        var entete = await _depot.EnteteAsync(id, Ct);
        if (entete is null) return NotFound();
        var sam = Sam;
        if (!await CoteDemandeurAsync(id, entete.Value.Auteur, sam)) return Forbid();
        if (entete.Value.Statut != Statut.AValider)
            return Refus("Ce signalement n'attend pas votre confirmation (il n'est pas « À valider »).");
        var commentaire = (e.Commentaire ?? string.Empty).Trim();
        if (commentaire.Length > 8000) return Refus("Commentaire trop long (8 000 caractères au plus).");
        var corps = (e.Regle ? "C'est réglé." : "Ce n'est pas réglé.") + (commentaire.Length > 0 ? $"\n{commentaire}" : "");
        var (pieces, refus) = LirePieces(e.Files);
        if (refus is not null) return Refus(refus);
        var mid = await _depot.ConfirmerAsync(id, e.Regle ? Statut.Corrige : Statut.EnCours, sam, Couper(await NomAsync(sam), 200), corps, pieces, Ct);
        if (mid is null) return Refus("Ce signalement n'attend plus de confirmation : quelqu'un vient d'y répondre.");
        var s = (await _depot.LireAsync(id, Ct))!;
        await _hote.JournaliserAsync("Issue.Confirm", id,
            $"Signalement #{id} : {(e.Regle ? "réglé selon le demandeur → Corrigé" : "pas réglé selon le demandeur → En cours")}", Ct);
        var m = (await _depot.MessagesAsync(id, Ct)).First(x => x.MessageId == mid);
        await _courriels.MessageAsync(s, m, LienEquipe(id), Ct);
        await _courriels.AuxAutresDemandeursAsync(s, m, LienDemandeur(s.App, id), Ct);
        return Ok(s);
    }

    // ---- Analyse d'impact (option AnalyseImpact) ----

    /// <summary>L'équipe soumet (ou révise) l'analyse d'impact : les quatre parties sont obligatoires. Toute nouvelle
    /// version annule l'approbation précédente (Approval = EN_ATTENTE) ; un signalement « En cours » ou « À valider »
    /// revient à « Nouveau ». La personne qui a signalé est avisée (lien vers SON signalement).</summary>
    [HttpPut("{id:int}/analyse")]
    public async Task<ActionResult<SignalementDto>> Analyser(int id, [FromBody] AnalyseEntree e)
    {
        if (!_o.AnalyseImpact) return NotFound(new { error = "L'analyse d'impact n'est pas activée dans cette application." });
        if (!await AdminAsync()) return Forbid();
        var entete = await _depot.EnteteAsync(id, Ct);
        if (entete is null) return NotFound();
        if (Statut.EstFerme(entete.Value.Statut))
            return Conflict(new { error = "Ce signalement est fermé : remettez-le à « Nouveau » avant d'en refaire l'analyse." });
        if (entete.Value.Type == "QUESTION")
            return Refus("Une question ne change rien : elle n'a pas d'analyse d'impact.");
        var manque = new List<string>();
        if (string.IsNullOrWhiteSpace(e.Apport)) manque.Add("ce que le changement va apporter");
        if (string.IsNullOrWhiteSpace(e.Chiffres)) manque.Add("les conséquences sur les chiffres (écrire « aucun chiffre touché » si c'est le cas, et pourquoi)");
        if (string.IsNullOrWhiteSpace(e.Ecrans)) manque.Add("les écrans, rapports et courriels touchés");
        if (string.IsNullOrWhiteSpace(e.Verification)) manque.Add("la vérification prévue avant et après");
        if (manque.Count > 0) return Refus("Analyse incomplète : " + string.Join(" ; ", manque) + ".");
        foreach (var t in new[] { e.Apport!, e.Chiffres!, e.Ecrans!, e.Verification! })
            if (t.Length > 8000) return Refus("Chaque partie de l'analyse : 8 000 caractères au plus.");

        var nouvelle = entete.Value.Approval is not null;
        await _depot.AnalyserAsync(id, e.Apport!.Trim(), e.Chiffres!.Trim(), e.Ecrans!.Trim(), e.Verification!.Trim(), Sam, Ct);
        var s = (await _depot.LireAsync(id, Ct))!;
        await _hote.JournaliserAsync("Issue.Analysis", id, $"Signalement #{id} : analyse d'impact {(nouvelle ? "révisée" : "soumise")}, en attente d'approbation", Ct);
        await _courriels.AnalyseAsync(s, LienDemandeur(s.App, id), nouvelle, Ct);
        return Ok(s);
    }

    /// <summary>La personne qui a signalé (elle seule) approuve l'analyse — après avoir coché qu'elle en comprend les
    /// conséquences — ou demande des précisions (note obligatoire). La décision est inscrite dans l'échange ; l'équipe
    /// est avisée.</summary>
    [HttpPost("{id:int}/approbation")]
    public async Task<ActionResult<SignalementDto>> Approuver(int id, [FromBody] ApprobationEntree e)
    {
        if (!_o.AnalyseImpact) return NotFound(new { error = "L'analyse d'impact n'est pas activée dans cette application." });
        var entete = await _depot.EnteteAsync(id, Ct);
        if (entete is null) return NotFound();
        var sam = Sam;
        if (!string.Equals(entete.Value.Auteur, sam, StringComparison.OrdinalIgnoreCase))
            return StatusCode(403, new { error = "Seule la personne qui a signalé peut approuver l'analyse d'impact." });
        if (entete.Value.Approval != DepotSignalements.AnalyseEnAttente)
            return Refus("Aucune analyse n'attend votre approbation sur ce signalement.");
        var decision = (e.Decision ?? string.Empty).Trim().ToUpperInvariant();
        if (decision is not (DepotSignalements.AnalyseApprouvee or DepotSignalements.AnalysePrecisions)) return Refus("Décision inconnue.");
        var note = Vide(e.Note);
        if (note is { Length: > 8000 }) return Refus("Commentaire trop long (8 000 caractères au plus).");
        if (decision == DepotSignalements.AnalyseApprouvee && !e.Compris)
            return Refus("Cochez « J'ai lu l'analyse et je comprends les conséquences » pour approuver.");
        if (decision == DepotSignalements.AnalysePrecisions && note is null)
            return Refus("Dites ce qui n'est pas clair ou ce qui vous inquiète : c'est ce que l'équipe complétera.");

        var corps = decision == DepotSignalements.AnalyseApprouvee
            ? "J'approuve l'analyse d'impact : je l'ai lue et je comprends les conséquences de ce changement." + (note is null ? "" : $"\n{note}")
            : $"Je demande des précisions sur l'analyse d'impact :\n{note}";
        var mid = await _depot.ApprouverAsync(id, decision, note, sam, Couper(await NomAsync(sam), 200), corps, Ct);
        if (mid is null) return Refus("Aucune analyse n'attend votre approbation sur ce signalement.");
        var s = (await _depot.LireAsync(id, Ct))!;
        await _hote.JournaliserAsync("Issue.Approval", id,
            $"Signalement #{id} : analyse d'impact {(decision == DepotSignalements.AnalyseApprouvee ? "approuvée" : "— précisions demandées")} par le demandeur", Ct);
        await _courriels.DecisionAnalyseAsync(s, LienEquipe(id), Ct);
        return Ok(s);
    }

    // ---- Fil « Échange » ----

    [HttpGet("{id:int}/messages")]
    public async Task<ActionResult<IEnumerable<MessageDto>>> Messages(int id)
    {
        if (!await PeutVoirAsync(id)) return Forbid();
        return Ok(await _depot.MessagesAsync(id, Ct));
    }

    /// <summary>Une pièce jointe d'un message : une image s'affiche, le reste se télécharge (jamais interprété).</summary>
    [HttpGet("{id:int}/messages/{messageId:int}/files/{fileId:int}")]
    public async Task<IActionResult> FichierMessage(int id, int messageId, int fileId)
    {
        if (!await PeutVoirAsync(id)) return Forbid();
        var f = await _depot.FichierMessageAsync(id, messageId, fileId, Ct);
        if (f is null) return NotFound();
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        return f.Value.Mime.StartsWith("image/", StringComparison.OrdinalIgnoreCase) ? File(f.Value.Contenu, f.Value.Mime) : File(f.Value.Contenu, f.Value.Mime, f.Value.Nom);
    }

    /// <summary>Ajoute un message au fil, avec ses pièces jointes. Le demandeur écrit « du côté du demandeur » ; un
    /// administrateur qui n'est pas l'auteur, « du côté de l'équipe ». Un avis part à l'autre côté sauf Notify = false.</summary>
    [HttpPost("{id:int}/messages")]
    [RequestSizeLimit(40 * 1024 * 1024)]
    public async Task<ActionResult<MessageDto>> Ecrire(int id, [FromBody] MessageEntree e)
    {
        if (!await PeutVoirAsync(id)) return Forbid();
        var texte = (e.Body ?? string.Empty).Trim();
        var (pieces, refus) = LirePieces(e.Files);
        if (refus is not null) return Refus(refus);
        if (texte.Length == 0 && pieces.Count == 0) return Refus("Écrivez un message ou joignez un fichier.");
        if (texte.Length > 8000) return Refus("Message trop long (8 000 caractères au plus).");
        var entete = await _depot.EnteteAsync(id, Ct);
        if (entete is null) return NotFound();

        var sam = Sam;
        var equipe = !await CoteDemandeurAsync(id, entete.Value.Auteur, sam)
            && (_o.Equipe.Count == 0 || _o.Equipe.Contains(sam, StringComparer.OrdinalIgnoreCase));
        var m = await _depot.AjouterMessageAsync(id, equipe, "APP", sam, Couper(await NomAsync(sam), 200), texte, null, null, null, null, pieces, Ct);
        await _hote.JournaliserAsync("Issue.Message", id, $"Message au signalement #{id} par {m.AuthorName} ({(equipe ? "équipe" : "demandeur")})"
            + (pieces.Count > 0 ? $", {pieces.Count} pièce(s) jointe(s) : {string.Join(", ", pieces.Select(p => p.Nom))}" : ""), Ct);
        // Une réponse du demandeur sur un correctif « À valider », sans « réglé / pas réglé » : elle ne doit pas rester en
        // plan. Le signalement revient « En cours », dans la file de l'équipe (et des outils qui lisent status=open).
        if (!equipe && entete.Value.Statut == Statut.AValider && await _depot.RendreAEquipeAsync(id, Ct))
            await _hote.JournaliserAsync("Issue.Status", id, $"Signalement #{id} : réponse du demandeur sur « À valider » → En cours", Ct);
        if (e.Notify != false)
        {
            var s = (await _depot.LireAsync(id, Ct))!;
            await _courriels.MessageAsync(s, m, equipe ? LienDemandeur(s.App, id) : LienEquipe(id), Ct);
            if (!equipe) await _courriels.AuxAutresDemandeursAsync(s, m, LienDemandeur(s.App, id), Ct);
        }
        return Ok(m);
    }

    /// <summary>Les pièces jointes d'une réponse (message ou confirmation) : nombre, type, contenu et tailles.</summary>
    private (List<DepotSignalements.Piece> Pieces, string? Refus) LirePieces(List<FichierEntree>? donnees)
    {
        var pieces = new List<DepotSignalements.Piece>();
        if (donnees is null) return (pieces, null);
        if (donnees.Count > _o.MaxFichiersMessage) return (pieces, $"{_o.MaxFichiersMessage} fichiers au plus par message.");
        foreach (var f in donnees)
        {
            var d = PiecesJointes.Fichier(f.FileName, f.DataUrl, PiecesJointes.TypesMessage, _o.MaxOctetsFichierMessage, out var erreur);
            if (d is null) return (pieces, erreur);
            pieces.Add(new DepotSignalements.Piece(d.Value.Mime, d.Value.Nom, d.Value.Octets));
        }
        return pieces.Sum(p => (long)p.Octets.Length) > _o.MaxOctetsMessage
            ? (pieces, $"Les pièces jointes dépassent {PiecesJointes.Kb(_o.MaxOctetsMessage)} au total.")
            : (pieces, null);
    }

    /// <summary>Consigne dans le fil un courriel envoyé ou reçu hors de l'application (admin). Le même courriel (même
    /// identifiant) n'est consigné qu'une fois.</summary>
    [HttpPost("{id:int}/messages/email")]
    public async Task<ActionResult<MessageDto>> ConsignerCourriel(int id, [FromBody] CourrielConsigneEntree e)
    {
        if (!await AdminAsync()) return Forbid();
        if (await _depot.EnteteAsync(id, Ct) is null) return NotFound();
        var texte = (e.Body ?? string.Empty).Trim();
        if (texte.Length == 0) return Refus("Courriel vide.");
        var externe = Couper(Vide(e.ExternalId), 300);
        if (externe is not null && await _depot.MessageExterneAsync(id, externe, Ct) is int deja)
            return Ok((await _depot.MessagesAsync(id, Ct)).First(m => m.MessageId == deja));
        var m = await _depot.AjouterMessageAsync(id, e.FromTeam, "EMAIL", Couper(e.AuthorSam, 100), Couper(e.AuthorName, 200), texte,
            Couper(e.Subject, 300), Couper(e.To, 400), externe, (e.SentUtc ?? DateTime.UtcNow).ToUniversalTime(), Array.Empty<DepotSignalements.Piece>(), Ct);
        return Ok(m);
    }

    // ---- outils ----

    private async Task<bool> PeutVoirAsync(int id)
    {
        if (await AdminAsync()) return true;
        if (!await UsagerAsync()) return false;
        var e = await _depot.EnteteAsync(id, Ct);
        return e is not null && await CoteDemandeurAsync(id, e.Value.Auteur, Sam);
    }

    /// <summary>La personne qui a signalé, ou un co-demandeur (option CoDemandeurs).</summary>
    private async Task<bool> CoteDemandeurAsync(int id, string auteur, string sam) =>
        string.Equals(auteur, sam, StringComparison.OrdinalIgnoreCase) || await _depot.EstCoDemandeurAsync(id, sam, Ct);

    /// <summary>Les co-demandeurs choisis, vérifiés auprès de l'application ; ceux déjà là sont gardés tels quels ; la
    /// personne qui a signalé n'est jamais son propre co-demandeur.</summary>
    private async Task<(List<Personne> Personnes, string? Refus)> PersonnesAsync(List<string>? sams, string auteur, List<Personne>? deja = null)
    {
        var l = new List<Personne>();
        if (!_o.CoDemandeurs || sams is null) return (l, null);
        foreach (var sam in sams.Select(x => x.Trim()).Where(x => x.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (string.Equals(sam, auteur, StringComparison.OrdinalIgnoreCase)) continue;
            var p = deja?.FirstOrDefault(d => string.Equals(d.Sam, sam, StringComparison.OrdinalIgnoreCase))
                ?? (await _hote.ChercherPersonnesAsync(sam, Ct)).FirstOrDefault(x => string.Equals(x.Sam, sam, StringComparison.OrdinalIgnoreCase));
            if (p is null) return (l, $"« {sam} » ne peut pas être ajouté : cette personne n'a pas accès à l'application.");
            l.Add(p);
        }
        return l.Count > 20 ? (l, "20 co-demandeurs au plus.") : (l, null);
    }

    /// <summary>Captures et documents décodés et vérifiés, avec les limites du signalement (pièces gardées comprises).</summary>
    private List<DepotSignalements.Piece>? Pieces(List<CaptureEntree>? captures, List<FichierEntree>? fichiers,
        IReadOnlyList<(int Id, string Mime, int Taille)> gardees, out string erreur)
    {
        var l = new List<DepotSignalements.Piece>();
        foreach (var c in captures ?? new())
        {
            var d = PiecesJointes.Capture(c.DataUrl, _o.MaxOctetsCapture, out erreur);
            if (d is null) return null;
            l.Add(new DepotSignalements.Piece(d.Value.Mime, null, d.Value.Octets));
        }
        var nbCaptures = l.Count;
        foreach (var f in fichiers ?? new())
        {
            var d = PiecesJointes.Fichier(f.FileName, f.DataUrl, PiecesJointes.TypesDocument, _o.MaxOctetsDocument, out erreur);
            if (d is null) return null;
            l.Add(new DepotSignalements.Piece(d.Value.Mime, d.Value.Nom, d.Value.Octets));
        }
        erreur = string.Empty;
        if (gardees.Count(g => g.Mime.StartsWith("image/", StringComparison.OrdinalIgnoreCase)) + nbCaptures > _o.MaxCaptures)
        { erreur = $"Au plus {_o.MaxCaptures} captures d'écran par signalement."; return null; }
        if (gardees.Count(g => !g.Mime.StartsWith("image/", StringComparison.OrdinalIgnoreCase)) + (l.Count - nbCaptures) > _o.MaxDocuments)
        { erreur = $"Au plus {_o.MaxDocuments} documents par signalement."; return null; }
        if (gardees.Sum(g => (long)g.Taille) + l.Sum(p => (long)p.Octets.Length) > _o.MaxOctetsTotal)
        { erreur = $"Les pièces jointes dépassent {PiecesJointes.Kb(_o.MaxOctetsTotal)} au total : retirez-en une ou joignez un fichier plus léger."; return null; }
        return l;
    }

    /// <summary>Lien pour l'équipe : l'écran des signalements, ouvert sur ?issue=N.</summary>
    private string LienEquipe(int id) => $"{Base(null)}/?issue={id}";

    /// <summary>Lien pour le demandeur : l'application d'où il a signalé, qui ouvre « Mes signalements » sur ?issue=N.</summary>
    private string LienDemandeur(string? app, int id) => $"{Base(app)}/?issue={id}";

    private string Base(string? app)
    {
        var url = (_hote.UrlApplication(app) ?? string.Empty).TrimEnd('/');
        return url.Length > 0 ? url : $"{Request.Scheme}://{Request.Host}";
    }

    private static string? Vide(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
    private static string? Couper(string? s, int max) => s is null ? null : s.Length <= max ? s : s[..max];
}
