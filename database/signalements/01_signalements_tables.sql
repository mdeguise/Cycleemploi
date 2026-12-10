-- Fichier généré depuis D:\Github\Signalements 2ef0301 — ne pas modifier ici (outils\Sync-Signalements.ps1).
-- Noms de tables de l'application (signalements.app.json, « base ») : [dbo], IssueReportCoRequester = IssueReportCoRequester, IssueReportMessageFile = IssueReportMessageFile, IssueReportMessage = IssueReportMessage, IssueReportImage = IssueReportImages, IssueReport = IssueReports.
/* ============================================================================
   Module Signalements — 01 : les tables, pour une base qui n'en a pas encore.

   Accepte : n'importe quelle base. Si [dbo].[IssueReports] existe déjà (forme EOD, forme PO Tool ou une copie
   antérieure du module), RIEN n'est créé ni modifié ici : 02 et 03 l'amènent au schéma du module.
   Idempotent, additif. UTF-8 avec BOM. Appliquer avec :
     sqlcmd -S vm-trm-sql1 -d <Base> -E -I -b -i 01_signalements_tables.sql

   Noms de tables et de colonnes : ceux que lit la copie centrale vers Le Guichet
   (Pivot\tools\reprendre-signalements.ps1) et les tools\signalements.ps1 des applications. On peut en AJOUTER,
   jamais en renommer.
   ============================================================================ */
SET NOCOUNT ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_NULLS ON;
GO

IF OBJECT_ID(N'[dbo].[IssueReports]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[IssueReports] (
        IssueId           INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_IssueReport PRIMARY KEY,
        CreatedUtc        DATETIME2(0)   NOT NULL CONSTRAINT DF_IssueReport_CreatedUtc DEFAULT SYSUTCDATETIME(),
        CreatedBySam      NVARCHAR(128)  NOT NULL,          -- sAMAccountName, sans domaine
        CreatedByName     NVARCHAR(256)  NULL,
        App               VARCHAR(20)    NULL,              -- sous-application (SPA) ; NULL si l'application n'en a qu'une
        [Type]            VARCHAR(20)    NOT NULL,          -- BUG | IMPROVEMENT | QUESTION
        Title             NVARCHAR(200)  NOT NULL,
        [Description]     NVARCHAR(MAX)  NOT NULL,          -- ce qui s'est passé
        Expected          NVARCHAR(MAX)  NULL,              -- ce qui était attendu
        Screen            NVARCHAR(400)  NULL,              -- écran ouvert à ce moment
        Reference         NVARCHAR(400)  NULL,              -- l'objet ouvert (« PoId 12 », « fermeture 103375 »)
        Context           NVARCHAR(MAX)  NULL,              -- JSON : version, navigateur, erreurs récentes
        [Status]          VARCHAR(20)    NOT NULL CONSTRAINT DF_IssueReport_Status DEFAULT ('NEW'),
        Resolution        NVARCHAR(MAX)  NULL,              -- lue par la personne qui a signalé
        CommitRef         VARCHAR(40)    NULL,
        HandledUtc        DATETIME2(0)   NULL,
        HandledBySam      NVARCHAR(128)  NULL,
        WorkLog           NVARCHAR(MAX)  NULL,              -- « Travaux » : fichiers, logique, raison (daté, cumulatif)
        LastEditedUtc     DATETIME2(0)   NULL,              -- dernière correction du signalement
        EditedSinceReview BIT            NOT NULL CONSTRAINT DF_IssueReport_EditedSinceReview DEFAULT (0),
        CONSTRAINT CK_IssueReport_Type   CHECK ([Type] IN ('BUG','IMPROVEMENT','QUESTION')),
        CONSTRAINT CK_IssueReport_Status CHECK ([Status] IN ('NEW','IN_PROGRESS','A_VALIDER','FIXED','REJECTED','DUPLICATE'))
    );
    CREATE INDEX IX_IssueReport_Status  ON [dbo].[IssueReports]([Status], CreatedUtc DESC);
    CREATE INDEX IX_IssueReport_Creator ON [dbo].[IssueReports](CreatedBySam, CreatedUtc DESC);
    PRINT 'Table [dbo].[IssueReports] créée.';
END
ELSE PRINT 'Table [dbo].[IssueReports] déjà présente (02 la complète au besoin).';
GO

IF OBJECT_ID(N'[dbo].[IssueReportImages]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[IssueReportImages] (
        ImageId   INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_IssueReportImage PRIMARY KEY,
        IssueId   INT            NOT NULL CONSTRAINT FK_IssueReportImage_Issue REFERENCES [dbo].[IssueReports](IssueId) ON DELETE CASCADE,
        Ordinal   TINYINT        NOT NULL,
        MimeType  VARCHAR(100)   NOT NULL,              -- image/png|jpeg|webp, ou type d'un document (.docx = 71 car.)
        FileName  NVARCHAR(260)  NULL,                  -- nom d'origine d'un document ; vide pour une capture
        Size      INT            NOT NULL,
        Content   VARBINARY(MAX) NOT NULL
    );
    CREATE INDEX IX_IssueReportImage_Issue ON [dbo].[IssueReportImages](IssueId, Ordinal);
    PRINT 'Table [dbo].[IssueReportImages] créée.';
END
ELSE PRINT 'Table [dbo].[IssueReportImages] déjà présente.';
GO

IF OBJECT_ID(N'[dbo].[IssueReportMessage]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[IssueReportMessage] (
        MessageId    INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_IssueReportMessage PRIMARY KEY,
        IssueId      INT            NOT NULL CONSTRAINT FK_IssueReportMessage_Issue REFERENCES [dbo].[IssueReports](IssueId) ON DELETE CASCADE,
        CreatedUtc   DATETIME2(3)   NOT NULL CONSTRAINT DF_IssueReportMessage_Created DEFAULT (SYSUTCDATETIME()),
        FromTeam     BIT            NOT NULL,           -- 1 = équipe (TI), 0 = la personne qui a signalé
        Channel      NVARCHAR(10)   NOT NULL CONSTRAINT DF_IssueReportMessage_Channel DEFAULT (N'APP'),   -- APP | EMAIL
        AuthorSam    NVARCHAR(128)  NULL,
        AuthorName   NVARCHAR(200)  NULL,
        Body         NVARCHAR(MAX)  NOT NULL,
        EmailSubject NVARCHAR(300)  NULL,
        EmailTo      NVARCHAR(400)  NULL,
        ExternalId   NVARCHAR(300)  NULL,               -- identifiant d'un courriel consigné : jamais deux fois
        CONSTRAINT CK_IssueReportMessage_Channel CHECK (Channel IN (N'APP', N'EMAIL'))
    );
    CREATE INDEX IX_IssueReportMessage_Issue ON [dbo].[IssueReportMessage](IssueId, CreatedUtc);
    -- Dynamique : compilé seulement ici (une table existante d'une autre forme n'a peut-être pas encore ExternalId).
    EXEC (N'CREATE UNIQUE INDEX UX_IssueReportMessage_External ON [dbo].[IssueReportMessage](IssueId, ExternalId) WHERE ExternalId IS NOT NULL;');
    PRINT 'Table [dbo].[IssueReportMessage] créée.';
END
ELSE PRINT 'Table [dbo].[IssueReportMessage] déjà présente (02 la complète au besoin).';
GO
