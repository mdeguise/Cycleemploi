-- Fichier généré depuis D:\Github\Signalements 2ef0301 — ne pas modifier ici (outils\Sync-Signalements.ps1).
-- Noms de tables de l'application (signalements.app.json, « base ») : [dbo], IssueReportCoRequester = IssueReportCoRequester, IssueReportMessageFile = IssueReportMessageFile, IssueReportMessage = IssueReportMessage, IssueReportImage = IssueReportImages, IssueReport = IssueReports.
/* ============================================================================
   Module Signalements — 06 : analyse d'impact approuvée avant de modifier (option AnalyseImpact).

   Seulement pour une application qui active l'option (AddSignalements : o.AnalyseImpact = true). Une application qui ne
   l'active pas peut exécuter ce script ou non : l'API n'exige ces colonnes que si l'option est active.

   Processus (vm-trm-live-infra\SIGNALEMENTS.md §5.2, consigne de Marc du 2026-09-29, d'abord dans GDR « Améliorations ») :
   l'équipe rédige l'analyse (ce que le changement apporte, conséquences sur les chiffres, écrans touchés, vérification
   prévue avant et après) ; la personne qui a signalé l'approuve (« j'ai lu et je comprends les conséquences ») ou demande
   des précisions. Tant qu'elle n'est pas approuvée, « En cours », « À valider » et « Corrigé » sont refusés (sauf les
   questions) ; « À valider » et « Corrigé » exigent aussi la vérification faite. AUCUN nouveau code d'état : l'état de
   l'analyse est dans Approval.

   Accepte : toute base passée par 01 et 02 (toutes les formes ; noms de tables substitués à la copie). Ajoute à
   IssueReport, seulement quand elles manquent :
     ImpactApport, ImpactChiffres, ImpactEcrans, ImpactVerification  NVARCHAR(MAX) NULL   les quatre parties de l'analyse
     AnalyseUtc DATETIME2(0) NULL, AnalyseBySam NVARCHAR(128) NULL                         dernière version de l'analyse
     Approval VARCHAR(12) NULL + CK_IssueReport_Approval (EN_ATTENTE | APPROUVE | PRECISIONS)
     ApprovalUtc DATETIME2(0) NULL, ApprovalBySam NVARCHAR(128) NULL, ApprovalNote NVARCHAR(MAX) NULL
     VerificationDone NVARCHAR(MAX) NULL                                                    résultat des contrôles avant / après
   Rien n'est retiré, renommé ni rempli. Puis, comme 04 : si la base a le journal d'audit (dbo.usp_AuditRebuildTriggers)
   et que le déclencheur d'IssueReport ne couvre pas une colonne, les déclencheurs sont régénérés.

   Idempotent, additif. UTF-8 avec BOM. sqlcmd -S vm-trm-sql1 -d <Base> -E -I -b -i 06_signalements_analyse_impact.sql
   ============================================================================ */
SET NOCOUNT ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_NULLS ON;
SET XACT_ABORT ON;
GO

IF OBJECT_ID(N'[dbo].[IssueReports]', N'U') IS NULL OR COL_LENGTH(N'[dbo].[IssueReports]', N'WorkLog') IS NULL
    THROW 50061, N'Exécuter 01 et 02 avant 06 ([dbo].[IssueReports] absente ou pas encore au schéma du module).', 1;
GO

BEGIN TRANSACTION;

IF COL_LENGTH(N'[dbo].[IssueReports]', N'ImpactApport') IS NULL
BEGIN
    ALTER TABLE [dbo].[IssueReports] ADD ImpactApport NVARCHAR(MAX) NULL;          -- ce que le changement va apporter
    PRINT 'IssueReport.ImpactApport ajoutée.';
END
IF COL_LENGTH(N'[dbo].[IssueReports]', N'ImpactChiffres') IS NULL
BEGIN
    ALTER TABLE [dbo].[IssueReports] ADD ImpactChiffres NVARCHAR(MAX) NULL;        -- chiffres touchés (lesquels, sens, historique) ou « aucun »
    PRINT 'IssueReport.ImpactChiffres ajoutée.';
END
IF COL_LENGTH(N'[dbo].[IssueReports]', N'ImpactEcrans') IS NULL
BEGIN
    ALTER TABLE [dbo].[IssueReports] ADD ImpactEcrans NVARCHAR(MAX) NULL;          -- écrans, rapports, courriels touchés
    PRINT 'IssueReport.ImpactEcrans ajoutée.';
END
IF COL_LENGTH(N'[dbo].[IssueReports]', N'ImpactVerification') IS NULL
BEGIN
    ALTER TABLE [dbo].[IssueReports] ADD ImpactVerification NVARCHAR(MAX) NULL;    -- contrôles prévus avant et après
    PRINT 'IssueReport.ImpactVerification ajoutée.';
END
IF COL_LENGTH(N'[dbo].[IssueReports]', N'AnalyseUtc') IS NULL
BEGIN
    ALTER TABLE [dbo].[IssueReports] ADD AnalyseUtc DATETIME2(0) NULL;
    PRINT 'IssueReport.AnalyseUtc ajoutée.';
END
IF COL_LENGTH(N'[dbo].[IssueReports]', N'AnalyseBySam') IS NULL
BEGIN
    ALTER TABLE [dbo].[IssueReports] ADD AnalyseBySam NVARCHAR(128) NULL;
    PRINT 'IssueReport.AnalyseBySam ajoutée.';
END
IF COL_LENGTH(N'[dbo].[IssueReports]', N'Approval') IS NULL
BEGIN
    ALTER TABLE [dbo].[IssueReports] ADD Approval VARCHAR(12) NULL
        CONSTRAINT CK_IssueReport_Approval CHECK (Approval IN ('EN_ATTENTE', 'APPROUVE', 'PRECISIONS'));
    PRINT 'IssueReport.Approval ajoutée (CK_IssueReport_Approval).';
END
IF COL_LENGTH(N'[dbo].[IssueReports]', N'ApprovalUtc') IS NULL
BEGIN
    ALTER TABLE [dbo].[IssueReports] ADD ApprovalUtc DATETIME2(0) NULL;
    PRINT 'IssueReport.ApprovalUtc ajoutée.';
END
IF COL_LENGTH(N'[dbo].[IssueReports]', N'ApprovalBySam') IS NULL
BEGIN
    ALTER TABLE [dbo].[IssueReports] ADD ApprovalBySam NVARCHAR(128) NULL;
    PRINT 'IssueReport.ApprovalBySam ajoutée.';
END
IF COL_LENGTH(N'[dbo].[IssueReports]', N'ApprovalNote') IS NULL
BEGIN
    ALTER TABLE [dbo].[IssueReports] ADD ApprovalNote NVARCHAR(MAX) NULL;          -- commentaire de la personne (obligatoire pour PRECISIONS)
    PRINT 'IssueReport.ApprovalNote ajoutée.';
END
IF COL_LENGTH(N'[dbo].[IssueReports]', N'VerificationDone') IS NULL
BEGIN
    ALTER TABLE [dbo].[IssueReports] ADD VerificationDone NVARCHAR(MAX) NULL;      -- résultat des contrôles, obligatoire pour A_VALIDER / FIXED
    PRINT 'IssueReport.VerificationDone ajoutée.';
END

COMMIT;
GO

-- Journal d'audit (EOD, PO Tool…) : une colonne non couverte ferait échouer la surveillance horaire de l'audit.
IF OBJECT_ID(N'dbo.usp_AuditRebuildTriggers', N'P') IS NULL
    PRINT 'Pas de journal d''audit dans cette base : rien à régénérer.';
ELSE IF EXISTS (
    SELECT 1
    FROM (VALUES (OBJECT_ID(N'[dbo].[IssueReports]'))) t (Id)
    JOIN sys.triggers tr ON tr.name = N'trg_Audit_' + OBJECT_NAME(t.Id) AND tr.parent_id = t.Id
    JOIN sys.columns c ON c.object_id = t.Id
    WHERE CHARINDEX(QUOTENAME(c.name), ISNULL(OBJECT_DEFINITION(tr.object_id), N'')) = 0)
BEGIN
    EXEC dbo.usp_AuditRebuildTriggers;
    PRINT 'Déclencheurs d''audit régénérés (colonnes de l''analyse d''impact).';
END
ELSE PRINT 'Déclencheurs d''audit déjà à jour.';
GO
