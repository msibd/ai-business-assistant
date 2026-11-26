using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using MSI.AI.BusinessAssistant.Domain.Messaging;
using MSI.AI.BusinessAssistant.Domain.Organizations;
using MSI.AI.BusinessAssistant.Domain.Platform;
using MSI.AI.BusinessAssistant.Infrastructure.Identity;

namespace MSI.AI.BusinessAssistant.Infrastructure.Persistence.Configurations;

// Channels, customers and messaging (DATABASE.md §5.4–5.5) plus platform tables (§5.8).

internal sealed class ChannelConnectionConfig : IEntityTypeConfiguration<ChannelConnection>
{
    public void Configure(EntityTypeBuilder<ChannelConnection> e)
    {
        e.ToTable("channel_connections", t =>
        {
            t.HasCheckConstraint("ck_channel_connections_provider", EnumText.CheckIn<ChannelProvider>("provider"));
            t.HasCheckConstraint("ck_channel_connections_status", EnumText.CheckIn<ChannelStatus>("status"));
        });
        e.HasTenantKey();
        e.Property(x => x.Provider).AsSnakeText();
        e.Property(x => x.Status).AsSnakeText();
        e.Property(x => x.ExternalId).IsRequired().HasMaxLength(64);
        e.Property(x => x.DisplayName).IsRequired().HasMaxLength(300);
        e.Property(x => x.AccessTokenCiphertext).IsRequired();
        e.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.ConnectedByUserId).OnDelete(DeleteBehavior.SetNull);
        // One Page can be active in only one business: otherwise its messages could reach the wrong tenant.
        e.HasIndex(x => new { x.Provider, x.ExternalId }).IsUnique().HasFilter("status <> 'disconnected'")
            .HasDatabaseName("ux_channel_connections_active_external");
        e.Property<uint>("xmin").IsRowVersion();
    }
}

internal sealed class CustomerConfig : IEntityTypeConfiguration<Customer>
{
    public void Configure(EntityTypeBuilder<Customer> e)
    {
        e.ToTable("customers", t =>
        {
            t.HasCheckConstraint("ck_customers_phone", @"phone IS NULL OR phone ~ '^\+[0-9]{8,15}$'");
            t.HasCheckConstraint("ck_customers_notes_len", "char_length(notes) <= 2000");
        });
        e.HasTenantKey();
        e.Property(x => x.DisplayName).IsRequired().HasMaxLength(200);
        e.Property(x => x.Phone).HasMaxLength(16);
        e.Property(x => x.Tags).HasColumnType("text[]");
        e.HasIndex(x => new { x.OrganizationId, x.LastSeenAt }).IsDescending(false, true);
        e.HasIndex(x => x.DisplayName).HasMethod("gin").HasOperators("gin_trgm_ops");
        e.Property<uint>("xmin").IsRowVersion();
    }
}

internal sealed class CustomerChannelIdentityConfig : IEntityTypeConfiguration<CustomerChannelIdentity>
{
    public void Configure(EntityTypeBuilder<CustomerChannelIdentity> e)
    {
        e.ToTable("customer_channel_identities");
        e.HasTenantKey();
        e.Property(x => x.ExternalUserId).IsRequired().HasMaxLength(64);
        e.Property(x => x.ProfileName).HasMaxLength(200);
        e.HasOne<Customer>().WithMany().HasForeignKey(x => new { x.OrganizationId, x.CustomerId })
            .HasPrincipalKey(c => new { c.OrganizationId, c.Id }).OnDelete(DeleteBehavior.Cascade);
        e.HasOne<ChannelConnection>().WithMany().HasForeignKey(x => new { x.OrganizationId, x.ChannelConnectionId })
            .HasPrincipalKey(c => new { c.OrganizationId, c.Id }).OnDelete(DeleteBehavior.Cascade);
        e.HasIndex(x => new { x.ChannelConnectionId, x.ExternalUserId }).IsUnique();
    }
}

internal sealed class ConversationConfig : IEntityTypeConfiguration<Conversation>
{
    public void Configure(EntityTypeBuilder<Conversation> e)
    {
        e.ToTable("conversations", t =>
        {
            t.HasCheckConstraint("ck_conversations_status", EnumText.CheckIn<ConversationStatus>("status"));
            t.HasCheckConstraint("ck_conversations_mode", EnumText.CheckIn<HandlingMode>("handling_mode"));
            t.HasCheckConstraint("ck_conversations_unread", "unread_count >= 0");
        });
        e.HasTenantKey();
        e.Property(x => x.Status).AsSnakeText();
        e.Property(x => x.HandlingMode).AsSnakeText();
        e.Property(x => x.HandoffReason).HasMaxLength(50);
        e.Property(x => x.LastMessagePreview).HasMaxLength(120);
        e.HasOne<ChannelConnection>().WithMany().HasForeignKey(x => new { x.OrganizationId, x.ChannelConnectionId })
            .HasPrincipalKey(c => new { c.OrganizationId, c.Id }).OnDelete(DeleteBehavior.Restrict);
        e.HasOne<Customer>().WithMany().HasForeignKey(x => new { x.OrganizationId, x.CustomerId })
            .HasPrincipalKey(c => new { c.OrganizationId, c.Id }).OnDelete(DeleteBehavior.Cascade);
        e.HasOne<CustomerChannelIdentity>().WithMany().HasForeignKey(x => new { x.OrganizationId, x.CustomerIdentityId })
            .HasPrincipalKey(i => new { i.OrganizationId, i.Id }).OnDelete(DeleteBehavior.Cascade);
        // Single-column FK: removing a member must set only this column to null.
        e.HasOne<OrganizationMember>().WithMany().HasForeignKey(x => x.AssignedMemberId).OnDelete(DeleteBehavior.SetNull);
        e.HasIndex(x => new { x.OrganizationId, x.Status, x.LastMessageAt }).IsDescending(false, false, true);
        e.HasIndex(x => new { x.OrganizationId, x.AssignedMemberId, x.Status });
        e.HasIndex(x => x.CustomerIdentityId).IsUnique().HasFilter("status = 'open'").HasDatabaseName("ux_conversations_one_open_per_identity");
        e.Property<uint>("xmin").IsRowVersion();
    }
}

internal sealed class MessageConfig : IEntityTypeConfiguration<Message>
{
    public void Configure(EntityTypeBuilder<Message> e)
    {
        e.ToTable("messages", t =>
        {
            t.HasCheckConstraint("ck_messages_direction", EnumText.CheckIn<MessageDirection>("direction"));
            t.HasCheckConstraint("ck_messages_sender", EnumText.CheckIn<MessageSender>("sender_type"));
            t.HasCheckConstraint("ck_messages_delivery", EnumText.CheckIn<DeliveryStatus>("delivery_status"));
            t.HasCheckConstraint("ck_messages_text_len", "char_length(text) <= 20000");
        });
        e.HasTenantKey();
        e.Property(x => x.Direction).AsSnakeText();
        e.Property(x => x.SenderType).AsSnakeText();
        e.Property(x => x.DeliveryStatus).AsSnakeText();
        e.Property(x => x.ExternalId).HasMaxLength(200);
        e.Property(x => x.IdempotencyKey).HasMaxLength(100);
        e.Property(x => x.ErrorCode).HasMaxLength(50);
        // Single-column FK on purpose: SET NULL on a composite tenant key would also null organization_id.
        e.HasOne<MSI.AI.BusinessAssistant.Domain.AiAgents.AiRun>().WithMany().HasForeignKey(x => x.AiRunId).OnDelete(DeleteBehavior.SetNull);
        e.Ignore(x => x.Preview);
        e.OwnsMany(x => x.Attachments, a => a.ToJson());
        e.HasOne<Conversation>().WithMany().HasForeignKey(x => new { x.OrganizationId, x.ConversationId })
            .HasPrincipalKey(c => new { c.OrganizationId, c.Id }).OnDelete(DeleteBehavior.Cascade);
        e.HasOne<OrganizationMember>().WithMany().HasForeignKey(x => x.SenderMemberId).OnDelete(DeleteBehavior.SetNull);
        e.HasIndex(x => new { x.ConversationId, x.SentAt });
        e.HasIndex(x => new { x.OrganizationId, x.ExternalId }).IsUnique().HasFilter("external_id IS NOT NULL");
        e.HasIndex(x => new { x.OrganizationId, x.IdempotencyKey }).IsUnique().HasFilter("idempotency_key IS NOT NULL");
    }
}

internal sealed class InboundWebhookEventConfig : IEntityTypeConfiguration<InboundWebhookEvent>
{
    public void Configure(EntityTypeBuilder<InboundWebhookEvent> e)
    {
        e.ToTable("inbound_webhook_events", t => t.HasCheckConstraint("ck_webhook_events_status", EnumText.CheckIn<WebhookEventStatus>("status")));
        e.HasKey(x => x.Id);
        e.Property(x => x.Provider).IsRequired().HasMaxLength(30);
        e.Property(x => x.EventKey).IsRequired().HasMaxLength(200);
        e.Property(x => x.ExternalAccountId).IsRequired().HasMaxLength(64);
        e.Property(x => x.Payload).HasColumnType("jsonb");
        e.Property(x => x.Status).AsSnakeText();
        e.Property(x => x.LastError).HasMaxLength(500);
        e.HasIndex(x => new { x.Provider, x.EventKey }).IsUnique(); // idempotency for Meta retries
        e.HasIndex(x => new { x.Status, x.CreatedAt });
    }
}

internal sealed class JobConfig : IEntityTypeConfiguration<Job>
{
    public void Configure(EntityTypeBuilder<Job> e)
    {
        e.ToTable("jobs", t => t.HasCheckConstraint("ck_jobs_status", EnumText.CheckIn<JobStatus>("status")));
        e.HasKey(x => x.Id);
        e.Property(x => x.Type).IsRequired().HasMaxLength(100);
        e.Property(x => x.Payload).HasColumnType("jsonb");
        e.Property(x => x.Status).AsSnakeText();
        e.Property(x => x.DedupeKey).HasMaxLength(200);
        e.Property(x => x.LockedBy).HasMaxLength(200);
        e.Property(x => x.LastError).HasMaxLength(1000);
        e.HasIndex(x => x.RunAfter).HasFilter("status = 'pending'").HasDatabaseName("ix_jobs_due");
        e.HasIndex(x => x.LockedUntil).HasFilter("status = 'running'").HasDatabaseName("ix_jobs_running");
        e.HasIndex(x => x.DedupeKey).IsUnique().HasFilter("dedupe_key IS NOT NULL AND status IN ('pending', 'running')");
    }
}
