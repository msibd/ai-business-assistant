using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using MSI.AI.BusinessAssistant.Domain.AiAgents;
using MSI.AI.BusinessAssistant.Domain.Messaging;

namespace MSI.AI.BusinessAssistant.Infrastructure.Persistence.Configurations;

// AI agents, runs and usage (DATABASE.md §5.6 + Phase 5 additions).

internal sealed class AiAgentConfig : IEntityTypeConfiguration<AiAgent>
{
    public void Configure(EntityTypeBuilder<AiAgent> e)
    {
        e.ToTable("ai_agents", t =>
        {
            t.HasCheckConstraint("ck_ai_agents_tone", EnumText.CheckIn<AiTone>("tone"));
            t.HasCheckConstraint("ck_ai_agents_language_mode", EnumText.CheckIn<AiLanguageMode>("language_mode"));
            t.HasCheckConstraint("ck_ai_agents_outside_hours", EnumText.CheckIn<OutsideHoursBehavior>("outside_hours_behavior"));
            t.HasCheckConstraint("ck_ai_agents_model_tier", EnumText.CheckIn<AiModelTier>("model_tier"));
            t.HasCheckConstraint("ck_ai_agents_booking_mode", EnumText.CheckIn<BookingMode>("booking_mode"));
            t.HasCheckConstraint("ck_ai_agents_instructions_len", $"char_length(custom_instructions) <= {AiAgent.MaxInstructionsLength}");
            t.HasCheckConstraint("ck_ai_agents_greeting_len", $"char_length(greeting_message) <= {AiAgent.MaxGreetingLength}");
            t.HasCheckConstraint("ck_ai_agents_clinic_info_len", $"char_length(clinic_info) <= {AiAgent.MaxClinicInfoLength}");
        });
        e.HasTenantKey();
        // One agent per business for now (the UI shows only one); several agents per Page can come later.
        e.HasIndex(x => x.OrganizationId).IsUnique().HasDatabaseName("ux_ai_agents_organization");
        e.Property(x => x.Name).IsRequired().HasMaxLength(AiAgent.MaxNameLength);
        e.Property(x => x.Tone).AsSnakeText();
        e.Property(x => x.LanguageMode).AsSnakeText();
        e.Property(x => x.OutsideHoursBehavior).AsSnakeText();
        e.Property(x => x.ModelTier).AsSnakeText();
        e.Property(x => x.BookingMode).AsSnakeText();
        e.Property(x => x.HandoffKeywords).HasColumnType("text[]");
        e.OwnsMany(x => x.BusinessHours, b => b.ToJson());
        e.Property<uint>("xmin").IsRowVersion();
    }
}

internal sealed class AiRunConfig : IEntityTypeConfiguration<AiRun>
{
    public void Configure(EntityTypeBuilder<AiRun> e)
    {
        e.ToTable("ai_runs", t =>
        {
            t.HasCheckConstraint("ck_ai_runs_outcome", EnumText.CheckIn<AiRunOutcome>("outcome"));
            t.HasCheckConstraint("ck_ai_runs_numbers",
                "input_tokens >= 0 AND cached_input_tokens >= 0 AND output_tokens >= 0 AND estimated_cost_usd >= 0 AND latency_ms >= 0 AND tool_call_count >= 0");
        });
        e.HasTenantKey();
        e.Property(x => x.Provider).IsRequired().HasMaxLength(40);
        e.Property(x => x.Model).IsRequired().HasMaxLength(80);
        e.Property(x => x.EstimatedCostUsd).HasPrecision(12, 6);
        e.Property(x => x.Outcome).AsSnakeText();
        e.Property(x => x.ErrorCode).HasMaxLength(80);
        e.HasOne<Conversation>().WithMany()
            .HasForeignKey(x => new { x.OrganizationId, x.ConversationId })
            .HasPrincipalKey(c => new { c.OrganizationId, c.Id })
            .OnDelete(DeleteBehavior.Cascade);
        e.HasIndex(x => new { x.OrganizationId, x.CreatedAt }).HasDatabaseName("ix_ai_runs_org_created");
    }
}

internal sealed class AiUsageMonthlyConfig : IEntityTypeConfiguration<AiUsageMonthly>
{
    public void Configure(EntityTypeBuilder<AiUsageMonthly> e)
    {
        e.ToTable("ai_usage_monthly", t => t.HasCheckConstraint("ck_ai_usage_monthly_numbers",
            "replies >= 0 AND test_messages >= 0 AND cost_usd >= 0 AND extract(day from month) = 1"));
        e.HasTenantKey();
        e.Property(x => x.CostUsd).HasPrecision(14, 6);
        // The upsert in AiUsageCounter relies on this exact unique key.
        e.HasIndex(x => new { x.OrganizationId, x.Month }).IsUnique().HasDatabaseName("ux_ai_usage_monthly_org_month");
    }
}
