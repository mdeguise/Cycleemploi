using TremblantLifecycle.Api.Models.Entities;

namespace TremblantLifecycle.Api.Services;

/// <summary>The banner put at the top of a ticket when a Réactivation asks for a "poste de retour" that is not among the
/// employee's regular positions (RequestEmployee.PositionOutsideHistory). RH must approve before any account is created:
/// the RH - Général Freshdesk ticket says so to RH, the TDX ticket says so to IT. Empty when it does not apply.</summary>
public static class RhApprovalNotice
{
    // Accented letters are fine in the HTML both systems render; only the markup characters need protecting.
    private static string Esc(string s) => s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");

    public static string Html(Request request, bool forIt)
    {
        var outside = request.Employees.Where(e => e.PositionOutsideHistory).ToList();
        if (outside.Count == 0) return "";

        var who = string.Join("<br>", outside.Select(e =>
            $"• <b>{Esc(e.NameSnapshot)}</b> ({Esc(e.WorkdayEmployeeId)}) : poste de retour demandé « <b>{Esc(e.PositionSnapshot ?? "")}</b> »" +
            $"{(string.IsNullOrWhiteSpace(e.PositionWorkdayAtSubmit) ? "" : $", Workday affiche « {Esc(e.PositionWorkdayAtSubmit)} »")}" +
            $"{(string.IsNullOrWhiteSpace(e.PositionAutreCommentaire) ? "" : "<br>&nbsp;&nbsp;<i>Commentaire du gestionnaire :</i> " + Esc(e.PositionAutreCommentaire).Replace("\r\n", "<br>").Replace("\n", "<br>"))}"));

        var action = forIt
            ? "Les TI ne doivent <b>pas créer de compte</b> tant que les RH n'ont pas approuvé la demande. Une note sera ajoutée à ce billet lorsque les RH auront fermé leur billet Freshdesk (RH - Général) ; vérifiez alors dans WebShowMe que le bon poste est affiché."
            : "Les RH doivent vérifier et <b>approuver cette demande avant toute création de compte</b>, puis fermer ce billet : une note sera alors ajoutée au billet TDX des TI pour qu'ils vérifient dans WebShowMe que le bon poste est affiché.";

        return "<p><b>⚠ APPROBATION DES RH REQUISE — avant toute création de compte</b><br>" +
               "Le poste de retour choisi ne fait pas partie des postes réguliers de l'employé (son historique d'emploi : Workday et ancien système, tel qu'affiché dans WebShowMe).<br>" +
               who + "<br>" + action + "</p>";
    }
}
