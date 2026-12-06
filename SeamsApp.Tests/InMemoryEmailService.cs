using SeamsApp.Interfaces.Services.Commands;

namespace SeamsApp.Tests;

/// <summary>
/// In-memory stand-in for the real email transport. Records every send so tests
/// can assert on outbound mail (OTP, application approvals, invitations) without
/// touching the network.
/// </summary>
public class InMemoryEmailService : IEmailService
{
    private readonly List<SentEmail> _sent = new();

    public IReadOnlyList<SentEmail> Sent => _sent;

    public Task SendOtpEmailAsync(string toEmail, string otpCode)
    {
        _sent.Add(new SentEmail(toEmail, SentEmailKind.Otp, otpCode));
        return Task.CompletedTask;
    }

    public Task SendApplicationApprovedEmailAsync(string toEmail, string firstName, string tempPassword)
    {
        _sent.Add(new SentEmail(toEmail, SentEmailKind.ApplicationApproved, tempPassword));
        return Task.CompletedTask;
    }

    public Task SendSchoolAdminInvitationEmailAsync(string toEmail, string schoolName, string acceptLink)
    {
        _sent.Add(new SentEmail(toEmail, SentEmailKind.SchoolAdminInvitation, acceptLink));
        return Task.CompletedTask;
    }

    public Task SendAccountCreatedEmailAsync(string toEmail, string roleLabel, string tempPassword)
    {
        _sent.Add(new SentEmail(toEmail, SentEmailKind.AccountCreated, tempPassword));
        return Task.CompletedTask;
    }
}

public enum SentEmailKind
{
    Otp,
    ApplicationApproved,
    SchoolAdminInvitation,
    AccountCreated
}

public sealed record SentEmail(string To, SentEmailKind Kind, string Payload);
