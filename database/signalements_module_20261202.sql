/* ============================================================================
   Cycle Emploi — passage au module Signalements partagé (D:\Github\Signalements 45061ee), 2026-12-02.
   À appliquer AVANT de déployer l'API qui contient backend/Api/Signalements (l'API refuse de servir /api/issues tant
   que la base n'a pas les colonnes du module : message « la base n'est pas à jour »).

   Depuis la racine du dépôt (les :r sont relatifs au dossier courant) :
     sqlcmd -S vm-trm-sql1 -d EmployeeLifecycle -E -I -b -f 65001 -i database\signalements_module_20261202.sql

   PAS une migration EF : les colonnes et la table ajoutées ici ne sont pas dans le modèle (AppDbContext garde les
   entités IssueReport* telles que les migrations AddIssueReports / AddIssueReportMessage les ont créées ; EF ignore
   le reste). Aucune ligne dans __EFMigrationsHistory.

   Les tables gardent leur nom (au pluriel ; signalements.app.json « base » → les scripts copiés les nomment) :
     dbo.IssueReports         + App VARCHAR(20) NULL (une seule SPA : reste NULL)
                              + Reference NVARCHAR(400) NULL, LastEditedUtc DATETIME2(0) NULL,
                                EditedSinceReview BIT NOT NULL DEFAULT 0
                              (WorkLog déjà là ; aucune contrainte sur [Status] : rien à élargir)
     dbo.IssueReportImages    rien (FileName et MimeType VARCHAR(100) déjà là)
     dbo.IssueReportMessage   + Channel NVARCHAR(10) NOT NULL DEFAULT 'APP' ; + EmailSubject, EmailTo, ExternalId
                                (+ index unique filtré UX_IssueReportMessage_External)
     dbo.IssueReportMessageFile  nouvelle table (pièces jointes de l'échange)
     Audit                    rien : pas de déclencheurs d'audit dans EmployeeLifecycle (04 le constate)
     Prix RTP (05)            rien : pas de dbo.IssueReportComment
   Aucune ligne supprimée ni modifiée (hors valeurs par défaut des nouvelles colonnes) ; aucune colonne retirée, renommée
   ou rétrécie. Chaque script est idempotent : le relancer ne change rien. Droits : le pool (IDIRECTORY\VM-TRM-LIVE$)
   est db_datareader + db_datawriter, ce qui couvre la nouvelle table.
   ============================================================================ */
SET NOCOUNT ON;
GO
PRINT 'Avant :';
SELECT (SELECT COUNT(*) FROM dbo.IssueReports) AS signalements, (SELECT COUNT(*) FROM dbo.IssueReportImages) AS pieces,
       (SELECT COUNT(*) FROM dbo.IssueReportMessage) AS messages,
       (SELECT CHECKSUM_AGG(CHECKSUM(IssueId, CreatedBySam, [Status], Title, HandledUtc, WorkLog)) FROM dbo.IssueReports) AS somme_signalements,
       (SELECT CHECKSUM_AGG(CHECKSUM(ImageId, IssueId, Ordinal, MimeType, Size)) FROM dbo.IssueReportImages) AS somme_pieces,
       (SELECT CHECKSUM_AGG(CHECKSUM(MessageId, IssueId, FromTeam, AuthorSam, CreatedUtc, Body)) FROM dbo.IssueReportMessage) AS somme_messages,
       (SELECT COUNT(*) FROM dbo.__EFMigrationsHistory) AS migrations_ef;
GO
:r database\signalements\01_signalements_tables.sql
:r database\signalements\02_signalements_colonnes.sql
:r database\signalements\03_signalements_echange_pieces_jointes.sql
:r database\signalements\04_signalements_audit.sql
:r database\signalements\05_signalements_forme_prixrtp.sql
PRINT 'Après (mêmes nombres et sommes attendus) :';
SELECT (SELECT COUNT(*) FROM dbo.IssueReports) AS signalements, (SELECT COUNT(*) FROM dbo.IssueReportImages) AS pieces,
       (SELECT COUNT(*) FROM dbo.IssueReportMessage) AS messages,
       (SELECT CHECKSUM_AGG(CHECKSUM(IssueId, CreatedBySam, [Status], Title, HandledUtc, WorkLog)) FROM dbo.IssueReports) AS somme_signalements,
       (SELECT CHECKSUM_AGG(CHECKSUM(ImageId, IssueId, Ordinal, MimeType, Size)) FROM dbo.IssueReportImages) AS somme_pieces,
       (SELECT CHECKSUM_AGG(CHECKSUM(MessageId, IssueId, FromTeam, AuthorSam, CreatedUtc, Body)) FROM dbo.IssueReportMessage) AS somme_messages,
       (SELECT COUNT(*) FROM dbo.__EFMigrationsHistory) AS migrations_ef,
       (SELECT COUNT(*) FROM dbo.IssueReportMessageFile) AS pieces_echange;
GO
