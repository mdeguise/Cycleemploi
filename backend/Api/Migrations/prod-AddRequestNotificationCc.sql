BEGIN TRANSACTION;
ALTER TABLE [Requests] ADD [NotificationCc] nvarchar(max) NULL;

INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
VALUES (N'20261120165834_AddRequestNotificationCc', N'10.0.10');

COMMIT;
GO

