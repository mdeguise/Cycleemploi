// Fichier généré depuis D:\Github\Signalements 2ef0301 — ne pas modifier ici (outils\Sync-Signalements.ps1).
using System.Text;

namespace TremblantLifecycle.Api.Signalements;

/// <summary>Le signalement en Markdown, prêt à coller dans une session Claude (« Copier pour Claude ») : tout ce qu'il
/// faut pour reproduire et corriger, dans l'ordre où on en a besoin — l'échange compris.</summary>
public static class MarkdownSignalement
{
    /// <param name="lienImage">Comment nommer une capture : URL absolue, ou nom de fichier local (capture-1.png).</param>
    /// <param name="lienDocument">Comment nommer un document joint.</param>
    public static string Construire(ISignalementsHote hote, SignalementDto s, Func<int, ImageDto, string> lienImage,
        Func<int, FichierDto, string> lienDocument, IReadOnlyList<MessageDto> fil, Func<MessageDto, FichierDto, string> lienFichierMessage,
        bool analyseImpact = false)
    {
        var app = s.App is null ? null : hote.Applications.FirstOrDefault(a => string.Equals(a.Code, s.App, StringComparison.OrdinalIgnoreCase))?.Libelle ?? s.App;
        var outil = hote.OutilSuivi is { Length: > 0 } o ? o : null;
        var analyse = analyseImpact && s.Type != "QUESTION";
        var b = new StringBuilder();
        b.AppendLine($"# Signalement #{s.IssueId} — {s.Title}");
        b.AppendLine();
        b.AppendLine($"- **Application :** {hote.NomComplet}{(app is null ? "" : " — " + app)} ({hote.DescriptionDepot(s.App)})");
        b.AppendLine($"- **Type :** {TypeSignalement.Libelle(s.Type)}   **Statut :** {Statut.Libelle(s.Status)}");
        b.AppendLine($"- **Signalé le :** {s.CreatedUtc:yyyy-MM-dd HH:mm} UTC par {s.CreatedByName ?? s.CreatedBySam} ({s.CreatedBySam})");
        if (s.CoRequesters is { Count: > 0 } co) b.AppendLine($"- **Co-demandeur(s) :** {string.Join(", ", co.Select(p => $"{p.Nom} ({p.Sam})"))}");
        if (!string.IsNullOrWhiteSpace(s.Screen)) b.AppendLine($"- **Écran :** {s.Screen}");
        if (!string.IsNullOrWhiteSpace(s.Reference)) b.AppendLine($"- **Lié à :** {s.Reference}");
        if (s.LastEditedUtc is { } e) b.AppendLine($"- **Modifié par son auteur le :** {e:yyyy-MM-dd HH:mm} UTC");
        b.AppendLine();
        if (analyse)
        {
            // SIGNALEMENTS.md §5.2 : analyse d'impact approuvée par la personne qui a signalé AVANT de modifier.
            b.AppendLine("## Consignes (obligatoires) : analyse d'impact approuvée avant de modifier");
            b.AppendLine();
            b.AppendLine(s.Approval == "APPROUVE"
                ? $"**Analyse d'impact APPROUVÉE** le {s.ApprovalUtc:yyyy-MM-dd HH:mm} UTC par {s.ApprovalBySam} : le changement peut être fait, **dans les limites de l'analyse ci-dessous**. S'il faut aller au-delà (autres chiffres, autres écrans), refaire l'analyse et la faire approuver de nouveau."
                : "**NE RIEN MODIFIER (code, base, déploiement) avant que l'analyse d'impact soit approuvée par la personne qui a signalé.** Le serveur refuse « En cours », « À valider » et « Corrigé » tant qu'elle ne l'est pas.");
            b.AppendLine();
            b.AppendLine("1. Comprendre le signalement et lire le code concerné (lecture seule).");
            b.AppendLine("2. Rédiger l'analyse d'impact, en français simple, pour la personne qui a signalé :");
            b.AppendLine("   - **Apport** : ce que le changement va apporter, concrètement.");
            b.AppendLine("   - **Chiffres** : quels chiffres changent (lesquels, dans quel sens, de combien si on peut l'estimer), sur quelles périodes, historique compris ; ou « aucun chiffre touché » et pourquoi.");
            b.AppendLine("   - **Écrans** : écrans, rapports, courriels et exports touchés, et ce qui y change visiblement.");
            b.AppendLine("   - **Vérification** : les contrôles prévus AVANT et APRÈS (requêtes, totaux à comparer, écrans à regarder) qui prouveront que seuls les effets annoncés se produisent.");
            b.AppendLine(outil is not null
                ? $"3. La soumettre : `{outil} -Id {s.IssueId} -Analyse -Apport \"…\" -Chiffres \"…\" -Ecrans \"…\" -Verification \"…\"`, puis ARRÊTER et attendre l'approbation."
                : $"3. La soumettre : `PUT /api/issues/{s.IssueId}/analyse` avec {{ apport, chiffres, ecrans, verification }}, puis ARRÊTER et attendre l'approbation.");
            b.AppendLine("4. Une fois approuvée : relever les chiffres « avant », faire le changement, déployer, relever les chiffres « après » et comparer à l'analyse.");
            b.AppendLine("5. Livrer avec le résultat de cette vérification (Vérification faite), les Travaux et la Résolution. Un écart non annoncé = ne pas livrer : l'expliquer et refaire approuver.");
            b.AppendLine();
            if (!string.IsNullOrWhiteSpace(s.ImpactApport))
            {
                var etat = s.Approval switch { "APPROUVE" => "APPROUVÉE", "EN_ATTENTE" => "en attente d'approbation", "PRECISIONS" => "PRÉCISIONS DEMANDÉES", _ => "—" };
                b.AppendLine($"## Analyse d'impact ({s.AnalyseUtc:yyyy-MM-dd HH:mm} UTC, {s.AnalyseBySam}) — {etat}");
                b.AppendLine($"**Apport :** {s.ImpactApport}");
                b.AppendLine();
                b.AppendLine($"**Chiffres :** {s.ImpactChiffres}");
                b.AppendLine();
                b.AppendLine($"**Écrans :** {s.ImpactEcrans}");
                b.AppendLine();
                b.AppendLine($"**Vérification prévue :** {s.ImpactVerification}");
                if (!string.IsNullOrWhiteSpace(s.ApprovalNote))
                {
                    b.AppendLine();
                    b.AppendLine($"**Commentaire de {s.ApprovalBySam} ({s.ApprovalUtc:yyyy-MM-dd HH:mm} UTC) :** {s.ApprovalNote}");
                }
                b.AppendLine();
            }
            if (!string.IsNullOrWhiteSpace(s.VerificationDone))
            {
                b.AppendLine("## Vérification faite");
                b.AppendLine(s.VerificationDone);
                b.AppendLine();
            }
        }
        b.AppendLine("## Ce qui s'est passé");
        b.AppendLine(s.Description);
        if (!string.IsNullOrWhiteSpace(s.Expected))
        {
            b.AppendLine();
            b.AppendLine("## Ce qui était attendu");
            b.AppendLine(s.Expected);
        }
        if (fil.Count > 0)
        {
            b.AppendLine();
            b.AppendLine("## Échange (ce qui s'est dit et décidé)");
            foreach (var m in fil)
            {
                b.AppendLine();
                var qui = m.AuthorName ?? (m.FromTeam ? "Équipe" : s.CreatedByName ?? s.CreatedBySam);
                b.AppendLine($"**{m.CreatedUtc:yyyy-MM-dd HH:mm} UTC — {qui} ({(m.FromTeam ? "équipe" : "demandeur")}{(m.Channel == "EMAIL" ? ", courriel" : "")}){(string.IsNullOrWhiteSpace(m.EmailSubject) ? "" : " — " + m.EmailSubject)}**");
                b.AppendLine(m.Body);
                foreach (var f in m.Files ?? new List<FichierDto>()) b.AppendLine($"- Pièce jointe : {lienFichierMessage(m, f)}");
            }
        }
        if (s.Images.Count > 0)
        {
            b.AppendLine();
            b.AppendLine("## Captures d'écran");
            for (var i = 0; i < s.Images.Count; i++) b.AppendLine($"- Capture {i + 1} : {lienImage(i + 1, s.Images[i])}");
        }
        if (s.Files.Count > 0)
        {
            b.AppendLine();
            b.AppendLine("## Documents joints");
            for (var i = 0; i < s.Files.Count; i++) b.AppendLine($"- Document {i + 1} : {lienDocument(i + 1, s.Files[i])}");
        }
        if (!string.IsNullOrWhiteSpace(s.Context))
        {
            b.AppendLine();
            b.AppendLine("## Contexte technique capté automatiquement");
            b.AppendLine("```json");
            b.AppendLine(s.Context);
            b.AppendLine("```");
        }
        if (s.Status != Statut.Nouveau || !string.IsNullOrWhiteSpace(s.WorkLog))
        {
            b.AppendLine();
            b.AppendLine("## Suivi");
            if (s.HandledUtc is { } h) b.AppendLine($"- Traité le {h:yyyy-MM-dd HH:mm} UTC par {s.HandledBySam}");
            if (!string.IsNullOrWhiteSpace(s.CommitRef)) b.AppendLine($"- Commit : {s.CommitRef}");
            if (!string.IsNullOrWhiteSpace(s.Resolution)) b.AppendLine($"- {s.Resolution}");
            if (!string.IsNullOrWhiteSpace(s.WorkLog))
            {
                b.AppendLine();
                b.AppendLine("Modifications apportées (Travaux) :");
                b.AppendLine(s.WorkLog);
            }
        }
        b.AppendLine();
        b.AppendLine("## Pour fermer");
        b.AppendLine(analyse
            ? "Après avoir déployé et vérifié, journalise ce qui a été modifié et ce que la vérification a montré (obligatoire pour « À valider » et « Corrigé ») :"
            : "Après avoir déployé, journalise ce qui a été modifié (obligatoire pour « À valider » et « Corrigé ») :");
        b.AppendLine(outil is not null
            ? $"`{outil} -Id {s.IssueId} -Statut A_VALIDER -Commit <sha> -Resolution \"<ce que la personne lira>\" -Travaux \"<fichiers et logique modifiés>\"{(analyse ? " -VerificationFaite \"<chiffres et écrans avant / après>\"" : "")}`"
            : $"`PUT /api/issues/{s.IssueId}` avec {{ status: \"A_VALIDER\", commitRef, resolution, workLog{(analyse ? ", verificationDone" : "")} }}");
        return b.ToString();
    }
}
