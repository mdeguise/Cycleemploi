using System.Text;
using System.Text.RegularExpressions;

namespace TremblantLifecycle.Api.Services;

/// <summary>Reads the note that the Power Automate flow « CYCLE EMPLOI WEBHOOK » adds to the RH - Général Freshdesk ticket
/// once the EAM task exists: « Tâche EAM créée : WREF000018039 | Demande : REA-2026-00925 | Employé : Louise Picard ».
/// Changing that text in the flow means changing it here. The request number AND the employee name must both match: a
/// batch termination puts several employees (one EAM task each) on the same Freshdesk ticket.</summary>
public static partial class EamNoteParser
{
    [GeneratedRegex(@"Tâche EAM créée ?: ?(?<wref>WREF\d+) ?\| ?Demande ?: ?(?<demande>[^ |]+) ?\| ?Employé ?: ?(?<nom>.+)", RegexOptions.IgnoreCase)]
    private static partial Regex Note();

    /// <summary>The WREF number of the newest matching note (notes are given oldest first), or null.</summary>
    public static string? Find(IEnumerable<string> notes, string requestNumber, string employeeName)
    {
        var name = Normalize(employeeName);
        string? found = null;
        foreach (var note in notes)
        {
            var m = Note().Match(Normalize(note));
            if (!m.Success) continue;
            if (!string.Equals(m.Groups["demande"].Value, requestNumber, StringComparison.OrdinalIgnoreCase)) continue;
            if (!string.Equals(m.Groups["nom"].Value, name, StringComparison.OrdinalIgnoreCase)) continue;
            found = m.Groups["wref"].Value.ToUpperInvariant();
        }
        return found;
    }

    /// <summary>One space wherever there was any run of whitespace (Freshdesk adds line breaks and non-breaking spaces),
    /// accents in their composed form.</summary>
    private static string Normalize(string? s) =>
        Whitespace().Replace((s ?? "").Normalize(NormalizationForm.FormC), " ").Trim();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}
