// Fichier généré depuis D:\Github\Signalements 2ef0301 — ne pas modifier ici (outils\Sync-Signalements.ps1).
using System.IO.Compression;
using System.Security;
using System.Text;

namespace TremblantLifecycle.Api.Signalements;

/// <summary>Les signalements en Excel (.xlsx) sans dépendance : une feuille, ligne 1 = le filtre, ligne 2 = les en-têtes
/// (gras, filtre automatique, figés), une ligne par signalement. Les textes longs se replient dans une colonne de largeur
/// raisonnable.</summary>
public static class ExcelSignalements
{
    private static readonly (string Titre, double Largeur)[] ColonnesBase =
    {
        ("No", 7), ("Date", 17), ("Application", 14), ("Type", 13), ("Statut", 12), ("Titre", 45), ("Signalé par", 22),
        ("Écran", 30), ("Lié à", 22), ("Description", 70), ("Attendu", 50), ("Résolution", 70), ("Commit", 10),
        ("Traité le", 17), ("Traité par", 14), ("Travaux", 70), ("Captures", 9), ("Documents joints", 40), ("Messages", 10),
    };

    // Option AnalyseImpact : l'analyse d'impact, son approbation et la vérification faite, à la suite.
    private static readonly (string Titre, double Largeur)[] ColonnesAnalyse =
    {
        ("Analyse : apport", 50), ("Analyse : chiffres", 50), ("Analyse : écrans", 50), ("Analyse : vérification prévue", 50),
        ("Analyse le", 17), ("Analyse par", 14), ("Approbation", 14), ("Décision le", 17), ("Décision par", 14),
        ("Commentaire du demandeur", 50), ("Vérification faite", 60),
    };

    public static byte[] Construire(ISignalementsHote hote, IReadOnlyList<SignalementDto> lignes, string filtre, bool analyse = false)
    {
        var Colonnes = analyse ? ColonnesBase.Concat(ColonnesAnalyse).ToArray() : ColonnesBase;
        static string Approbation(string? a) => a switch { "EN_ATTENTE" => "En attente", "APPROUVE" => "Approuvée", "PRECISIONS" => "Précisions demandées", _ => "" };
        string App(string? code) => code is null ? "" : hote.Applications.FirstOrDefault(a => string.Equals(a.Code, code, StringComparison.OrdinalIgnoreCase))?.Libelle ?? code;
        static string D(DateTime? d) => d is { } v ? v.ToLocalTime().ToString("yyyy-MM-dd HH:mm") : "";

        var n = Colonnes.Length;
        var der = Lettre(n);
        var x = new StringBuilder();
        x.Append("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>");
        x.Append("<worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\">");
        x.Append("<sheetViews><sheetView workbookViewId=\"0\"><pane ySplit=\"2\" topLeftCell=\"A3\" activePane=\"bottomLeft\" state=\"frozen\"/></sheetView></sheetViews>");
        x.Append("<cols>");
        for (var c = 0; c < n; c++) x.Append($"<col min=\"{c + 1}\" max=\"{c + 1}\" width=\"{Colonnes[c].Largeur.ToString(System.Globalization.CultureInfo.InvariantCulture)}\" customWidth=\"1\"/>");
        x.Append("</cols><sheetData>");
        x.Append("<row r=\"1\">");
        Cellule(x, 1, 1, $"{lignes.Count:N0} signalement(s) — {filtre} — exporté le {DateTime.Now:yyyy-MM-dd HH:mm}", 3);
        x.Append("</row><row r=\"2\">");
        for (var c = 0; c < n; c++) Cellule(x, 2, c + 1, Colonnes[c].Titre, 1);
        x.Append("</row>");
        var r = 3;
        foreach (var s in lignes.OrderBy(l => l.IssueId))
        {
            x.Append($"<row r=\"{r}\">");
            var v = new object?[]
            {
                s.IssueId, D(s.CreatedUtc), App(s.App), TypeSignalement.Libelle(s.Type), Statut.Libelle(s.Status), s.Title,
                s.CreatedByName ?? s.CreatedBySam, s.Screen, s.Reference, s.Description, s.Expected, s.Resolution, s.CommitRef,
                D(s.HandledUtc), s.HandledBySam, s.WorkLog, s.Images.Count, string.Join(" ; ", s.Files.Select(f => f.FileName)), s.MessageCount,
            };
            if (analyse)
                v = v.Concat(new object?[]
                {
                    s.ImpactApport, s.ImpactChiffres, s.ImpactEcrans, s.ImpactVerification, D(s.AnalyseUtc), s.AnalyseBySam,
                    Approbation(s.Approval), D(s.ApprovalUtc), s.ApprovalBySam, s.ApprovalNote, s.VerificationDone,
                }).ToArray();
            for (var c = 0; c < n; c++)
            {
                if (v[c] is int i) x.Append($"<c r=\"{Lettre(c + 1)}{r}\" s=\"2\"><v>{i}</v></c>");
                else if (v[c] is string t && t.Length > 0) Cellule(x, r, c + 1, t, 2);
            }
            x.Append("</row>");
            r++;
        }
        x.Append("</sheetData>");
        if (r > 3) x.Append($"<autoFilter ref=\"A2:{der}{r - 1}\"/>");
        x.Append("</worksheet>");

        var nomDefini = r > 3 ? $"<definedNames><definedName name=\"_xlnm._FilterDatabase\" localSheetId=\"0\" hidden=\"1\">Signalements!$A$2:${der}${r - 1}</definedName></definedNames>" : "";
        var fichiers = new (string Chemin, string Contenu)[]
        {
            ("[Content_Types].xml", "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"><Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Default Extension=\"xml\" ContentType=\"application/xml\"/><Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/><Override PartName=\"/xl/worksheets/sheet1.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/><Override PartName=\"/xl/styles.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml\"/></Types>"),
            ("_rels/.rels", "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"xl/workbook.xml\"/></Relationships>"),
            ("xl/workbook.xml", $"<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"><sheets><sheet name=\"Signalements\" sheetId=\"1\" r:id=\"rId1\"/></sheets>{nomDefini}</workbook>"),
            ("xl/_rels/workbook.xml.rels", "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet1.xml\"/><Relationship Id=\"rId2\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles\" Target=\"styles.xml\"/></Relationships>"),
            ("xl/styles.xml", "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><styleSheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><fonts count=\"3\"><font><sz val=\"11\"/><name val=\"Calibri\"/></font><font><b/><sz val=\"11\"/><name val=\"Calibri\"/></font><font><i/><sz val=\"11\"/><color rgb=\"FF606060\"/><name val=\"Calibri\"/></font></fonts><fills count=\"2\"><fill><patternFill patternType=\"none\"/></fill><fill><patternFill patternType=\"gray125\"/></fill></fills><borders count=\"1\"><border><left/><right/><top/><bottom/><diagonal/></border></borders><cellStyleXfs count=\"1\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\"/></cellStyleXfs><cellXfs count=\"4\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\"/><xf numFmtId=\"0\" fontId=\"1\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyFont=\"1\"/><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyAlignment=\"1\"><alignment vertical=\"top\" wrapText=\"1\"/></xf><xf numFmtId=\"0\" fontId=\"2\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyFont=\"1\"/></cellXfs><cellStyles count=\"1\"><cellStyle name=\"Normal\" xfId=\"0\" builtinId=\"0\"/></cellStyles></styleSheet>"),
            ("xl/worksheets/sheet1.xml", x.ToString()),
        };
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var (chemin, contenu) in fichiers)
            {
                using var w = new StreamWriter(zip.CreateEntry(chemin, CompressionLevel.Optimal).Open(), new UTF8Encoding(false));
                w.Write(contenu);
            }
        return ms.ToArray();
    }

    private static void Cellule(StringBuilder x, int ligne, int colonne, string texte, int style)
    {
        // Excel refuse les caractères de contrôle (sauf tabulation et retours) et coupe à 32 767 caractères.
        var propre = new string(texte.Where(c => c is '\t' or '\n' or '\r' || !char.IsControl(c)).ToArray());
        if (propre.Length > 32000) propre = propre[..32000] + "…";
        x.Append($"<c r=\"{Lettre(colonne)}{ligne}\" t=\"inlineStr\" s=\"{style}\"><is><t xml:space=\"preserve\">{SecurityElement.Escape(propre)}</t></is></c>");
    }

    private static string Lettre(int colonne)
    {
        var s = string.Empty;
        while (colonne > 0) { var m = (colonne - 1) % 26; s = (char)('A' + m) + s; colonne = (colonne - 1) / 26; }
        return s;
    }
}
