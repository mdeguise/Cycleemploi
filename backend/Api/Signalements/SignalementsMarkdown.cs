// Fichier généré depuis D:\Github\Signalements 45061ee — ne pas modifier ici (outils\Sync-Signalements.ps1).
using System.Text;

namespace TremblantLifecycle.Api.Signalements;

/// <summary>Le signalement en Markdown, prêt à coller dans une session Claude (« Copier pour Claude ») : tout ce qu'il
/// faut pour reproduire et corriger, dans l'ordre où on en a besoin — l'échange compris.</summary>
public static class MarkdownSignalement
{
    /// <param name="lienImage">Comment nommer une capture : URL absolue, ou nom de fichier local (capture-1.png).</param>
    /// <param name="lienDocument">Comment nommer un document joint.</param>
    public static string Construire(ISignalementsHote hote, SignalementDto s, Func<int, ImageDto, string> lienImage,
        Func<int, FichierDto, string> lienDocument, IReadOnlyList<MessageDto> fil, Func<MessageDto, FichierDto, string> lienFichierMessage)
    {
        var app = s.App is null ? null : hote.Applications.FirstOrDefault(a => string.Equals(a.Code, s.App, StringComparison.OrdinalIgnoreCase))?.Libelle ?? s.App;
        var b = new StringBuilder();
        b.AppendLine($"# Signalement #{s.IssueId} — {s.Title}");
        b.AppendLine();
        b.AppendLine($"- **Application :** {hote.NomComplet}{(app is null ? "" : " — " + app)} ({hote.DescriptionDepot(s.App)})");
        b.AppendLine($"- **Type :** {TypeSignalement.Libelle(s.Type)}   **Statut :** {Statut.Libelle(s.Status)}");
        b.AppendLine($"- **Signalé le :** {s.CreatedUtc:yyyy-MM-dd HH:mm} UTC par {s.CreatedByName ?? s.CreatedBySam} ({s.CreatedBySam})");
        if (!string.IsNullOrWhiteSpace(s.Screen)) b.AppendLine($"- **Écran :** {s.Screen}");
        if (!string.IsNullOrWhiteSpace(s.Reference)) b.AppendLine($"- **Lié à :** {s.Reference}");
        if (s.LastEditedUtc is { } e) b.AppendLine($"- **Modifié par son auteur le :** {e:yyyy-MM-dd HH:mm} UTC");
        b.AppendLine();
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
        b.AppendLine("Après avoir déployé, journalise ce qui a été modifié (obligatoire pour « À valider » et « Corrigé ») :");
        b.AppendLine(hote.OutilSuivi is { Length: > 0 } outil
            ? $"`{outil} -Id {s.IssueId} -Statut A_VALIDER -Commit <sha> -Resolution \"<ce que la personne lira>\" -Travaux \"<fichiers et logique modifiés>\"`"
            : $"`PUT /api/issues/{s.IssueId}` avec {{ status: \"A_VALIDER\", commitRef, resolution, workLog }}");
        return b.ToString();
    }
}
