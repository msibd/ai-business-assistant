using MSI.AI.BusinessAssistant.Domain.Common;
using MSI.AI.BusinessAssistant.Domain.Organizations;

namespace MSI.AI.BusinessAssistant.UnitTests.Domain;

public sealed class MembershipTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 25, 10, 0, 0, TimeSpan.Zero);
    private static readonly Guid Org = Guid.NewGuid();

    private static OrganizationMember Member(OrganizationRole role, Guid? org = null) =>
        OrganizationMember.Create(org ?? Org, Guid.NewGuid(), role, Now);

    [Fact]
    public void Transfer_makes_target_owner_and_old_owner_admin()
    {
        var owner = Member(OrganizationRole.Owner);
        var agent = Member(OrganizationRole.Agent);

        OrganizationMember.TransferOwnership(owner, agent, Now);

        Assert.Equal(OrganizationRole.Owner, agent.Role);
        Assert.Equal(OrganizationRole.Admin, owner.Role);
    }

    [Fact]
    public void Transfer_requires_current_owner_and_another_member_of_same_org()
    {
        var owner = Member(OrganizationRole.Owner);
        Assert.Throws<DomainException>(() => OrganizationMember.TransferOwnership(Member(OrganizationRole.Admin), Member(OrganizationRole.Agent), Now));
        Assert.Throws<DomainException>(() => OrganizationMember.TransferOwnership(owner, owner, Now));
        Assert.Throws<DomainException>(() => OrganizationMember.TransferOwnership(owner, Member(OrganizationRole.Agent, Guid.NewGuid()), Now));
    }

    [Fact]
    public void Owner_role_can_not_be_assigned_or_changed_directly()
    {
        Assert.Throws<DomainException>(() => Member(OrganizationRole.Agent).ChangeRole(OrganizationRole.Owner, Now));
        Assert.Throws<DomainException>(() => Member(OrganizationRole.Owner).ChangeRole(OrganizationRole.Admin, Now));
    }

    [Fact]
    public void Invitation_lifecycle()
    {
        var invitation = Invitation.Create(Org, "A@B.COM", OrganizationRole.Agent, new byte[32], Guid.NewGuid(), Now);

        Assert.True(invitation.IsPending(Now));
        Assert.False(invitation.IsPending(Now + Invitation.Lifetime));

        invitation.Accept(Now.AddHours(1));
        Assert.False(invitation.IsPending(Now.AddHours(1)));
        Assert.Throws<DomainException>(() => invitation.Accept(Now.AddHours(2)));
    }

    [Fact]
    public void Revoked_or_expired_invitation_cannot_be_accepted()
    {
        var revoked = Invitation.Create(Org, "A@B.COM", OrganizationRole.Viewer, new byte[32], Guid.NewGuid(), Now);
        revoked.Revoke(Now);
        Assert.Throws<DomainException>(() => revoked.Accept(Now));

        var expired = Invitation.Create(Org, "A@B.COM", OrganizationRole.Viewer, new byte[32], Guid.NewGuid(), Now);
        Assert.Throws<DomainException>(() => expired.Accept(Now + Invitation.Lifetime + TimeSpan.FromSeconds(1)));
    }

    [Fact]
    public void Owners_are_never_invited() =>
        Assert.Throws<DomainException>(() => Invitation.Create(Org, "A@B.COM", OrganizationRole.Owner, new byte[32], Guid.NewGuid(), Now));
}
