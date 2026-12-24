using System.Text.Json;
using AICompass.Api.Data;
using AICompass.Api.Models;
using Microsoft.AspNetCore.DataProtection;

namespace AICompass.Api.Email;

public interface IEmailOutboxQueue
{
    Task EnqueueAsync(EmailMessage message, string messageType, DateTimeOffset now, CancellationToken cancellationToken);
}

public sealed class EmailOutboxQueue(AICompassDbContext dbContext, IDataProtectionProvider protectionProvider) : IEmailOutboxQueue
{
    private readonly IDataProtector protector = protectionProvider.CreateProtector("AICompass.EmailOutbox.Payload.v1");

    public async Task EnqueueAsync(EmailMessage message, string messageType, DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        if (string.IsNullOrWhiteSpace(message.To) || string.IsNullOrWhiteSpace(messageType))
            throw new ArgumentException("An outbox recipient and message type are required.");

        var serialized = JsonSerializer.Serialize(new ProtectedEmailPayload(message.Subject, message.TextBody, message.HtmlBody));
        dbContext.EmailOutboxMessages.Add(new EmailOutboxMessage
        {
            Id = Guid.NewGuid(),
            Recipient = message.To,
            MessageType = messageType,
            ProtectedPayload = protector.Protect(serialized),
            Status = EmailOutboxStatus.Pending,
            AttemptCount = 0,
            CreatedAt = now,
            NextAttemptAt = now,
        });
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    internal EmailMessage Unprotect(ClaimedEmailOutboxMessage message)
    {
        var json = protector.Unprotect(message.ProtectedPayload);
        var payload = JsonSerializer.Deserialize<ProtectedEmailPayload>(json)
            ?? throw new InvalidOperationException("The protected outbox payload is invalid.");
        return new EmailMessage(message.Recipient, payload.Subject, payload.TextBody, payload.HtmlBody);
    }

    private sealed record ProtectedEmailPayload(string Subject, string TextBody, string? HtmlBody = null);
}
