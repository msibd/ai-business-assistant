using MSI.AI.BusinessAssistant.Application.Features.Organizations;
using MSI.AI.BusinessAssistant.Domain.Common;
using MSI.AI.BusinessAssistant.Domain.Organizations;

namespace MSI.AI.BusinessAssistant.UnitTests.Domain;

public sealed class OrganizationTests
{
    [Theory]
    [InlineData("smile-dental", true)]
    [InlineData("abc", true)]
    [InlineData("clinic-2026", true)]
    [InlineData("ab", false)]
    [InlineData("-start", false)]
    [InlineData("end-", false)]
    [InlineData("double--hyphen", false)]
    [InlineData("Upper", false)]
    [InlineData("space here", false)]
    [InlineData("হাসি", false)]
    public void Slug_rules(string slug, bool valid) => Assert.Equal(valid, Organization.IsValidSlug(slug));

    [Fact]
    public void Slug_longer_than_50_is_invalid() => Assert.False(Organization.IsValidSlug(new string('a', 51)));

    [Theory]
    [InlineData("Smile Dental Care", "smile-dental-care")]
    [InlineData("  Dr. Karim's Chamber!! ", "dr-karim-s-chamber")]
    [InlineData("City Dental 24/7", "city-dental-24-7")]
    public void Slug_from_ascii_name(string name, string expected) => Assert.Equal(expected, SlugGenerator.FromName(name));

    [Fact]
    public void Slug_from_bangla_name_is_random_but_valid()
    {
        var slug = SlugGenerator.FromName("হাসি ডেন্টাল");
        Assert.StartsWith("clinic-", slug, StringComparison.Ordinal);
        Assert.True(Organization.IsValidSlug(slug));
    }

    [Fact]
    public void Slug_with_suffix_stays_valid_and_within_limit()
    {
        var slug = SlugGenerator.WithSuffix(new string('a', 50));
        Assert.True(Organization.IsValidSlug(slug));
    }

    [Fact]
    public void Create_rejects_empty_name() =>
        Assert.Throws<DomainException>(() =>
            Organization.Create(" ", "valid-slug", Industry.Healthcare, "Asia/Dhaka", "bn", DateTimeOffset.UtcNow));

    [Fact]
    public void New_organization_defaults_to_active_bdt_and_one_year_retention()
    {
        var org = Organization.Create("Clinic", "clinic", Industry.Healthcare, "Asia/Dhaka", "bn", DateTimeOffset.UtcNow);
        Assert.True(org.IsActive);
        Assert.Equal("BDT", org.Currency);
        Assert.Equal(365, org.MessageRetentionDays);
    }

    [Theory]
    [InlineData(OrganizationRole.Owner, OrganizationRole.Admin, true)]
    [InlineData(OrganizationRole.Admin, OrganizationRole.Admin, true)]
    [InlineData(OrganizationRole.Agent, OrganizationRole.Admin, false)]
    [InlineData(OrganizationRole.Viewer, OrganizationRole.Agent, false)]
    public void Role_hierarchy(OrganizationRole has, OrganizationRole required, bool expected)
    {
        var member = OrganizationMember.Create(Guid.NewGuid(), Guid.NewGuid(), has, DateTimeOffset.UtcNow);
        Assert.Equal(expected, member.HasAtLeast(required));
    }
}
