BEGIN TRANSACTION;
ALTER TABLE [D365AccessApprovals] ADD [AccountReleasedAt] datetime2 NULL;

ALTER TABLE [D365AccessApprovals] ADD [AccountReminderSentAt] datetime2 NULL;

ALTER TABLE [D365AccessApprovals] ADD [AwaitingAccountSince] datetime2 NULL;

INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
VALUES (N'20261126172320_AddD365AwaitingAccount', N'10.0.10');

COMMIT;
GO

