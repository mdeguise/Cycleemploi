// Fichier généré depuis D:\Github\Signalements 45061ee — ne pas modifier ici (outils\Sync-Signalements.ps1).
using System.IO.Compression;
using System.Text;

namespace TremblantLifecycle.Api.Signalements;

/// <summary>Les états (SIGNALEMENTS.md §2). Les codes sont ceux de la colonne IssueReport.Status : ne pas les changer
/// (la copie centrale vers Le Guichet les lit).</summary>
public static class Statut
{
    public const string Nouveau = "NEW";
    public const string EnCours = "IN_PROGRESS";
    /// <summary>Livré : la personne qui a signalé confirme avant « Corrigé ».</summary>
    public const string AValider = "A_VALIDER";
    public const string Corrige = "FIXED";
    public const string Rejete = "REJECTED";
    public const string Doublon = "DUPLICATE";
    public static readonly string[] Tous = { Nouveau, EnCours, AValider, Corrige, Rejete, Doublon };

    public static bool EstFerme(string s) => s is Corrige or Rejete or Doublon;

    public static string Libelle(string s) => s switch
    {
        Nouveau => "Nouveau",
        EnCours => "En cours",
        AValider => "À valider",
        Corrige => "Corrigé",
        Rejete => "Rejeté",
        Doublon => "Doublon",
        _ => s,
    };
}

public static class TypeSignalement
{
    public static readonly string[] Tous = { "BUG", "IMPROVEMENT", "QUESTION" };

    public static string Libelle(string t) => t switch
    {
        "BUG" => "Bogue",
        "IMPROVEMENT" => "Amélioration",
        "QUESTION" => "Question",
        _ => t,
    };
}

/// <summary>Les pièces jointes : le type vient de l'extension (jamais du navigateur), le contenu doit correspondre au
/// format annoncé (un .exe renommé est refusé), le nom est nettoyé (il revient tel quel dans l'en-tête de
/// téléchargement). Un fichier sans extension (rapports d'Apropos) prend celle que son contenu indique.</summary>
public static class PiecesJointes
{
    private static readonly string[] TypesCapture = { "image/png", "image/jpeg", "image/webp" };

    /// <summary>Documents joints au signalement.</summary>
    public static readonly Dictionary<string, string> TypesDocument = new(StringComparer.OrdinalIgnoreCase)
    {
        [".pdf"] = "application/pdf",
        [".doc"] = "application/msword",
        [".docx"] = "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
        [".xls"] = "application/vnd.ms-excel",
        [".xlsx"] = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
        [".txt"] = "text/plain",
    };

    /// <summary>Pièces jointes d'un message de l'échange : les documents, plus CSV et images.</summary>
    public static readonly Dictionary<string, string> TypesMessage = new(TypesDocument, StringComparer.OrdinalIgnoreCase)
    {
        [".csv"] = "text/csv",
        [".png"] = "image/png", [".jpg"] = "image/jpeg", [".jpeg"] = "image/jpeg", [".gif"] = "image/gif", [".webp"] = "image/webp",
    };

    public static string Kb(long n) => n >= 1024 * 1024 ? $"{n / 1024d / 1024d:0.#} Mo" : $"{Math.Max(1, n / 1024)} Ko";

    /// <summary>Une capture d'écran collée (data URL PNG, JPEG ou WebP).</summary>
    public static (string Mime, byte[] Octets)? Capture(string? dataUrl, int maxOctets, out string erreur)
    {
        erreur = string.Empty;
        var d = dataUrl ?? string.Empty;
        var virgule = d.IndexOf(',');
        var pointVirgule = d.IndexOf(';');
        if (!d.StartsWith("data:", StringComparison.Ordinal) || virgule < 0 || pointVirgule < 0 || pointVirgule > virgule || !d[..virgule].EndsWith(";base64", StringComparison.Ordinal))
        { erreur = "Capture d'écran illisible."; return null; }
        var mime = d[5..pointVirgule].ToLowerInvariant();
        if (!TypesCapture.Contains(mime)) { erreur = "Les captures doivent être des images PNG, JPEG ou WebP."; return null; }
        byte[] octets;
        try { octets = Convert.FromBase64String(d[(virgule + 1)..]); }
        catch (FormatException) { erreur = "Capture d'écran illisible."; return null; }
        if (octets.Length > maxOctets) { erreur = $"Une capture dépasse {Kb(maxOctets)}."; return null; }
        if (!Conforme(mime switch { "image/jpeg" => ".jpg", "image/webp" => ".webp", _ => ".png" }, octets))
        { erreur = "Le contenu d'une capture ne correspond pas à une image."; return null; }
        return (mime, octets);
    }

    /// <summary>Un fichier joint (document du signalement, ou pièce d'un message selon <paramref name="types"/>).</summary>
    public static (string Nom, string Mime, byte[] Octets)? Fichier(string? nomFichier, string? dataUrl,
        Dictionary<string, string> types, int maxOctets, out string erreur)
    {
        erreur = string.Empty;
        var nom = new string((Path.GetFileName((nomFichier ?? string.Empty).Replace('\\', '/')) ?? string.Empty)
            .Where(c => !char.IsControl(c) && c is not ('"' or '<' or '>' or '|' or ':' or '*' or '?' or '/' or '\\')).ToArray()).Trim();
        if (nom.Length > 150) nom = nom[^150..];
        var ext = Path.GetExtension(nom);
        if (nom.Length > 0 && ext.Length == 0) { ext = Deviner(dataUrl, types); nom += ext; }
        if (nom.Length == 0 || !types.TryGetValue(ext, out var mime))
        {
            erreur = types.ContainsKey(".png")
                ? $"« {(nom.Length == 0 ? "fichier" : nom)} » : types acceptés = images (png, jpg, gif, webp), PDF, Word (.doc, .docx), Excel (.xls, .xlsx), CSV et texte (.txt). Un fichier sans extension est accepté quand son contenu est un texte, un PDF, une image ou un document Office."
                : "Documents acceptés : PDF, Word (.doc, .docx), Excel (.xls, .xlsx) et texte (.txt).";
            return null;
        }
        var d = dataUrl ?? string.Empty;
        var virgule = d.IndexOf(',');
        if (!d.StartsWith("data:", StringComparison.Ordinal) || virgule < 0 || !d[..virgule].EndsWith(";base64", StringComparison.Ordinal))
        { erreur = $"Le fichier « {nom} » est illisible."; return null; }
        byte[] octets;
        try { octets = Convert.FromBase64String(d[(virgule + 1)..]); }
        catch (FormatException) { erreur = $"Le fichier « {nom} » est illisible."; return null; }
        if (octets.Length == 0) { erreur = $"Le fichier « {nom} » est vide."; return null; }
        if (octets.Length > maxOctets) { erreur = $"Le fichier « {nom} » dépasse {Kb(maxOctets)}."; return null; }
        if (!Conforme(ext.ToLowerInvariant(), octets))
        { erreur = $"Le contenu de « {nom} » ne correspond pas à un fichier {ext.TrimStart('.').ToUpperInvariant()} valide."; return null; }
        return (nom, mime, octets);
    }

    /// <summary>L'extension que le contenu indique (PDF, image, Office, sinon texte) ; "" si rien ne convient.</summary>
    private static string Deviner(string? dataUrl, Dictionary<string, string> permis)
    {
        var d = dataUrl ?? string.Empty;
        var virgule = d.IndexOf(',');
        if (virgule < 0) return string.Empty;
        byte[] b;
        try { b = Convert.FromBase64String(d[(virgule + 1)..]); } catch (FormatException) { return string.Empty; }
        foreach (var ext in new[] { ".pdf", ".png", ".jpg", ".gif", ".webp", ".docx", ".xlsx", ".txt" })
            if (permis.ContainsKey(ext) && Conforme(ext, b)) return ext;
        return string.Empty;
    }

    private static bool Texte(byte[] b) =>
        Array.IndexOf(b, (byte)0, 0, Math.Min(b.Length, 8192)) < 0 && !(b.Length > 1 && b[0] == 0x4D && b[1] == 0x5A);

    public static bool Conforme(string ext, byte[] b)
    {
        switch (ext)
        {
            case ".png": return b.Length > 8 && b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47;
            case ".jpg":
            case ".jpeg": return b.Length > 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF;
            case ".gif": return b.Length > 6 && b[0] == 0x47 && b[1] == 0x49 && b[2] == 0x46 && b[3] == 0x38;
            case ".webp": return b.Length > 12 && b[0] == 0x52 && b[1] == 0x49 && b[2] == 0x46 && b[3] == 0x46 && b[8] == 0x57 && b[9] == 0x45 && b[10] == 0x42 && b[11] == 0x50;
            case ".csv":
            case ".txt": return Texte(b);
            case ".pdf": return Encoding.ASCII.GetString(b, 0, Math.Min(b.Length, 1024)).Contains("%PDF-", StringComparison.Ordinal);
            case ".doc":
            case ".xls":   // conteneur OLE2
                return b.Length > 8 && b[0] == 0xD0 && b[1] == 0xCF && b[2] == 0x11 && b[3] == 0xE0 && b[4] == 0xA1 && b[5] == 0xB1 && b[6] == 0x1A && b[7] == 0xE1;
            case ".docx":
            case ".xlsx":  // zip Office : [Content_Types].xml et le dossier du format
                if (b.Length < 4 || b[0] != 0x50 || b[1] != 0x4B) return false;
                try
                {
                    using var zip = new ZipArchive(new MemoryStream(b), ZipArchiveMode.Read);
                    var dossier = ext == ".docx" ? "word/" : "xl/";
                    return zip.Entries.Any(e => e.FullName == "[Content_Types].xml") && zip.Entries.Any(e => e.FullName.StartsWith(dossier, StringComparison.Ordinal));
                }
                catch (InvalidDataException) { return false; }
            default: return false;
        }
    }

    public static string ExtensionImage(string mime) => mime switch { "image/jpeg" => ".jpg", "image/webp" => ".webp", "image/gif" => ".gif", _ => ".png" };
}
