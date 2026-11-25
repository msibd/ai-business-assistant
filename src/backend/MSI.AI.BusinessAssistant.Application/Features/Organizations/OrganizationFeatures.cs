using System.Text;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using MSI.AI.BusinessAssistant.Application.Abstractions;
using MSI.AI.BusinessAssistant.Application.Common;
using MSI.AI.BusinessAssistant.Domain.Organizations;

namespace MSI.AI.BusinessAssistant.Application.Features.Organizations;

public sealed record CreateOrganizationRequest(string Name, string? Slug, string? Industry, string? Timezone, string? Locale);

public sealed record UpdateOrganizationRequest(string Name, string Timezone, string Locale);

public sealed record OrganizationDto(
    Guid Id, string Name, string Slug, string Industry, string Timezone, string Currency, string Locale,
    string Status, string MyRole);

internal static class OrganizationRules
{
    /// <summary>Only the Healthcare pack exists in the MVP (D1). Other industries unlock with their packs.</summary>
    public static readonly string[] EnabledIndustries = ["healthcare"];

    public static readonly string[] Locales = ["bn", "en"];

    public static bool IsKnownTimezone(string? id) => id is not null && TimeZoneInfo.TryFindSystemTimeZoneById(id, out _);
}

public sealed class CreateOrganizationRequestValidator : AbstractValidator<CreateOrganizationRequest>
{
    public CreateOrganizationRequestValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(Organization.NameMaxLength);
        RuleFor(x => x.Slug).Must(s => s is null || Organization.IsValidSlug(s))
            .WithMessage("Use 3–50 lowercase letters, digits or single hyphens.");
        RuleFor(x => x.Industry).Must(i => i is null || OrganizationRules.EnabledIndustries.Contains(i))
            .WithMessage("Only 'healthcare' is available right now.");
        RuleFor(x => x.Timezone).Must(t => t is null || OrganizationRules.IsKnownTimezone(t))
            .WithMessage("Unknown time zone.");
        RuleFor(x => x.Locale).Must(l => l is null || OrganizationRules.Locales.Contains(l))
            .WithMessage("Locale must be 'bn' or 'en'.");
    }
}

public sealed class UpdateOrganizationRequestValidator : AbstractValidator<UpdateOrganizationRequest>
{
    public UpdateOrganizationRequestValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(Organization.NameMaxLength);
        RuleFor(x => x.Timezone).Must(OrganizationRules.IsKnownTimezone).WithMessage("Unknown time zone.");
        RuleFor(x => x.Locale).Must(l => OrganizationRules.Locales.Contains(l)).WithMessage("Locale must be 'bn' or 'en'.");
    }
}

/// <summary>Builds a URL slug from a business name. Non-ASCII names (e.g. Bangla) get a random slug.</summary>
public static class SlugGenerator
{
    public static string FromName(string name)
    {
        var builder = new StringBuilder();
        foreach (var c in name.Trim().ToLowerInvariant())
        {
            if (c is (>= 'a' and <= 'z') or (>= '0' and <= '9'))
            {
                builder.Append(c);
            }
            else if (builder.Length > 0 && builder[^1] != '-')
            {
                builder.Append('-');
            }
        }

        var slug = builder.ToString().Trim('-');
        if (slug.Length > 40)
        {
            slug = slug[..40].TrimEnd('-');
        }

        return slug.Length >= Organization.SlugMinLength ? slug : "clinic-" + RandomSuffix();
    }

    public static string WithSuffix(string slug) => $"{slug[..Math.Min(slug.Length, 43)].TrimEnd('-')}-{RandomSuffix()}";

    private static string RandomSuffix() => Convert.ToHexStringLower(System.Security.Cryptography.RandomNumberGenerator.GetBytes(3));
}

/// <summary>Creates an organization with the caller as its Owner, in one transaction with the audit record.</summary>
public sealed class CreateOrganizationHandler(
    IAppDbContext db,
    ICurrentUser currentUser,
    ITenantContext tenant,
    AuditTrail audit,
    TimeProvider clock)
{
    public async Task<Result<OrganizationDto>> HandleAsync(CreateOrganizationRequest request, CancellationToken ct)
    {
        if (currentUser.UserId is not { } userId)
        {
            return Error.Unauthorized("not_authenticated", "Please sign in.");
        }

        string slug;
        if (request.Slug is { } requested)
        {
            if (await db.Organizations.AnyAsync(o => o.Slug == requested, ct))
            {
                return Error.Conflict("slug_taken", "This address is already taken.", "slug");
            }

            slug = requested;
        }
        else
        {
            slug = SlugGenerator.FromName(request.Name);
            if (await db.Organizations.AnyAsync(o => o.Slug == slug, ct))
            {
                slug = SlugGenerator.WithSuffix(slug);
            }
        }

        var now = clock.GetUtcNow();
        var organization = Organization.Create(request.Name, slug, Industry.Healthcare,
            request.Timezone ?? "Asia/Dhaka", request.Locale ?? "bn", now);

        // The caller becomes the tenant they are creating, so the tenant write guard accepts the owner row.
        tenant.Set(organization.Id, OrganizationRole.Owner);

        db.Organizations.Add(organization);
        db.OrganizationMembers.Add(OrganizationMember.Create(organization.Id, userId, OrganizationRole.Owner, now));
        audit.Record(AuditActions.OrganizationCreated, organization.Id, "organization", organization.Id,
            new { organization.Name, organization.Slug });

        await db.SaveChangesAsync(ct);
        return organization.ToDto(OrganizationRole.Owner);
    }
}

/// <summary>Requires <see cref="TenantAccess"/> to have run (tenant context set).</summary>
public sealed class GetOrganizationHandler(IAppDbContext db, ITenantContext tenant)
{
    public async Task<Result<OrganizationDto>> HandleAsync(CancellationToken ct)
    {
        var organization = await db.Organizations.SingleOrDefaultAsync(o => o.Id == tenant.OrganizationId, ct);
        return organization is null ? Error.NotFound() : organization.ToDto(tenant.Role!.Value);
    }
}

public sealed class UpdateOrganizationHandler(IAppDbContext db, ITenantContext tenant, AuditTrail audit, TimeProvider clock)
{
    public async Task<Result<OrganizationDto>> HandleAsync(UpdateOrganizationRequest request, CancellationToken ct)
    {
        var organization = await db.Organizations.SingleOrDefaultAsync(o => o.Id == tenant.OrganizationId, ct);
        if (organization is null)
        {
            return Error.NotFound();
        }

        var before = new { organization.Name, organization.Timezone, organization.Locale };
        organization.UpdateProfile(request.Name, request.Timezone, request.Locale, clock.GetUtcNow());
        audit.Record(AuditActions.OrganizationUpdated, organization.Id, "organization", organization.Id,
            new { before, after = new { organization.Name, organization.Timezone, organization.Locale } });

        await db.SaveChangesAsync(ct);
        return organization.ToDto(tenant.Role!.Value);
    }
}

internal static class OrganizationMapping
{
    public static OrganizationDto ToDto(this Organization o, OrganizationRole myRole) => new(
        o.Id, o.Name, o.Slug, o.Industry.ToString().ToLowerInvariant(), o.Timezone, o.Currency, o.Locale,
        o.Status.ToString().ToLowerInvariant(), myRole.ToString().ToLowerInvariant());
}
