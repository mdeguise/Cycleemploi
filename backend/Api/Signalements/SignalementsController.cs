// Fichier généré depuis D:\Github\Signalements 45061ee — ne pas modifier ici (outils\Sync-Signalements.ps1).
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
        return Ok(new MoiDto(sam, await _hote.NomAsync(sam, Ct), await AdminAsync(), await UsagerAsync()));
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
        var reference = Couper(string.IsNullOrWhiteSpace(e.Reference) ? (e.PoId is { } po ? $"PoId {po}" : null) : e.Reference.Trim(), 400);
        var id = await _depot.CreerAsync(sam, Couper(await NomAsync(sam), 256), app, type, Couper(e.Title.Trim(), 200)!, e.Description.Trim(),
            Vide(e.Expected), Couper(e.Screen?.Trim(), 400), reference, e.Context, pieces, Ct);
        var s = (await _depot.LireAsync(id, Ct))!;
        await _hote.JournaliserAsync("Issue.Create", id, $"Signalement #{id} ({TypeSignalement.Libelle(type)}) : {s.Title}", Ct);
        await _courriels.NouveauAsync(s, LienEquipe(id), false, Ct);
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
        return Ok(await _depot.ListerAsync(DepotSignalements.Filtre.DeLAuteur(Sam), Ct));
    }

    /// <summary>Tous les signalements (admin). <c>status=open</c> = Nouveau + En cours ; <c>rejected</c> = Rejeté + Doublon ;
    /// un code ; rien = tous. <c>q</c> = mots-clés.</summary>
    [HttpGet]
    public async Task<ActionResult<IEnumerable<SignalementDto>>> Lister([FromQuery] string? status, [FromQuery] string? q)
    {
        if (!await AdminAsync()) return Forbid();
        return Ok(await _depot.ListerAsync(new DepotSignalements.Filtre().Etat(status).Recherche(q), Ct));
    }

    /// <summary>Nombre de signalements à corriger (Nouveau + En cours) : la pastille du menu de l'équipe.</summary>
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
        var libelle = string.Equals(status, "open", StringComparison.OrdinalIgnoreCase) ? "À corriger (nouveaux et en cours)"
            : string.Equals(status, "rejected", StringComparison.OrdinalIgnoreCase) ? "Rejetés et doublons"
            : string.IsNullOrWhiteSpace(status) ? "Tous les signalements" : Statut.Libelle(status.Trim().ToUpperInvariant());
        var lignes = await _depot.ListerAsync(new DepotSignalements.Filtre().Etat(status), Ct);
        return File(ExcelSignalements.Construire(_hote, lignes, libelle), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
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
            (m, f) => $"{f.FileName} — {api}/messages/{m.MessageId}/files/{f.FileId}");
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
        if (statut is Statut.Corrige or Statut.AValider)
        {
            if (string.IsNullOrWhiteSpace(e.Resolution))
                return Refus("Expliquez ce qui a été fait dans « Résolution » : c'est ce que la personne qui a signalé lira.");
            if (travaux is null && string.IsNullOrWhiteSpace(entete.Value.WorkLog))
                return Refus("Décrivez les modifications apportées (fichiers, logique, raison) dans « Travaux » : c'est le journal technique de la correction, obligatoire pour « À valider » et « Corrigé ».");
        }
        var commit = Couper(Vide(e.CommitRef), 40);
        var entree = travaux is null ? null : $"[{DateTime.Now:yyyy-MM-dd HH:mm}{(commit is null ? "" : $" · commit {commit}")}]\n{travaux}";
        var livre = statut == Statut.AValider && entete.Value.Statut != Statut.AValider;
        await _depot.SuivreAsync(id, statut, Vide(e.Resolution), commit, entree, Sam, Ct);
        var s = (await _depot.LireAsync(id, Ct))!;
        await _hote.JournaliserAsync("Issue.Update", id, $"Signalement #{id} → {Statut.Libelle(statut)}" + (commit is null ? "" : $" (commit {commit})"), Ct);
        if (livre) await _courriels.LivreAsync(s, LienDemandeur(s.App, id), Ct);
        return Ok(s);
    }

    /// <summary>La réponse du demandeur à un correctif livré : « C'est réglé » → Corrigé (fermé) ; « Ce n'est pas réglé » →
    /// En cours (retour à l'équipe). Inscrit dans l'échange ; l'équipe est avisée. Seule la personne qui a signalé répond.</summary>
    [HttpPost("{id:int}/confirmation")]
    public async Task<ActionResult<SignalementDto>> Confirmer(int id, [FromBody] ConfirmationEntree e)
    {
        var entete = await _depot.EnteteAsync(id, Ct);
        if (entete is null) return NotFound();
        var sam = Sam;
        if (!string.Equals(entete.Value.Auteur, sam, StringComparison.OrdinalIgnoreCase)) return Forbid();
        if (entete.Value.Statut != Statut.AValider)
            return Refus("Ce signalement n'attend pas votre confirmation (il n'est pas « À valider »).");
        var commentaire = (e.Commentaire ?? string.Empty).Trim();
        if (commentaire.Length > 8000) return Refus("Commentaire trop long (8 000 caractères au plus).");
        var corps = (e.Regle ? "C'est réglé." : "Ce n'est pas réglé.") + (commentaire.Length > 0 ? $"\n{commentaire}" : "");
        var mid = await _depot.ConfirmerAsync(id, e.Regle ? Statut.Corrige : Statut.EnCours, sam, Couper(await NomAsync(sam), 200), corps, Ct);
        var s = (await _depot.LireAsync(id, Ct))!;
        await _hote.JournaliserAsync("Issue.Confirm", id,
            $"Signalement #{id} : {(e.Regle ? "réglé selon le demandeur → Corrigé" : "pas réglé selon le demandeur → En cours")}", Ct);
        var m = (await _depot.MessagesAsync(id, Ct)).First(x => x.MessageId == mid);
        await _courriels.MessageAsync(s, m, LienEquipe(id), Ct);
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
        var donnees = e.Files ?? new List<FichierEntree>();
        if (donnees.Count > _o.MaxFichiersMessage) return Refus($"{_o.MaxFichiersMessage} fichiers au plus par message.");
        var pieces = new List<DepotSignalements.Piece>();
        foreach (var f in donnees)
        {
            var d = PiecesJointes.Fichier(f.FileName, f.DataUrl, PiecesJointes.TypesMessage, _o.MaxOctetsFichierMessage, out var erreur);
            if (d is null) return Refus(erreur);
            pieces.Add(new DepotSignalements.Piece(d.Value.Mime, d.Value.Nom, d.Value.Octets));
        }
        if (pieces.Sum(p => (long)p.Octets.Length) > _o.MaxOctetsMessage) return Refus($"Les pièces jointes dépassent {PiecesJointes.Kb(_o.MaxOctetsMessage)} au total.");
        if (texte.Length == 0 && pieces.Count == 0) return Refus("Écrivez un message ou joignez un fichier.");
        if (texte.Length > 8000) return Refus("Message trop long (8 000 caractères au plus).");
        var entete = await _depot.EnteteAsync(id, Ct);
        if (entete is null) return NotFound();

        var sam = Sam;
        var equipe = !string.Equals(entete.Value.Auteur, sam, StringComparison.OrdinalIgnoreCase);
        var m = await _depot.AjouterMessageAsync(id, equipe, "APP", sam, Couper(await NomAsync(sam), 200), texte, null, null, null, null, pieces, Ct);
        await _hote.JournaliserAsync("Issue.Message", id, $"Message au signalement #{id} par {m.AuthorName} ({(equipe ? "équipe" : "demandeur")})"
            + (pieces.Count > 0 ? $", {pieces.Count} pièce(s) jointe(s) : {string.Join(", ", pieces.Select(p => p.Nom))}" : ""), Ct);
        if (e.Notify != false)
        {
            var s = (await _depot.LireAsync(id, Ct))!;
            await _courriels.MessageAsync(s, m, equipe ? LienDemandeur(s.App, id) : LienEquipe(id), Ct);
        }
        return Ok(m);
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
        var m = await _depot.AjouterMessageAsync(id, e.FromTeam, "EMAIL", Couper(e.AuthorSam, 128), Couper(e.AuthorName, 200), texte,
            Couper(e.Subject, 300), Couper(e.To, 400), externe, (e.SentUtc ?? DateTime.UtcNow).ToUniversalTime(), Array.Empty<DepotSignalements.Piece>(), Ct);
        return Ok(m);
    }

    // ---- outils ----

    private async Task<bool> PeutVoirAsync(int id)
    {
        if (await AdminAsync()) return true;
        if (!await UsagerAsync()) return false;
        var e = await _depot.EnteteAsync(id, Ct);
        return e is not null && string.Equals(e.Value.Auteur, Sam, StringComparison.OrdinalIgnoreCase);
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
