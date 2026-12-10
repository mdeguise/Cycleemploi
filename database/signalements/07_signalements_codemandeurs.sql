-- Fichier généré depuis D:\Github\Signalements 837cb4d — ne pas modifier ici (outils\Sync-Signalements.ps1).
-- Noms de tables de l'application (signalements.app.json, « base ») : [dbo], IssueReportCoRequester = IssueReportCoRequester, IssueReportMessageFile = IssueReportMessageFile, IssueReportMessage = IssueReportMessage, IssueReportImage = IssueReportImages, IssueReport = IssueReports.
/* ============================================================================
   Module Signalements — 07 : co-demandeurs (PO Tool #161, option CoDemandeurs).

   Accepte : toute base passée par 01 à 03. Table nouvelle, rien d'existant n'est modifié.
   Une personne ajoutée reçoit les mêmes courriels que celle qui a signalé, voit l'échange, répond et peut cliquer
   « C'est réglé » (le premier clic vaut pour tous).
   Exécuter seulement dans les applications qui activent o.CoDemandeurs.

   Idempotent. UTF-8 avec BOM. sqlcmd -S vm-trm-sql1 -d <Base> -E -I -b -i 07_signalements_codemandeurs.sql
   ============================================================================ */
SET NOCOUNT ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_NULLS ON;
GO

IF OBJECT_ID(N'[dbo].[IssueReportCoRequester]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[IssueReportCoRequester] (
        IssueId    INT           NOT NULL CONSTRAINT FK_IssueReportCoRequester_Issue REFERENCES [dbo].[IssueReports] (IssueId) ON DELETE CASCADE,
        Sam        NVARCHAR(128) NOT NULL,              -- sAMAccountName, sans domaine
        Name       NVARCHAR(256) NULL,
        AddedUtc   DATETIME2(0)  NOT NULL CONSTRAINT DF_IssueReportCoRequester_Added DEFAULT (SYSUTCDATETIME()),
        AddedBySam NVARCHAR(128) NULL,
        CONSTRAINT PK_IssueReportCoRequester PRIMARY KEY (IssueId, Sam)
    );
    CREATE INDEX IX_IssueReportCoRequester_Sam ON [dbo].[IssueReportCoRequester] (Sam);
    PRINT 'Table [dbo].[IssueReportCoRequester] créée.';
END
ELSE PRINT 'Table [dbo].[IssueReportCoRequester] déjà présente.';
GO
