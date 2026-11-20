namespace TremblantLifecycle.Api.Services;

public interface IEmailNotificationService
{
    /// <summary>Sends to the fixed IT inbox (SendGridOptions.ToAddress) — used for "something
    /// failed, someone needs to look" alerts.</summary>
    Task SendAsync(string subject, string body, CancellationToken ct);

    /// <summary>Sends to an arbitrary list of addresses — used for notifying matched D365 approvers,
    /// where the recipient is a real person, not the IT inbox.</summary>
    Task SendAsync(string subject, string body, IReadOnlyList<string> toAddresses, CancellationToken ct);

    /// <summary>Same as the plain-text overload, but with an HTML alternative too — an email client
    /// that renders HTML shows htmlBody; anything else (or "view plain text") falls back to
    /// plainTextBody. Used for the requester confirmation email.</summary>
    Task SendAsync(string subject, string plainTextBody, string htmlBody, IReadOnlyList<string> toAddresses, CancellationToken ct);

    /// <summary>HTML confirmation with people in CC (visible to the recipients, like a normal Cc line).</summary>
    Task SendAsync(string subject, string plainTextBody, string htmlBody, IReadOnlyList<string> toAddresses, IReadOnlyList<string> ccAddresses, CancellationToken ct);

    /// <summary>Same as the plain-text overload, with file attachments — used for the "Documents
    /// justificatifs" follow-up email once an offboarding requester uploads files after submitting
    /// (see RequestsController's attachment upload endpoint).</summary>
    Task SendAsync(string subject, string body, IReadOnlyList<string> toAddresses, IReadOnlyList<AttachmentFile> attachments, CancellationToken ct);
}
