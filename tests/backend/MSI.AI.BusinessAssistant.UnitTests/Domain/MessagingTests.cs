using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using MSI.AI.BusinessAssistant.Application.Features.Messaging;
using MSI.AI.BusinessAssistant.Domain.Common;
using MSI.AI.BusinessAssistant.Domain.Messaging;
using MSI.AI.BusinessAssistant.Domain.Platform;
using MSI.AI.BusinessAssistant.Infrastructure.Security;

namespace MSI.AI.BusinessAssistant.UnitTests.Domain;

public sealed class MessagingTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 25, 6, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Meta_signature_accepts_only_the_exact_hmac_of_the_raw_body()
    {
        var body = Encoding.UTF8.GetBytes("{\"object\":\"page\",\"text\":\"\\u0986\"}");
        var valid = "sha256=" + Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes("secret"), body));

        Assert.True(MetaSignature.IsValid("secret", body, valid));
        Assert.True(MetaSignature.IsValid("secret", body, valid.ToUpperInvariant().Replace("SHA256=", "sha256=", StringComparison.Ordinal)));
        Assert.False(MetaSignature.IsValid("other-secret", body, valid));
        Assert.False(MetaSignature.IsValid("secret", Encoding.UTF8.GetBytes("{\"object\":\"page\"}"), valid));
        Assert.False(MetaSignature.IsValid("secret", body, null));
        Assert.False(MetaSignature.IsValid("secret", body, "sha1=abc"));
        Assert.False(MetaSignature.IsValid("secret", body, "sha256=not-hex"));
        Assert.False(MetaSignature.IsValid("", body, valid));
    }

    private static TokenProtector Protector(byte fill) =>
        new(Options.Create(new TokenEncryptionOptions
        {
            CurrentVersion = 1,
            Keys = { ["1"] = Convert.ToBase64String(Enumerable.Repeat(fill, 32).ToArray()) },
        }));

    [Fact]
    public void Token_encryption_round_trips_and_never_stores_plain_text()
    {
        var protector = Protector(1);
        var (cipher, version) = protector.Protect("EAAB-page-token");

        Assert.Equal(1, version);
        Assert.DoesNotContain("EAAB", Encoding.UTF8.GetString(cipher), StringComparison.Ordinal);
        Assert.Equal("EAAB-page-token", protector.Unprotect(cipher, version));
        Assert.NotEqual(cipher, protector.Protect("EAAB-page-token").Ciphertext); // random nonce
    }

    [Fact]
    public void Token_decryption_fails_with_the_wrong_key_or_tampered_data()
    {
        var (cipher, version) = Protector(1).Protect("secret-token");

        Assert.ThrowsAny<CryptographicException>(() => Protector(2).Unprotect(cipher, version));
        cipher[^1] ^= 0xFF;
        Assert.ThrowsAny<CryptographicException>(() => Protector(1).Unprotect(cipher, version));
        Assert.Throws<InvalidOperationException>(() => Protector(1).Unprotect(cipher, 9));
    }

    [Fact]
    public void Messenger_event_parsing_handles_text_attachments_and_echoes()
    {
        var parsed = MessengerEvent.Parse("""
            {"sender":{"id":"PSID"},"recipient":{"id":"PAGE"},"timestamp":1764050000000,
             "message":{"mid":"m_1","text":"hi","attachments":[{"type":"image","payload":{"url":"https://x/y.jpg"}}]}}
            """);
        var echo = MessengerEvent.Parse("""{"sender":{"id":"PAGE"},"recipient":{"id":"PSID"},"timestamp":1,"message":{"mid":"m_2","is_echo":true,"text":"ok"}}""");

        Assert.Equal(("PSID", "m_1", "hi", false), (parsed.SenderId, parsed.Mid, parsed.Text, parsed.IsEcho));
        Assert.Equal("image", Assert.Single(parsed.Attachments).Type);
        Assert.True(echo.IsEcho);
        Assert.Equal("PSID", echo.RecipientId);
    }

    [Fact]
    public void Receipts_are_parsed_and_only_move_forward()
    {
        var delivery = MessengerReceipt.TryParse("""{"sender":{"id":"PSID"},"recipient":{"id":"PAGE"},"delivery":{"mids":["m1"],"watermark":1764050000000}}""");
        var read = MessengerReceipt.TryParse("""{"sender":{"id":"PSID"},"recipient":{"id":"PAGE"},"timestamp":1,"read":{"watermark":1764050060000}}""");
        Assert.NotNull(delivery);
        Assert.False(delivery.IsRead);
        Assert.True(read!.IsRead);
        Assert.Null(MessengerReceipt.TryParse("""{"sender":{"id":"PSID"},"message":{"mid":"m","text":"hi"}}"""));
        Assert.Equal("read:PAGE:PSID:1764050060000", read.EventKey("PAGE"));

        var c = NewConversation();
        Assert.Null(c.ReceiptFor(Now));
        c.CustomerReceivedUpTo(Now.AddMinutes(1), Now);
        Assert.Equal("delivered", c.ReceiptFor(Now));
        c.CustomerReadUpToMoment(Now.AddMinutes(2), Now);
        c.CustomerReadUpToMoment(Now.AddMinutes(-5), Now); // late, older receipt: ignored
        Assert.Equal("read", c.ReceiptFor(Now.AddMinutes(2)));
        Assert.Null(c.ReceiptFor(Now.AddMinutes(3)));       // sent after the watermark
    }

    [Fact]
    public void Reply_window_is_24_hours_from_the_last_customer_message()
    {
        var conversation = NewConversation();
        Assert.False(conversation.CanReply(Now)); // no customer message yet

        conversation.CustomerMessaged(Now, "hi", Now);
        Assert.True(conversation.CanReply(Now.AddHours(23)));
        Assert.False(conversation.CanReply(Now.AddHours(24).AddSeconds(1)));
        Assert.Equal(1, conversation.UnreadCount);
    }

    [Fact]
    public void Agent_reply_must_fit_messenger_limits() =>
        Assert.Throws<DomainException>(() => Message.AgentReply(NewConversation(), Guid.NewGuid(), new string('x', 2001), "k", Now));

    [Fact]
    public void Failed_jobs_back_off_and_die_after_max_attempts()
    {
        var job = Job.Enqueue("t", "{}", Now);
        typeof(Job).GetProperty(nameof(Job.Attempts))!.SetValue(job, (short)1);
        job.Failed("boom", Now);
        Assert.Equal(JobStatus.Pending, job.Status);
        Assert.Equal(Now.AddSeconds(10), job.RunAfter);

        typeof(Job).GetProperty(nameof(Job.Attempts))!.SetValue(job, job.MaxAttempts);
        job.Failed("boom", Now);
        Assert.Equal(JobStatus.Dead, job.Status);
    }

    private static Conversation NewConversation()
    {
        var org = Guid.NewGuid();
        var customer = Customer.FirstContact(org, "C", Now);
        var channel = ChannelConnection.ConnectFacebookPage(org, "1", "P", [1], 1, Guid.NewGuid(), Now);
        return Conversation.Start(CustomerChannelIdentity.Create(customer, channel, "psid", null, Now), Now);
    }
}
