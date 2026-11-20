BEGIN TRANSACTION;
ALTER TABLE [RequestEmployees] ADD [PositionAutreCommentaire] nvarchar(max) NULL;

INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
VALUES (N'20261120164435_AddPositionAutreCommentaire', N'10.0.10');

COMMIT;
GO

