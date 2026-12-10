-- Fichier généré depuis D:\Github\Signalements 837cb4d — ne pas modifier ici (outils\Sync-Signalements.ps1).
-- Noms de tables de l'application (signalements.app.json, « base ») : [dbo], IssueReportCoRequester = IssueReportCoRequester, IssueReportMessageFile = IssueReportMessageFile, IssueReportMessage = IssueReportMessage, IssueReportImage = IssueReportImages, IssueReport = IssueReports.
/* ============================================================================
   Module Signalements — 05 : forme Prix RTP (fil « commentaires » et lien vers l'offre).

   Accepte : toute base passée par 01 à 03. Ne fait quelque chose que si la base a la forme Prix RTP :
     - dbo.IssueReportComment (CommentId, IssueId, CreatedUtc, CreatedBySam, CreatedByName, IsStaff, Texte) et
       dbo.IssueReportCommentFile (FileId, CommentId, FileName, MimeType, Size, Content) : le fil est RECOPIÉ dans
       [dbo].[IssueReportMessage] / [dbo].[IssueReportMessageFile], avec les mêmes identifiants (CommentId → MessageId,
       FileId → FileId), IsStaff → FromTeam, Channel = APP. Les anciennes tables restent telles quelles (copie de
       sûreté ; plus lues par l'application). La copie vers Le Guichet lit IssueReportMessage dès qu'elle existe.
     - [dbo].[IssueReports].OffreId : Reference = « OffreId N » quand elle est vide (le lien « ouvrir l'offre » de la SPA
       se construit sur cette référence ; OffreId reste en place).
   Recopie seulement si le fil du module est VIDE ; si elle a déjà été faite (mêmes identifiants, même texte), rien ne
   change ; tout autre cas (fil déjà utilisé, copie partielle) : erreur, rien de modifié.

   Idempotent. UTF-8 avec BOM. sqlcmd -S vm-trm-sql1 -d <Base> -E -I -b -i 05_signalements_forme_prixrtp.sql
   ============================================================================ */
SET NOCOUNT ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_NULLS ON;
SET XACT_ABORT ON;
GO

IF OBJECT_ID(N'dbo.IssueReportComment', N'U') IS NULL
    PRINT 'Pas de dbo.IssueReportComment : rien à recopier.';
ELSE
BEGIN
    IF OBJECT_ID(N'[dbo].[IssueReportMessage]', N'U') IS NULL OR OBJECT_ID(N'[dbo].[IssueReportMessageFile]', N'U') IS NULL
        THROW 50051, N'Exécuter 01 à 03 avant 05.', 1;
    IF (SELECT COUNT(*) FROM sys.columns WHERE object_id = OBJECT_ID(N'dbo.IssueReportComment')
          AND name IN (N'CommentId', N'IssueId', N'CreatedUtc', N'CreatedBySam', N'CreatedByName', N'IsStaff', N'Texte')) <> 7
        THROW 50052, N'dbo.IssueReportComment n''a pas la forme Prix RTP : rien n''est modifié.', 1;

    -- Tout est fait dans du SQL dynamique : compilé seulement quand la forme est là.
    DECLARE @sql nvarchar(max) = N'
DECLARE @nCom int = (SELECT COUNT(*) FROM dbo.IssueReportComment);
DECLARE @nCopies int = (SELECT COUNT(*) FROM dbo.IssueReportComment c JOIN [dbo].[IssueReportMessage] m
                          ON m.MessageId = c.CommentId AND m.IssueId = c.IssueId AND m.Body = c.Texte);
DECLARE @nMsg int = (SELECT COUNT(*) FROM [dbo].[IssueReportMessage]);
DECLARE @aFichiers bit = CASE WHEN OBJECT_ID(N''dbo.IssueReportCommentFile'', N''U'') IS NULL THEN 0 ELSE 1 END;

IF @nCom = @nCopies AND @nMsg >= @nCom
    PRINT ''Fil déjà recopié ('' + CAST(@nCom AS varchar(10)) + '' message(s)) : rien à faire.'';
ELSE IF @nMsg > 0
    THROW 50053, N''IssueReportMessage contient déjà des messages qui ne viennent pas de la recopie : rien n''''est modifié. À regarder à la main.'', 1;
ELSE
BEGIN
    IF @aFichiers = 1 AND EXISTS (SELECT 1 FROM dbo.IssueReportCommentFile WHERE LEN(FileName) > 200 OR LEN(MimeType) > 100)
        THROW 50054, N''Un fichier du fil a un nom de plus de 200 caractères ou un type de plus de 100 : rien n''''est modifié.'', 1;
    BEGIN TRANSACTION;
    SET IDENTITY_INSERT [dbo].[IssueReportMessage] ON;
    INSERT [dbo].[IssueReportMessage] (MessageId, IssueId, CreatedUtc, FromTeam, Channel, AuthorSam, AuthorName, Body)
    SELECT c.CommentId, c.IssueId, c.CreatedUtc, c.IsStaff, N''APP'', c.CreatedBySam, c.CreatedByName, c.Texte
    FROM dbo.IssueReportComment c ORDER BY c.CommentId;
    DECLARE @n int = @@ROWCOUNT;
    SET IDENTITY_INSERT [dbo].[IssueReportMessage] OFF;
    PRINT ''Fil recopié : '' + CAST(@n AS varchar(10)) + '' message(s).'';
    IF @aFichiers = 1
    BEGIN
        SET IDENTITY_INSERT [dbo].[IssueReportMessageFile] ON;
        INSERT [dbo].[IssueReportMessageFile] (FileId, MessageId, FileName, MimeType, Size, Content)
        SELECT f.FileId, f.CommentId, f.FileName, f.MimeType, f.Size, f.Content FROM dbo.IssueReportCommentFile f ORDER BY f.FileId;
        SET IDENTITY_INSERT [dbo].[IssueReportMessageFile] OFF;
        PRINT ''Pièces jointes du fil recopiées.'';
    END
    IF (SELECT COUNT(*) FROM [dbo].[IssueReportMessage]) <> @nCom
        THROW 50055, N''Recopie incomplète : annulée.'', 1;
    COMMIT;
END';
    EXEC (@sql);
END
GO

IF COL_LENGTH(N'[dbo].[IssueReports]', N'OffreId') IS NOT NULL AND COL_LENGTH(N'[dbo].[IssueReports]', N'Reference') IS NOT NULL
BEGIN
    EXEC (N'UPDATE [dbo].[IssueReports] SET Reference = N''OffreId '' + CAST(OffreId AS nvarchar(20)) WHERE OffreId IS NOT NULL AND Reference IS NULL;
            PRINT ''Reference remplie depuis OffreId : '' + CAST(@@ROWCOUNT AS varchar(10)) + '' signalement(s).'';');
END
GO
