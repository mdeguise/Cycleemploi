BEGIN TRANSACTION;
ALTER TABLE [RequestEmployees] ADD [PositionOutsideHistory] bit NOT NULL DEFAULT CAST(0 AS bit);

ALTER TABLE [RequestEmployees] ADD [RhVerificationNotifiedAt] datetime2 NULL;

INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
VALUES (N'20261119155813_AddPositionOutsideHistory', N'10.0.10');

COMMIT;
GO

