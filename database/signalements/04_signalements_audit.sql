-- Fichier généré depuis D:\Github\Signalements 837cb4d — ne pas modifier ici (outils\Sync-Signalements.ps1).
-- Noms de tables de l'application (signalements.app.json, « base ») : [dbo], IssueReportCoRequester = IssueReportCoRequester, IssueReportMessageFile = IssueReportMessageFile, IssueReportMessage = IssueReportMessage, IssueReportImage = IssueReportImages, IssueReport = IssueReports.
/* ============================================================================
   Module Signalements — 04 : déclencheurs d'audit après l'ajout de colonnes.

   Accepte : toute base. Ne fait quelque chose que si la base a le journal d'audit inviolable (EOD, PO Tool :
   dbo.usp_AuditRebuildTriggers) ET qu'un déclencheur trg_Audit_IssueReport / trg_Audit_IssueReportMessage ne couvre pas
   une colonne (ajoutée par 02). Sans cela, la tâche horaire de surveillance de l'audit échoue (« colonne(s) non
   couverte(s) »). La procédure régénère tous les déclencheurs de données, comme après toute modification de colonnes.

   Idempotent. UTF-8 avec BOM. sqlcmd -S vm-trm-sql1 -d <Base> -E -I -b -i 04_signalements_audit.sql
   ============================================================================ */
SET NOCOUNT ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_NULLS ON;
GO

IF OBJECT_ID(N'dbo.usp_AuditRebuildTriggers', N'P') IS NULL
    PRINT 'Pas de journal d''audit dans cette base : rien à faire.';
ELSE IF EXISTS (
    SELECT 1
    FROM (VALUES (OBJECT_ID(N'[dbo].[IssueReports]')), (OBJECT_ID(N'[dbo].[IssueReportMessage]'))) t (Id)
    JOIN sys.triggers tr ON tr.name = N'trg_Audit_' + OBJECT_NAME(t.Id) AND tr.parent_id = t.Id
    JOIN sys.columns c ON c.object_id = t.Id
    WHERE CHARINDEX(QUOTENAME(c.name), ISNULL(OBJECT_DEFINITION(tr.object_id), N'')) = 0)
BEGIN
    EXEC dbo.usp_AuditRebuildTriggers;
    PRINT 'Déclencheurs d''audit régénérés (colonnes des signalements ajoutées).';
END
ELSE PRINT 'Déclencheurs d''audit des signalements déjà à jour.';
GO
