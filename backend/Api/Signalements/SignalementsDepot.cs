// Fichier généré depuis D:\Github\Signalements bda7dc6 — ne pas modifier ici (outils\Sync-Signalements.ps1).
using System.Data;
using System.Text;
using Microsoft.Data.SqlClient;

namespace TremblantLifecycle.Api.Signalements;

/// <summary>
/// Accès aux tables du module, en ADO.NET simple : dbo.IssueReport, dbo.IssueReportImage, dbo.IssueReportMessage et
/// dbo.IssueReportMessageFile (sql\ du module) — noms par défaut, remplacés par ceux des options (autre schéma, tables au
/// pluriel) dans toute requête : elles passent toutes par Commande(...) ou NomsTables.Appliquer. Les colonnes sont toujours nommées (jamais SELECT *). Les insertions lisent
/// l'identifiant par SCOPE_IDENTITY() : une table avec un déclencheur d'audit refuse OUTPUT sans INTO.
/// </summary>
public sealed class DepotSignalements
{
    private readonly SignalementsOptions _o;
    private readonly ISignalementsHote _hote;
    private static volatile bool _schemaVerifie;

    public DepotSignalements(SignalementsOptions o, ISignalementsHote hote) { _o = o; _hote = hote; }

    // Colonnes que le module exige (sql\01 à 03). Vérifiées une fois : une base pas encore migrée donne un message clair.
    private static readonly (string Table, string Colonne)[] Exigees =
    {
        ("IssueReport", "App"), ("IssueReport", "Reference"), ("IssueReport", "WorkLog"), ("IssueReport", "LastEditedUtc"),
        ("IssueReport", "EditedSinceReview"), ("IssueReportImage", "FileName"), ("IssueReportMessage", "Channel"),
        ("IssueReportMessage", "ExternalId"), ("IssueReportMessageFile", "Content"),
    };

    // Option AnalyseImpact (sql\06) : exigées seulement si l'application l'active ; une base sans 06 sert sinon.
    private static readonly (string Table, string Colonne)[] ExigeesAnalyse =
    {
        ("IssueReport", "ImpactApport"), ("IssueReport", "ImpactChiffres"), ("IssueReport", "ImpactEcrans"),
        ("IssueReport", "ImpactVerification"), ("IssueReport", "AnalyseUtc"), ("IssueReport", "AnalyseBySam"),
        ("IssueReport", "Approval"), ("IssueReport", "ApprovalUtc"), ("IssueReport", "ApprovalBySam"),
        ("IssueReport", "ApprovalNote"), ("IssueReport", "VerificationDone"),
    };

    // Option CoDemandeurs (sql\07).
    private static readonly (string Table, string Colonne)[] ExigeesCoDemandeurs =
        { ("IssueReportCoRequester", "Sam"), ("IssueReportCoRequester", "Name") };

    /// <summary>Préfixe d'ExternalId d'un message « livraison » (jamais celui d'un courriel consigné).</summary>
    public const string PrefixeLivraison = "livraison:";

    /// <summary>États de l'analyse d'impact (colonne Approval) : pas des codes d'état du signalement.</summary>
    public const string AnalyseEnAttente = "EN_ATTENTE";
    public const string AnalyseApprouvee = "APPROUVE";
    public const string AnalysePrecisions = "PRECISIONS";

    public async Task<SqlConnection> OuvrirAsync(CancellationToken ct)
    {
        var cn = new SqlConnection(_o.ChaineConnexion);
        try
        {
            await cn.OpenAsync(ct);
            await _hote.PreparerConnexionAsync(cn, ct);
            if (!_schemaVerifie)
            {
                await using var cmd = cn.CreateCommand();
                // COL_LENGTH sur le nom complet : les tables peuvent être dans un autre schéma ou porter un autre nom (options).
                cmd.CommandText = "SELECT x.n FROM (VALUES " + string.Join(", ", Exigees.Concat(_o.AnalyseImpact ? ExigeesAnalyse : []).Concat(_o.CoDemandeurs ? ExigeesCoDemandeurs : []).Select(e =>
                    $"(N'{NomsTables.Complet(_o, e.Table)}.[{e.Colonne}]', N'{NomsTables.Complet(_o, e.Table)}', N'{e.Colonne}')"))
                    + ") x (n, t, c) WHERE COL_LENGTH(x.t, x.c) IS NULL";
                var manque = new List<string>();
                await using (var r = await cmd.ExecuteReaderAsync(ct)) while (await r.ReadAsync(ct)) manque.Add(r.GetString(0));
                if (manque.Count > 0)
                    throw new InvalidOperationException($"Signalements : la base n'est pas à jour (manque {string.Join(", ", manque)}). Exécuter les scripts sql du module.");
                _schemaVerifie = true;
            }
            return cn;
        }
        catch
        {
            await cn.DisposeAsync();
            throw;
        }
    }

    // ---- Lecture des signalements -------------------------------------------------------------------------------

    /// <summary>Un filtre SQL sur l'alias « i » (dbo.IssueReport) et ses paramètres.</summary>
    public sealed class Filtre
    {
        internal readonly StringBuilder Sql = new("1 = 1");
        internal readonly List<SqlParameter> Parametres = new();
        private int _n;

        public static Filtre Un(int id) { var f = new Filtre(); f.Et("i.IssueId = {0}", SqlDbType.Int, id); return f; }
        public static Filtre DeLAuteur(string sam) { var f = new Filtre(); f.Et("i.CreatedBySam = {0}", SqlDbType.NVarChar, sam); return f; }
        /// <summary>Ses signalements : ceux qu'elle a faits et, avec l'option CoDemandeurs, ceux où elle est co-demandeur.</summary>
        public static Filtre DeLaPersonne(string sam, bool coDemandeurs)
        {
            if (!coDemandeurs) return DeLAuteur(sam);
            var f = new Filtre();
            f.Et("(i.CreatedBySam = {0} OR EXISTS (SELECT 1 FROM dbo.IssueReportCoRequester co WHERE co.IssueId = i.IssueId AND co.Sam = {0}))", SqlDbType.NVarChar, sam);
            return f;
        }

        /// <summary>open = à traiter par l'équipe : Nouveau + En cours, et tout signalement dont le demandeur a répondu depuis
        /// le dernier traitement (une réponse sur « À valider » ou après la fermeture ne se perd plus) ; rejected = Rejeté +
        /// Doublon ; un code ; vide = tous.</summary>
        public Filtre Etat(string? etat)
        {
            if (string.Equals(etat, "open", StringComparison.OrdinalIgnoreCase)) Sql.Append($" AND {AtraiterSql}");
            else if (string.Equals(etat, "rejected", StringComparison.OrdinalIgnoreCase)) Sql.Append(" AND i.[Status] IN ('REJECTED', 'DUPLICATE')");
            else if (!string.IsNullOrWhiteSpace(etat)) Et("i.[Status] = {0}", SqlDbType.VarChar, etat.Trim().ToUpperInvariant());
            return this;
        }

        /// <summary>Chaque mot doit se trouver quelque part : numéro (#104 ou 104), titre, description, attendu, demandeur,
        /// écran, référence, résolution, travaux, ou un message de l'échange.</summary>
        public Filtre Recherche(string? q)
        {
            foreach (var brut in (q ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Take(8))
            {
                var mot = brut.TrimStart('#');
                if (mot.Length == 0) continue;
                var n = Param(SqlDbType.Int, int.TryParse(mot, out var no) ? no : DBNull.Value);
                var t = Param(SqlDbType.NVarChar, "%" + mot.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_").Replace("[", "\\[") + "%");
                string Like(string col) => $"{col} LIKE {t} ESCAPE '\\'";
                Sql.Append($" AND (i.IssueId = {n} OR {Like("i.Title")} OR {Like("i.[Description]")} OR {Like("i.Expected")}"
                    + $" OR {Like("i.CreatedByName")} OR {Like("i.CreatedBySam")} OR {Like("i.Screen")} OR {Like("i.Reference")}"
                    + $" OR {Like("i.Resolution")} OR {Like("i.WorkLog")}"
                    + $" OR EXISTS (SELECT 1 FROM dbo.IssueReportMessage rm WHERE rm.IssueId = i.IssueId AND {Like("rm.Body")}))");
            }
            return this;
        }

        private void Et(string gabarit, SqlDbType type, object valeur) => Sql.Append(" AND ").Append(string.Format(gabarit, Param(type, valeur)));

        private string Param(SqlDbType type, object valeur)
        {
            var nom = $"@f{_n++}";
            Parametres.Add(new SqlParameter(nom, type) { Value = valeur, Size = type is SqlDbType.NVarChar or SqlDbType.VarChar ? 4000 : 0 });
            return nom;
        }

        internal void Ajouter(SqlCommand cmd)
        {
            foreach (var p in Parametres) cmd.Parameters.Add(((ICloneable)p).Clone());
        }
    }

    /// <summary>Le dernier message vient du demandeur et suit le dernier traitement (HandledUtc). 5 s de marge : « C'est
    /// réglé » / « Ce n'est pas réglé » est inscrit avec le changement de statut, à la seconde près. Sur l'alias « i ».</summary>
    internal const string ReponseRecueSql = @"EXISTS (SELECT 1 FROM (SELECT TOP (1) rr.FromTeam, rr.CreatedUtc FROM dbo.IssueReportMessage rr
        WHERE rr.IssueId = i.IssueId ORDER BY rr.CreatedUtc DESC, rr.MessageId DESC) d
        WHERE d.FromTeam = 0 AND (i.HandledUtc IS NULL OR d.CreatedUtc > DATEADD(SECOND, 5, i.HandledUtc)))";

    /// <summary>À traiter par l'équipe : Nouveau, En cours, ou une réponse du demandeur reçue (quel que soit le statut).</summary>
    internal const string AtraiterSql = "(i.[Status] IN ('NEW', 'IN_PROGRESS') OR " + ReponseRecueSql + ")";

    private const string Colonnes = @"i.IssueId, i.CreatedUtc, i.CreatedBySam, i.CreatedByName, i.App, i.[Type], i.Title, i.[Description],
       i.Expected, i.Screen, i.Reference, i.Context, i.[Status], i.Resolution, i.CommitRef, i.HandledUtc, i.HandledBySam, i.WorkLog,
       i.LastEditedUtc, i.EditedSinceReview,
       (SELECT COUNT(*) FROM dbo.IssueReportMessage cm WHERE cm.IssueId = i.IssueId) AS MessageCount,
       lm.CreatedUtc AS LastMessageUtc, CAST(ISNULL(lm.FromTeam, 0) AS bit) AS LastMessageFromTeam,
       -- Une question posée par l'équipe DEPUIS le dernier message du demandeur (pas seulement dans le dernier message :
       -- un complément sans « ? » ne l'efface pas). Le « ?issue=12 » d'un lien n'est pas une question.
       CAST(CASE WHEN lm.FromTeam = 1 AND EXISTS (SELECT 1 FROM dbo.IssueReportMessage q WHERE q.IssueId = i.IssueId AND q.FromTeam = 1
                 AND ISNULL(q.ExternalId, N'') NOT LIKE N'livraison:%' AND CHARINDEX(N'?', REPLACE(q.Body, N'?issue=', N'')) > 0
                 AND NOT EXISTS (SELECT 1 FROM dbo.IssueReportMessage r WHERE r.IssueId = i.IssueId AND r.FromTeam = 0 AND r.CreatedUtc >= q.CreatedUtc))
            THEN 1 ELSE 0 END AS bit) AS LastMessageAsks";

    // Lues seulement avec l'option AnalyseImpact (sql\06), à la suite (positions 24 à 34).
    private const string ColonnesAnalyse = @",
       i.ImpactApport, i.ImpactChiffres, i.ImpactEcrans, i.ImpactVerification, i.AnalyseUtc, i.AnalyseBySam,
       i.Approval, i.ApprovalUtc, i.ApprovalBySam, i.ApprovalNote, i.VerificationDone";

    public async Task<List<SignalementDto>> ListerAsync(Filtre f, CancellationToken ct)
    {
        await using var cn = await OuvrirAsync(ct);
        await using var cmd = cn.CreateCommand();
        cmd.CommandText = NomsTables.Appliquer(_o, $@"
SELECT {Colonnes}{(_o.AnalyseImpact ? ColonnesAnalyse : "")}
FROM dbo.IssueReport i
OUTER APPLY (SELECT TOP (1) m.CreatedUtc, m.FromTeam, m.Body, m.ExternalId FROM dbo.IssueReportMessage m
             WHERE m.IssueId = i.IssueId ORDER BY m.CreatedUtc DESC, m.MessageId DESC) lm
WHERE {f.Sql}
ORDER BY CASE i.[Status] WHEN 'NEW' THEN 0 WHEN 'IN_PROGRESS' THEN 1 WHEN 'A_VALIDER' THEN 2 ELSE 3 END, i.CreatedUtc DESC;

SELECT x.ImageId, x.IssueId, x.MimeType, x.FileName, x.Size
FROM dbo.IssueReportImage x
WHERE x.IssueId IN (SELECT i.IssueId FROM dbo.IssueReport i WHERE {f.Sql})
ORDER BY x.IssueId, x.Ordinal, x.ImageId;{(_o.CoDemandeurs ? $@"
SELECT c.IssueId, c.Sam, c.Name FROM dbo.IssueReportCoRequester c
WHERE c.IssueId IN (SELECT i.IssueId FROM dbo.IssueReport i WHERE {f.Sql})
ORDER BY c.IssueId, c.Name;" : "")}");
        f.Ajouter(cmd);
        var liste = new List<SignalementDto>();
        var parId = new Dictionary<int, SignalementDto>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            var s = new SignalementDto(
                r.GetInt32(0), Utc(r.GetDateTime(1)), r.GetString(2), Texte(r, 3), Texte(r, 4), r.GetString(5), r.GetString(6), r.GetString(7),
                Texte(r, 8), Texte(r, 9), Texte(r, 10), Texte(r, 11), r.GetString(12), Texte(r, 13), Texte(r, 14), Date(r, 15), Texte(r, 16), Texte(r, 17),
                new List<ImageDto>(), new List<FichierDto>(), Date(r, 18), !r.IsDBNull(19) && r.GetBoolean(19),
                r.GetInt32(20), Date(r, 21), r.GetBoolean(22), r.GetBoolean(23));
            if (_o.AnalyseImpact)
                s = s with
                {
                    ImpactApport = Texte(r, 24), ImpactChiffres = Texte(r, 25), ImpactEcrans = Texte(r, 26), ImpactVerification = Texte(r, 27),
                    AnalyseUtc = Date(r, 28), AnalyseBySam = Texte(r, 29), Approval = Texte(r, 30), ApprovalUtc = Date(r, 31),
                    ApprovalBySam = Texte(r, 32), ApprovalNote = Texte(r, 33), VerificationDone = Texte(r, 34),
                };
            if (_o.CoDemandeurs) s = s with { CoRequesters = new List<Personne>() };
            liste.Add(s);
            parId[s.IssueId] = s;
        }
        await r.NextResultAsync(ct);
        while (await r.ReadAsync(ct))
        {
            if (!parId.TryGetValue(r.GetInt32(1), out var s)) continue;
            var mime = r.GetString(2);
            if (mime.StartsWith("image/", StringComparison.OrdinalIgnoreCase)) s.Images.Add(new ImageDto(r.GetInt32(0), mime));
            else s.Files.Add(new FichierDto(r.GetInt32(0), Texte(r, 3) ?? "document", mime, r.GetInt32(4)));
        }
        if (_o.CoDemandeurs)
        {
            await r.NextResultAsync(ct);
            while (await r.ReadAsync(ct))
                if (parId.TryGetValue(r.GetInt32(0), out var s)) s.CoRequesters!.Add(new Personne(r.GetString(1), Texte(r, 2) ?? r.GetString(1)));
        }
        return liste;
    }

    public async Task<SignalementDto?> LireAsync(int id, CancellationToken ct) => (await ListerAsync(Filtre.Un(id), ct)).FirstOrDefault();

    public async Task<int> NombreOuvertsAsync(CancellationToken ct)
    {
        await using var cn = await OuvrirAsync(ct);
        await using var cmd = cn.CreateCommand();
        cmd.CommandText = NomsTables.Appliquer(_o, $"SELECT COUNT(*) FROM dbo.IssueReport i WHERE {AtraiterSql}");
        return (int)(await cmd.ExecuteScalarAsync(ct))!;
    }

    /// <summary>Le demandeur écrit sur un correctif « À valider » sans dire si c'est réglé : le signalement revient
    /// « En cours », chez l'équipe, pour qu'elle traite la réponse (Carol, 2026-12-10). HandledUtc est gardé : la
    /// réponse reste « reçue depuis le traitement ». False si le signalement n'était pas « À valider ».</summary>
    public async Task<bool> RendreAEquipeAsync(int id, CancellationToken ct)
    {
        await using var cn = await OuvrirAsync(ct);
        await using var cmd = Commande(cn, "UPDATE dbo.IssueReport SET [Status] = 'IN_PROGRESS' WHERE IssueId = @id AND [Status] = 'A_VALIDER'",
            ("@id", SqlDbType.Int, id));
        return await cmd.ExecuteNonQueryAsync(ct) == 1;
    }

    /// <summary>Auteur et état, pour les contrôles d'accès ; null si le signalement n'existe pas. Approval et
    /// VerificationDone : null sans l'option AnalyseImpact.</summary>
    public async Task<(string Auteur, string Statut, string Titre, string? WorkLog, string Type, string? Approval, string? VerificationDone)?> EnteteAsync(int id, CancellationToken ct)
    {
        await using var cn = await OuvrirAsync(ct);
        await using var cmd = Commande(cn, "SELECT CreatedBySam, [Status], Title, WorkLog, [Type]"
            + (_o.AnalyseImpact ? ", Approval, VerificationDone" : ", CAST(NULL AS varchar(12)), CAST(NULL AS nvarchar(max))")
            + " FROM dbo.IssueReport WHERE IssueId = @id", ("@id", SqlDbType.Int, id));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        if (!await r.ReadAsync(ct)) return null;
        return (r.GetString(0), r.GetString(1), r.GetString(2), Texte(r, 3), r.GetString(4), Texte(r, 5), Texte(r, 6));
    }

    /// <summary>Le contenu d'une pièce du signalement : une image (<paramref name="image"/>) ou un document.</summary>
    public async Task<(string Mime, string? Nom, byte[] Contenu)?> PieceAsync(int id, int pieceId, bool image, CancellationToken ct)
    {
        await using var cn = await OuvrirAsync(ct);
        await using var cmd = Commande(cn,
            $"SELECT MimeType, FileName, Content FROM dbo.IssueReportImage WHERE IssueId = @id AND ImageId = @p AND MimeType {(image ? "" : "NOT ")}LIKE 'image/%'",
            ("@id", SqlDbType.Int, id), ("@p", SqlDbType.Int, pieceId));
        await using var r = await cmd.ExecuteReaderAsync(CommandBehavior.SequentialAccess, ct);
        if (!await r.ReadAsync(ct)) return null;
        var mime = r.GetString(0);
        var nom = Texte(r, 1);
        return (mime, nom, (byte[])r[2]);
    }

    // ---- Écriture des signalements ------------------------------------------------------------------------------

    public sealed record Piece(string Mime, string? Nom, byte[] Octets);

    public async Task<int> CreerAsync(string sam, string? nom, string? app, string type, string titre, string description, string? attendu,
        string? ecran, string? reference, string? contexte, IReadOnlyList<Piece> pieces, CancellationToken ct)
    {
        await using var cn = await OuvrirAsync(ct);
        await using var tx = (SqlTransaction)await cn.BeginTransactionAsync(ct);
        await using var cmd = Commande(cn, @"
INSERT dbo.IssueReport (CreatedUtc, CreatedBySam, CreatedByName, App, [Type], Title, [Description], Expected, Screen, Reference, Context, [Status])
VALUES (SYSUTCDATETIME(), @sam, @nom, @app, @type, @titre, @desc, @attendu, @ecran, @ref, @ctx, 'NEW');
SELECT CAST(SCOPE_IDENTITY() AS int);",
            ("@sam", SqlDbType.NVarChar, sam), ("@nom", SqlDbType.NVarChar, nom), ("@app", SqlDbType.VarChar, app), ("@type", SqlDbType.VarChar, type),
            ("@titre", SqlDbType.NVarChar, titre), ("@desc", SqlDbType.NVarChar, description), ("@attendu", SqlDbType.NVarChar, attendu),
            ("@ecran", SqlDbType.NVarChar, ecran), ("@ref", SqlDbType.NVarChar, reference), ("@ctx", SqlDbType.NVarChar, contexte));
        cmd.Transaction = tx;
        var id = (int)(await cmd.ExecuteScalarAsync(ct))!;
        await AjouterPiecesAsync(cn, tx, id, 1, pieces, ct);
        await tx.CommitAsync(ct);
        return id;
    }

    /// <summary>Correction d'un signalement ouvert : champs, pièces retirées, pièces ajoutées. <paramref name="parAuteur"/> lève
    /// l'indicateur « modifié depuis la dernière révision ».</summary>
    public async Task ModifierAsync(int id, string type, string titre, string description, string? attendu, IReadOnlyCollection<int> retirer,
        IReadOnlyList<Piece> ajouter, bool parAuteur, CancellationToken ct)
    {
        await using var cn = await OuvrirAsync(ct);
        await using var tx = (SqlTransaction)await cn.BeginTransactionAsync(ct);
        foreach (var pieceId in retirer)
        {
            await using var del = Commande(cn, "DELETE FROM dbo.IssueReportImage WHERE IssueId = @id AND ImageId = @p", ("@id", SqlDbType.Int, id), ("@p", SqlDbType.Int, pieceId));
            del.Transaction = tx;
            await del.ExecuteNonQueryAsync(ct);
        }
        await using (var ord = Commande(cn, "SELECT ISNULL(MAX(Ordinal), 0) FROM dbo.IssueReportImage WHERE IssueId = @id", ("@id", SqlDbType.Int, id)))
        {
            ord.Transaction = tx;
            var suivant = Convert.ToInt32(await ord.ExecuteScalarAsync(ct)) + 1;
            await AjouterPiecesAsync(cn, tx, id, suivant, ajouter, ct);
        }
        await using var upd = Commande(cn, @"
UPDATE dbo.IssueReport SET [Type] = @type, Title = @titre, [Description] = @desc, Expected = @attendu, LastEditedUtc = SYSUTCDATETIME(),
       EditedSinceReview = CASE WHEN @auteur = 1 THEN 1 ELSE EditedSinceReview END
WHERE IssueId = @id",
            ("@type", SqlDbType.VarChar, type), ("@titre", SqlDbType.NVarChar, titre), ("@desc", SqlDbType.NVarChar, description),
            ("@attendu", SqlDbType.NVarChar, attendu), ("@auteur", SqlDbType.Bit, parAuteur), ("@id", SqlDbType.Int, id));
        upd.Transaction = tx;
        await upd.ExecuteNonQueryAsync(ct);
        await tx.CommitAsync(ct);
    }

    /// <summary>Pièces gardées (sans contenu) : pour vérifier les limites d'une correction.</summary>
    public async Task<List<(int Id, string Mime, int Taille)>> PiecesAsync(int id, CancellationToken ct)
    {
        await using var cn = await OuvrirAsync(ct);
        await using var cmd = Commande(cn, "SELECT ImageId, MimeType, Size FROM dbo.IssueReportImage WHERE IssueId = @id", ("@id", SqlDbType.Int, id));
        var l = new List<(int, string, int)>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) l.Add((r.GetInt32(0), r.GetString(1), r.GetInt32(2)));
        return l;
    }

    private async Task AjouterPiecesAsync(SqlConnection cn, SqlTransaction tx, int id, int premier, IReadOnlyList<Piece> pieces, CancellationToken ct)
    {
        var ordre = premier;
        foreach (var p in pieces)
        {
            await using var cmd = Commande(cn,
                "INSERT dbo.IssueReportImage (IssueId, Ordinal, MimeType, FileName, Size, Content) VALUES (@id, @ord, @mime, @nom, @taille, @contenu)",
                ("@id", SqlDbType.Int, id), ("@ord", SqlDbType.TinyInt, (byte)Math.Min(ordre++, 255)), ("@mime", SqlDbType.VarChar, p.Mime),
                ("@nom", SqlDbType.NVarChar, p.Nom), ("@taille", SqlDbType.Int, p.Octets.Length), ("@contenu", SqlDbType.VarBinary, p.Octets));
            cmd.Transaction = tx;
            await cmd.ExecuteNonQueryAsync(ct);
        }
    }

    /// <summary>Le suivi (admin) : statut, résolution, commit, travaux ajoutés au journal (daté) ; avec l'option
    /// AnalyseImpact, la vérification faite (null = garder celle d'avant).</summary>
    public async Task SuivreAsync(int id, string statut, string? resolution, string? commit, string? entreeTravaux, string sam, CancellationToken ct,
        string? verificationFaite = null)
    {
        await using var cn = await OuvrirAsync(ct);
        await using var cmd = Commande(cn, @"
UPDATE dbo.IssueReport
SET [Status] = @statut, Resolution = @res, CommitRef = @commit,
    HandledUtc = CASE WHEN @statut = 'NEW' THEN NULL ELSE @maintenant END,
    HandledBySam = CASE WHEN @statut = 'NEW' THEN NULL ELSE @sam END,
    WorkLog = CASE WHEN @travaux IS NULL THEN WorkLog
                   WHEN WorkLog IS NULL OR LTRIM(RTRIM(WorkLog)) = N'' THEN @travaux
                   ELSE RTRIM(WorkLog) + NCHAR(10) + NCHAR(10) + @travaux END"
            + (_o.AnalyseImpact ? ", VerificationDone = ISNULL(@verif, VerificationDone)" : "") + @"
WHERE IssueId = @id",
            ("@statut", SqlDbType.VarChar, statut), ("@res", SqlDbType.NVarChar, resolution), ("@commit", SqlDbType.VarChar, commit),
            ("@sam", SqlDbType.NVarChar, sam), ("@travaux", SqlDbType.NVarChar, entreeTravaux), ("@id", SqlDbType.Int, id),
            ("@maintenant", SqlDbType.DateTime2, Seconde()), ("@verif", SqlDbType.NVarChar, verificationFaite));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    // ---- Analyse d'impact (option AnalyseImpact, sql\06) ------------------------------------------------------------

    /// <summary>Nouvelle version de l'analyse : Approval = EN_ATTENTE, toute approbation précédente est annulée. Un
    /// signalement déjà « En cours » ou « À valider » revient à « Nouveau » : rien ne se fait avant la nouvelle approbation.</summary>
    public async Task AnalyserAsync(int id, string apport, string chiffres, string ecrans, string verification, string sam, CancellationToken ct)
    {
        await using var cn = await OuvrirAsync(ct);
        await using var cmd = Commande(cn, @"
UPDATE dbo.IssueReport
SET ImpactApport = @apport, ImpactChiffres = @chiffres, ImpactEcrans = @ecrans, ImpactVerification = @verif,
    AnalyseUtc = @maintenant, AnalyseBySam = @sam,
    Approval = 'EN_ATTENTE', ApprovalUtc = NULL, ApprovalBySam = NULL, ApprovalNote = NULL,
    HandledUtc = CASE WHEN [Status] IN ('IN_PROGRESS', 'A_VALIDER') THEN NULL ELSE HandledUtc END,
    HandledBySam = CASE WHEN [Status] IN ('IN_PROGRESS', 'A_VALIDER') THEN NULL ELSE HandledBySam END,
    [Status] = CASE WHEN [Status] IN ('IN_PROGRESS', 'A_VALIDER') THEN 'NEW' ELSE [Status] END
WHERE IssueId = @id",
            ("@apport", SqlDbType.NVarChar, apport), ("@chiffres", SqlDbType.NVarChar, chiffres), ("@ecrans", SqlDbType.NVarChar, ecrans),
            ("@verif", SqlDbType.NVarChar, verification), ("@sam", SqlDbType.NVarChar, sam), ("@id", SqlDbType.Int, id),
            ("@maintenant", SqlDbType.DateTime2, Seconde()));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    /// <summary>La décision de la personne qui a signalé (APPROUVE ou PRECISIONS), et le message correspondant dans
    /// l'échange, ensemble. Seulement si l'analyse attend encore (EN_ATTENTE) ; retourne l'id du message, ou null si une
    /// autre décision est arrivée entre-temps.</summary>
    public async Task<int?> ApprouverAsync(int id, string decision, string? note, string sam, string? nom, string corps, CancellationToken ct)
    {
        await using var cn = await OuvrirAsync(ct);
        await using var tx = (SqlTransaction)await cn.BeginTransactionAsync(ct);
        await using (var upd = Commande(cn, @"
UPDATE dbo.IssueReport SET Approval = @decision, ApprovalUtc = @maintenant, ApprovalBySam = @sam, ApprovalNote = @note
WHERE IssueId = @id AND Approval = 'EN_ATTENTE'",
            ("@decision", SqlDbType.VarChar, decision), ("@note", SqlDbType.NVarChar, note), ("@sam", SqlDbType.NVarChar, sam),
            ("@id", SqlDbType.Int, id), ("@maintenant", SqlDbType.DateTime2, Seconde())))
        {
            upd.Transaction = tx;
            if (await upd.ExecuteNonQueryAsync(ct) != 1) { await tx.RollbackAsync(ct); return null; }
        }
        var mid = await InsererMessageAsync(cn, tx, id, false, "APP", sam, nom, corps, null, null, null, null, ct);
        await tx.CommitAsync(ct);
        return mid;
    }

    /// <summary>La personne est-elle co-demandeur de ce signalement ? (faux sans l'option CoDemandeurs)</summary>
    public async Task<bool> EstCoDemandeurAsync(int id, string sam, CancellationToken ct)
    {
        if (!_o.CoDemandeurs) return false;
        await using var cn = await OuvrirAsync(ct);
        await using var cmd = Commande(cn, "SELECT 1 FROM dbo.IssueReportCoRequester WHERE IssueId = @id AND Sam = @sam",
            ("@id", SqlDbType.Int, id), ("@sam", SqlDbType.NVarChar, sam));
        return await cmd.ExecuteScalarAsync(ct) is not null;
    }

    /// <summary>Remplace la liste des co-demandeurs : retire les absents, ajoute les nouveaux (les autres sont inchangés).</summary>
    public async Task DefinirCoDemandeursAsync(int id, IReadOnlyList<Personne> personnes, string parSam, CancellationToken ct)
    {
        await using var cn = await OuvrirAsync(ct);
        await using var tx = (SqlTransaction)await cn.BeginTransactionAsync(ct);
        var avant = new List<string>();
        await using (var lire = Commande(cn, "SELECT Sam FROM dbo.IssueReportCoRequester WHERE IssueId = @id", ("@id", SqlDbType.Int, id)))
        {
            lire.Transaction = tx;
            await using var r = await lire.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) avant.Add(r.GetString(0));
        }
        foreach (var sam in avant.Where(a => !personnes.Any(p => string.Equals(p.Sam, a, StringComparison.OrdinalIgnoreCase))))
        {
            await using var del = Commande(cn, "DELETE FROM dbo.IssueReportCoRequester WHERE IssueId = @id AND Sam = @sam",
                ("@id", SqlDbType.Int, id), ("@sam", SqlDbType.NVarChar, sam));
            del.Transaction = tx;
            await del.ExecuteNonQueryAsync(ct);
        }
        foreach (var p in personnes.Where(p => !avant.Any(a => string.Equals(p.Sam, a, StringComparison.OrdinalIgnoreCase))))
        {
            await using var ins = Commande(cn, "INSERT dbo.IssueReportCoRequester (IssueId, Sam, Name, AddedUtc, AddedBySam) VALUES (@id, @sam, @nom, SYSUTCDATETIME(), @par)",
                ("@id", SqlDbType.Int, id), ("@sam", SqlDbType.NVarChar, p.Sam), ("@nom", SqlDbType.NVarChar, p.Nom), ("@par", SqlDbType.NVarChar, parSam));
            ins.Transaction = tx;
            await ins.ExecuteNonQueryAsync(ct);
        }
        await tx.CommitAsync(ct);
    }

    /// <summary>La réponse du demandeur à un correctif livré : statut et message dans l'échange, ensemble. Null si le
    /// signalement n'est plus « À valider » (un autre demandeur a répondu entre-temps : le premier clic vaut pour tous).</summary>
    public async Task<int?> ConfirmerAsync(int id, string statut, string sam, string? nom, string corps, IReadOnlyList<Piece> pieces, CancellationToken ct)
    {
        await using var cn = await OuvrirAsync(ct);
        await using var tx = (SqlTransaction)await cn.BeginTransactionAsync(ct);
        await using (var upd = Commande(cn, "UPDATE dbo.IssueReport SET [Status] = @statut, HandledUtc = @maintenant WHERE IssueId = @id AND [Status] = 'A_VALIDER'",
            ("@statut", SqlDbType.VarChar, statut), ("@id", SqlDbType.Int, id), ("@maintenant", SqlDbType.DateTime2, Seconde())))
        {
            upd.Transaction = tx;
            if (await upd.ExecuteNonQueryAsync(ct) != 1) { await tx.RollbackAsync(ct); return null; }
        }
        var mid = await InsererMessageAsync(cn, tx, id, false, "APP", sam, nom, corps, null, null, null, null, ct);
        await InsererPiecesAsync(cn, tx, mid, pieces, ct);
        await tx.CommitAsync(ct);
        return mid;
    }

    public async Task MarquerReviseAsync(int id, CancellationToken ct)
    {
        await using var cn = await OuvrirAsync(ct);
        await using var cmd = Commande(cn, "UPDATE dbo.IssueReport SET EditedSinceReview = 0 WHERE IssueId = @id AND EditedSinceReview = 1", ("@id", SqlDbType.Int, id));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    // ---- Fil « Échange » ----------------------------------------------------------------------------------------

    public async Task<List<MessageDto>> MessagesAsync(int id, CancellationToken ct)
    {
        await using var cn = await OuvrirAsync(ct);
        await using var cmd = Commande(cn, @"
SELECT m.MessageId, m.CreatedUtc, m.FromTeam, m.Channel, m.AuthorSam, m.AuthorName, m.Body, m.EmailSubject, m.EmailTo, m.ExternalId
FROM dbo.IssueReportMessage m WHERE m.IssueId = @id ORDER BY m.CreatedUtc, m.MessageId;
SELECT f.FileId, f.MessageId, f.FileName, f.MimeType, f.Size
FROM dbo.IssueReportMessageFile f JOIN dbo.IssueReportMessage m ON m.MessageId = f.MessageId
WHERE m.IssueId = @id ORDER BY f.FileId;", ("@id", SqlDbType.Int, id));
        var l = new List<MessageDto>();
        var parId = new Dictionary<int, MessageDto>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            var m = new MessageDto(r.GetInt32(0), Utc(r.GetDateTime(1)), r.GetBoolean(2), r.GetString(3), Texte(r, 4), Texte(r, 5), r.GetString(6),
                Texte(r, 7), Texte(r, 8), new List<FichierDto>(), Livraison(Texte(r, 9)));
            l.Add(m);
            parId[m.MessageId] = m;
        }
        await r.NextResultAsync(ct);
        while (await r.ReadAsync(ct))
            if (parId.TryGetValue(r.GetInt32(1), out var m)) m.Files!.Add(new FichierDto(r.GetInt32(0), r.GetString(2), r.GetString(3), r.GetInt32(4)));
        return l;
    }

    public async Task<MessageDto> AjouterMessageAsync(int id, bool equipe, string canal, string? sam, string? nom, string corps,
        string? sujet, string? a, string? externe, DateTime? quandUtc, IReadOnlyList<Piece> pieces, CancellationToken ct)
    {
        await using var cn = await OuvrirAsync(ct);
        await using var tx = (SqlTransaction)await cn.BeginTransactionAsync(ct);
        var mid = await InsererMessageAsync(cn, tx, id, equipe, canal, sam, nom, corps, sujet, a, externe, quandUtc, ct);
        await InsererPiecesAsync(cn, tx, mid, pieces, ct);
        await tx.CommitAsync(ct);
        return (await MessagesAsync(id, ct)).First(m => m.MessageId == mid);
    }

    private async Task InsererPiecesAsync(SqlConnection cn, SqlTransaction tx, int mid, IReadOnlyList<Piece> pieces, CancellationToken ct)
    {
        foreach (var p in pieces)
        {
            await using var cmd = Commande(cn, @"
INSERT dbo.IssueReportMessageFile (MessageId, FileName, MimeType, Size, Content) VALUES (@m, @nom, @mime, @taille, @contenu);",
                ("@m", SqlDbType.Int, mid), ("@nom", SqlDbType.NVarChar, p.Nom ?? "fichier"), ("@mime", SqlDbType.NVarChar, p.Mime),
                ("@taille", SqlDbType.Int, p.Octets.Length), ("@contenu", SqlDbType.VarBinary, p.Octets));
            cmd.Transaction = tx;
            await cmd.ExecuteNonQueryAsync(ct);
        }
    }

    private async Task<int> InsererMessageAsync(SqlConnection cn, SqlTransaction tx, int id, bool equipe, string canal, string? sam, string? nom,
        string corps, string? sujet, string? a, string? externe, DateTime? quandUtc, CancellationToken ct)
    {
        await using var cmd = Commande(cn, @"
INSERT dbo.IssueReportMessage (IssueId, CreatedUtc, FromTeam, Channel, AuthorSam, AuthorName, Body, EmailSubject, EmailTo, ExternalId)
VALUES (@id, ISNULL(@quand, SYSUTCDATETIME()), @equipe, @canal, @sam, @nom, @corps, @sujet, @a, @ext);
SELECT CAST(SCOPE_IDENTITY() AS int);",
            ("@id", SqlDbType.Int, id), ("@quand", SqlDbType.DateTime2, quandUtc), ("@equipe", SqlDbType.Bit, equipe), ("@canal", SqlDbType.NVarChar, canal),
            ("@sam", SqlDbType.NVarChar, sam), ("@nom", SqlDbType.NVarChar, nom), ("@corps", SqlDbType.NVarChar, corps),
            ("@sujet", SqlDbType.NVarChar, sujet), ("@a", SqlDbType.NVarChar, a), ("@ext", SqlDbType.NVarChar, externe));
        cmd.Transaction = tx;
        return (int)(await cmd.ExecuteScalarAsync(ct))!;
    }

    /// <summary>Un courriel déjà consigné (même identifiant externe) : il n'est pas ajouté deux fois.</summary>
    public async Task<int?> MessageExterneAsync(int id, string externe, CancellationToken ct)
    {
        await using var cn = await OuvrirAsync(ct);
        await using var cmd = Commande(cn, "SELECT MessageId FROM dbo.IssueReportMessage WHERE IssueId = @id AND ExternalId = @ext",
            ("@id", SqlDbType.Int, id), ("@ext", SqlDbType.NVarChar, externe));
        return await cmd.ExecuteScalarAsync(ct) is int n ? n : null;
    }

    public async Task<(string Nom, string Mime, byte[] Contenu)?> FichierMessageAsync(int id, int messageId, int fichierId, CancellationToken ct)
    {
        await using var cn = await OuvrirAsync(ct);
        await using var cmd = Commande(cn, @"
SELECT f.FileName, f.MimeType, f.Content FROM dbo.IssueReportMessageFile f
JOIN dbo.IssueReportMessage m ON m.MessageId = f.MessageId
WHERE f.FileId = @f AND f.MessageId = @m AND m.IssueId = @id",
            ("@f", SqlDbType.Int, fichierId), ("@m", SqlDbType.Int, messageId), ("@id", SqlDbType.Int, id));
        await using var r = await cmd.ExecuteReaderAsync(CommandBehavior.SequentialAccess, ct);
        if (!await r.ReadAsync(ct)) return null;
        var nom = r.GetString(0);
        var mime = r.GetString(1);
        return (nom, mime, (byte[])r[2]);
    }

    // ---- outils ----

    private SqlCommand Commande(SqlConnection cn, string sql, params (string Nom, SqlDbType Type, object? Valeur)[] p)
    {
        var cmd = cn.CreateCommand();
        cmd.CommandText = NomsTables.Appliquer(_o, sql);
        foreach (var (nom, type, valeur) in p)
        {
            var sp = new SqlParameter(nom, type) { Value = valeur ?? DBNull.Value };
            if (type is SqlDbType.NVarChar or SqlDbType.VarChar) sp.Size = valeur is string s && s.Length > 4000 ? -1 : 4000;
            if (type is SqlDbType.VarBinary) sp.Size = -1;
            cmd.Parameters.Add(sp);
        }
        return cmd;
    }

    /// <summary>Maintenant (UTC), TRONQUÉ à la seconde : HandledUtc est un datetime2(0), qui ARRONDIRAIT à la seconde
    /// suivante ; une réponse écrite juste après paraîtrait alors plus ancienne que le changement d'état (« à qui le tour »).</summary>
    private static DateTime Seconde()
    {
        var n = DateTime.UtcNow;
        return new DateTime(n.Ticks - n.Ticks % TimeSpan.TicksPerSecond, DateTimeKind.Utc);
    }

    /// <summary>« livraison:A_VALIDER:123 » → « A_VALIDER » ; null pour tout autre message.</summary>
    private static string? Livraison(string? externe) =>
        externe?.StartsWith(PrefixeLivraison, StringComparison.Ordinal) == true ? externe.Split(':')[1] : null;

    private static string? Texte(SqlDataReader r, int i) => r.IsDBNull(i) ? null : r.GetString(i);
    private static DateTime Utc(DateTime d) => DateTime.SpecifyKind(d, DateTimeKind.Utc);
    private static DateTime? Date(SqlDataReader r, int i) => r.IsDBNull(i) ? null : Utc(r.GetDateTime(i));
}
