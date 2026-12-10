-- Fichier généré depuis D:\Github\Signalements 837cb4d — ne pas modifier ici (outils\Sync-Signalements.ps1).
-- Noms de tables de l'application (signalements.app.json, « base ») : [dbo], IssueReportCoRequester = IssueReportCoRequester, IssueReportMessageFile = IssueReportMessageFile, IssueReportMessage = IssueReportMessage, IssueReportImage = IssueReportImages, IssueReport = IssueReports.
/* ============================================================================
   Module Signalements — 03 : pièces jointes dans le fil « Échange » (PO Tool #130).

   Accepte : toute base passée par 01 et 02 (forme EOD, forme PO Tool ou neuve). Si la table existe déjà (PO Tool,
   sql\35), rien ne change.
   Jusqu'à 5 fichiers de 10 Mo par message, 20 Mo au total ; types vérifiés par le serveur.
   Table non surveillée par l'audit (comme IssueReportImage : du contenu binaire).

   Idempotent. UTF-8 avec BOM. sqlcmd -S vm-trm-sql1 -d <Base> -E -I -b -i 03_signalements_echange_pieces_jointes.sql
   ============================================================================ */
SET NOCOUNT ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_NULLS ON;
GO

IF OBJECT_ID(N'[dbo].[IssueReportMessageFile]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[IssueReportMessageFile] (
        FileId    INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_IssueReportMessageFile PRIMARY KEY,
        MessageId INT            NOT NULL CONSTRAINT FK_IssueReportMessageFile_Message REFERENCES [dbo].[IssueReportMessage] (MessageId) ON DELETE CASCADE,
        FileName  NVARCHAR(200)  NOT NULL,
        MimeType  NVARCHAR(100)  NOT NULL,
        Size      INT            NOT NULL,
        Content   VARBINARY(MAX) NOT NULL
    );
    CREATE INDEX IX_IssueReportMessageFile_Message ON [dbo].[IssueReportMessageFile] (MessageId);
    PRINT 'Table [dbo].[IssueReportMessageFile] créée.';
END
ELSE PRINT 'Table [dbo].[IssueReportMessageFile] déjà présente.';
GO
