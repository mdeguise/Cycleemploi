-- Fichier généré depuis D:\Github\Signalements 837cb4d — ne pas modifier ici (outils\Sync-Signalements.ps1).
-- Noms de tables de l'application (signalements.app.json, « base ») : [dbo], IssueReportCoRequester = IssueReportCoRequester, IssueReportMessageFile = IssueReportMessageFile, IssueReportMessage = IssueReportMessage, IssueReportImage = IssueReportImages, IssueReport = IssueReports.
/* ============================================================================
   Module Signalements — 02 : amène une base existante au schéma du module, sans perte.

   Accepte :
     - la forme EOD (database\signalements.sql : App NOT NULL, sans PoId, fil sans Channel) ;
     - la forme PO Tool (sql\08, 09, 18, 23, 24, 26 : PoId, LastEditedUtc, fil avec Channel) ;
     - une base déjà au schéma du module (rien ne change) ;
     - une base passée par 01 seulement ;
     - les formes Montagnard / Cycle Emploi (tables au pluriel) et Prévision (schéma Prevision de la base EXACT) :
       les noms sont ceux de la section « base » de signalements.app.json, substitués à la copie (Sync-Signalements.ps1) ;
     - la forme Prix RTP (fil dans IssueReportComment) : 05 recopie ensuite le fil.
   Refuse (erreur, rien de modifié) : une table [dbo].[IssueReports] sans les colonnes de base (IssueId, CreatedUtc,
   CreatedBySam, Type, Title, Description, Status) — autre forme de module, à adapter à la main.

   Ce que le script fait, seulement quand c'est nécessaire :
     IssueReport        + App VARCHAR(20) NULL ; + Reference NVARCHAR(400) NULL (rempli « PoId N » depuis PoId s'il
                          existe) ; + WorkLog ; + LastEditedUtc ; + EditedSinceReview BIT NOT NULL DEFAULT 0 ;
                          contrainte CK_IssueReport_Status élargie à A_VALIDER.
     IssueReportImage   + FileName NVARCHAR(260) NULL ; MimeType élargi à 100 caractères.
     IssueReportMessage + Channel NVARCHAR(10) NOT NULL DEFAULT 'APP' (+ CK) ; + EmailSubject, EmailTo, ExternalId
                          (+ index unique filtré).
   Aucune colonne retirée, renommée ou rétrécie ; aucune ligne supprimée. Les colonnes propres à une application
   (EOD : App NOT NULL et CK_IssueReport_App ; PO Tool : PoId) restent telles quelles.

   Idempotent. UTF-8 avec BOM. sqlcmd -S vm-trm-sql1 -d <Base> -E -I -b -i 02_signalements_colonnes.sql
   ============================================================================ */
SET NOCOUNT ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_NULLS ON;
SET XACT_ABORT ON;
GO

IF OBJECT_ID(N'[dbo].[IssueReports]', N'U') IS NULL OR OBJECT_ID(N'[dbo].[IssueReportImages]', N'U') IS NULL OR OBJECT_ID(N'[dbo].[IssueReportMessage]', N'U') IS NULL
    THROW 50001, N'Tables du module absentes : exécuter 01_signalements_tables.sql d''abord.', 1;
IF (SELECT COUNT(*) FROM sys.columns WHERE object_id = OBJECT_ID(N'[dbo].[IssueReports]')
      AND name IN (N'IssueId', N'CreatedUtc', N'CreatedBySam', N'CreatedByName', N'Type', N'Title', N'Description', N'Expected',
                   N'Screen', N'Context', N'Status', N'Resolution', N'CommitRef', N'HandledUtc', N'HandledBySam')) <> 15
    THROW 50002, N'[dbo].[IssueReports] n''a pas la forme attendue (EOD ou PO Tool) : rien n''est modifié. Adapter à la main.', 1;
IF (SELECT COUNT(*) FROM sys.columns WHERE object_id = OBJECT_ID(N'[dbo].[IssueReportMessage]')
      AND name IN (N'MessageId', N'IssueId', N'CreatedUtc', N'FromTeam', N'AuthorSam', N'AuthorName', N'Body')) <> 7
    THROW 50003, N'[dbo].[IssueReportMessage] n''a pas la forme attendue : rien n''est modifié.', 1;
GO

BEGIN TRANSACTION;

-- ---- IssueReport ------------------------------------------------------------------------------------------------
IF COL_LENGTH(N'[dbo].[IssueReports]', N'App') IS NULL
BEGIN
    ALTER TABLE [dbo].[IssueReports] ADD App VARCHAR(20) NULL;
    PRINT 'IssueReport.App ajoutée.';
END
IF COL_LENGTH(N'[dbo].[IssueReports]', N'Reference') IS NULL
BEGIN
    ALTER TABLE [dbo].[IssueReports] ADD Reference NVARCHAR(400) NULL;
    PRINT 'IssueReport.Reference ajoutée.';
    -- PO Tool : le bon de commande ouvert au moment du signalement devient la référence (PoId reste en place).
    IF COL_LENGTH(N'[dbo].[IssueReports]', N'PoId') IS NOT NULL
    BEGIN
        EXEC (N'UPDATE [dbo].[IssueReports] SET Reference = N''PoId '' + CAST(PoId AS nvarchar(20)) WHERE PoId IS NOT NULL AND Reference IS NULL;');
        PRINT 'IssueReport.Reference remplie depuis PoId.';
    END
END
IF COL_LENGTH(N'[dbo].[IssueReports]', N'WorkLog') IS NULL
BEGIN
    ALTER TABLE [dbo].[IssueReports] ADD WorkLog NVARCHAR(MAX) NULL;
    PRINT 'IssueReport.WorkLog ajoutée.';
END
IF COL_LENGTH(N'[dbo].[IssueReports]', N'LastEditedUtc') IS NULL
BEGIN
    ALTER TABLE [dbo].[IssueReports] ADD LastEditedUtc DATETIME2(0) NULL;
    PRINT 'IssueReport.LastEditedUtc ajoutée.';
END
IF COL_LENGTH(N'[dbo].[IssueReports]', N'EditedSinceReview') IS NULL
BEGIN
    ALTER TABLE [dbo].[IssueReports] ADD EditedSinceReview BIT NOT NULL CONSTRAINT DF_IssueReport_EditedSinceReview DEFAULT (0);
    PRINT 'IssueReport.EditedSinceReview ajoutée (0 partout).';
END
-- Contrainte sur [Status] sans A_VALIDER, quel que soit son nom (CK_IssueReport_Status, CK_IssueReports_Status…) :
-- remplacée sous le même nom par la liste complète.
DECLARE @ckStatut sysname = (SELECT TOP (1) name FROM sys.check_constraints
                             WHERE parent_object_id = OBJECT_ID(N'[dbo].[IssueReports]') AND definition LIKE N'%\[Status\]%' ESCAPE N'\'
                               AND definition NOT LIKE N'%A[_]VALIDER%');
IF @ckStatut IS NOT NULL
BEGIN
    DECLARE @sqlCk nvarchar(max) =
        N'ALTER TABLE [dbo].[IssueReports] DROP CONSTRAINT ' + QUOTENAME(@ckStatut) + N'; '
      + N'ALTER TABLE [dbo].[IssueReports] WITH CHECK ADD CONSTRAINT ' + QUOTENAME(@ckStatut)
      + N' CHECK ([Status] IN (''NEW'',''IN_PROGRESS'',''A_VALIDER'',''FIXED'',''REJECTED'',''DUPLICATE''));';
    EXEC (@sqlCk);
    PRINT @ckStatut + N' élargie (A_VALIDER).';
END

-- ---- IssueReportImage -------------------------------------------------------------------------------------------
IF COL_LENGTH(N'[dbo].[IssueReportImages]', N'FileName') IS NULL
BEGIN
    ALTER TABLE [dbo].[IssueReportImages] ADD FileName NVARCHAR(260) NULL;
    PRINT 'IssueReportImage.FileName ajoutée.';
END
IF (SELECT max_length FROM sys.columns WHERE object_id = OBJECT_ID(N'[dbo].[IssueReportImages]') AND name = N'MimeType') BETWEEN 1 AND 99
BEGIN
    ALTER TABLE [dbo].[IssueReportImages] ALTER COLUMN MimeType VARCHAR(100) NOT NULL;
    PRINT 'IssueReportImage.MimeType élargie à 100.';
END

-- ---- IssueReportMessage -----------------------------------------------------------------------------------------
IF COL_LENGTH(N'[dbo].[IssueReportMessage]', N'Channel') IS NULL
BEGIN
    ALTER TABLE [dbo].[IssueReportMessage] ADD Channel NVARCHAR(10) NOT NULL CONSTRAINT DF_IssueReportMessage_Channel DEFAULT (N'APP')
        CONSTRAINT CK_IssueReportMessage_Channel CHECK (Channel IN (N'APP', N'EMAIL'));
    PRINT 'IssueReportMessage.Channel ajoutée (APP partout).';
END
IF COL_LENGTH(N'[dbo].[IssueReportMessage]', N'EmailSubject') IS NULL
BEGIN
    ALTER TABLE [dbo].[IssueReportMessage] ADD EmailSubject NVARCHAR(300) NULL;
    PRINT 'IssueReportMessage.EmailSubject ajoutée.';
END
IF COL_LENGTH(N'[dbo].[IssueReportMessage]', N'EmailTo') IS NULL
BEGIN
    ALTER TABLE [dbo].[IssueReportMessage] ADD EmailTo NVARCHAR(400) NULL;
    PRINT 'IssueReportMessage.EmailTo ajoutée.';
END
IF COL_LENGTH(N'[dbo].[IssueReportMessage]', N'ExternalId') IS NULL
BEGIN
    ALTER TABLE [dbo].[IssueReportMessage] ADD ExternalId NVARCHAR(300) NULL;
    PRINT 'IssueReportMessage.ExternalId ajoutée.';
END
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[IssueReportMessage]') AND name = N'UX_IssueReportMessage_External')
BEGIN
    EXEC (N'CREATE UNIQUE INDEX UX_IssueReportMessage_External ON [dbo].[IssueReportMessage] (IssueId, ExternalId) WHERE ExternalId IS NOT NULL;');
    PRINT 'Index UX_IssueReportMessage_External créé.';
END

COMMIT;
GO

SELECT OBJECT_SCHEMA_NAME(c.object_id) + N'.' + OBJECT_NAME(c.object_id) AS [table], COUNT(*) AS colonnes
FROM sys.columns c
WHERE c.object_id IN (OBJECT_ID(N'[dbo].[IssueReports]'), OBJECT_ID(N'[dbo].[IssueReportImages]'), OBJECT_ID(N'[dbo].[IssueReportMessage]'))
GROUP BY c.object_id ORDER BY 1;
GO
