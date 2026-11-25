using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace MSI.AI.BusinessAssistant.IntegrationTests.Organizations;

public sealed partial class MemberAndInvitationTests(PostgresFixture postgres)
{
    private static string NewEmail() => $"user-{Guid.NewGuid():N}@example.com";

    private static async Task<Guid> CreateOrgAsync(HttpClient client, CancellationToken ct)
    {
        var response = await client.PostJsonAsync("/api/v1/orgs", new { name = "Team Clinic" }, ct);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("id").GetGuid();
    }

    private static string InviteToken(TestApiFactory factory, string email)
    {
        var match = InviteLinkRegex().Match(factory.Email.LastTo(email).TextBody);
        Assert.True(match.Success, "invitation link not found");
        return Uri.UnescapeDataString(match.Groups["token"].Value);
    }

    private static async Task<HttpResponseMessage> InviteAsync(HttpClient client, Guid orgId, string email, string role, CancellationToken ct) =>
        await client.PostJsonAsync($"/api/v1/orgs/{orgId}/invitations", new { email, role }, ct);

    /// <summary>Invites <paramref name="email"/>, signs that person up and accepts. Returns their signed-in client.</summary>
    private static async Task<HttpClient> JoinAsync(TestApiFactory factory, HttpClient inviter, Guid orgId, string email, string role, CancellationToken ct)
    {
        Assert.Equal(HttpStatusCode.OK, (await InviteAsync(inviter, orgId, email, role, ct)).StatusCode);
        var token = InviteToken(factory, email);
        var invitee = await factory.SignedInClientAsync(email, ct);
        var accept = await invitee.PostJsonAsync("/api/v1/invitations/accept", new { token }, ct);
        Assert.Equal(HttpStatusCode.OK, accept.StatusCode);
        return invitee;
    }

    private static async Task<JsonElement[]> MembersAsync(HttpClient client, Guid orgId, CancellationToken ct) =>
        [.. (await client.GetFromJsonAsync<JsonElement>($"/api/v1/orgs/{orgId}/members", ct)).EnumerateArray()];

    private static Guid MemberIdOf(JsonElement[] members, string email) =>
        members.Single(m => m.GetProperty("email").GetString() == email).GetProperty("id").GetGuid();

    [Fact]
    public async Task Invite_accept_joins_with_the_invited_role()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = await TestApiFactory.CreateMigratedAsync(postgres, ct);
        using var owner = await factory.SignedInClientAsync(NewEmail(), ct);
        var orgId = await CreateOrgAsync(owner, ct);
        var email = NewEmail();

        using var agent = await JoinAsync(factory, owner, orgId, email, "agent", ct);

        var me = await agent.GetFromJsonAsync<JsonElement>("/api/v1/me", ct);
        var membership = me.GetProperty("memberships")[0];
        Assert.Equal(orgId, membership.GetProperty("organizationId").GetGuid());
        Assert.Equal("agent", membership.GetProperty("role").GetString());
        Assert.Equal(2, (await MembersAsync(owner, orgId, ct)).Length);
    }

    [Fact]
    public async Task Invitation_token_is_single_use_and_bound_to_the_invited_email()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = await TestApiFactory.CreateMigratedAsync(postgres, ct);
        using var owner = await factory.SignedInClientAsync(NewEmail(), ct);
        var orgId = await CreateOrgAsync(owner, ct);
        var invited = NewEmail();
        await InviteAsync(owner, orgId, invited, "viewer", ct);
        var token = InviteToken(factory, invited);

        using var someoneElse = await factory.SignedInClientAsync(NewEmail(), ct);
        var wrongAccount = await someoneElse.PostJsonAsync("/api/v1/invitations/accept", new { token }, ct);
        Assert.Equal(HttpStatusCode.Forbidden, wrongAccount.StatusCode);
        Assert.Equal("invitation_email_mismatch", await wrongAccount.ProblemCodeAsync(ct));

        using var right = await factory.SignedInClientAsync(invited, ct);
        Assert.Equal(HttpStatusCode.OK, (await right.PostJsonAsync("/api/v1/invitations/accept", new { token }, ct)).StatusCode);

        var reuse = await right.PostJsonAsync("/api/v1/invitations/accept", new { token }, ct);
        Assert.Equal(HttpStatusCode.BadRequest, reuse.StatusCode);
        Assert.Equal("invalid_invitation", await reuse.ProblemCodeAsync(ct));
    }

    [Fact]
    public async Task Revoked_invitation_cannot_be_accepted()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = await TestApiFactory.CreateMigratedAsync(postgres, ct);
        using var owner = await factory.SignedInClientAsync(NewEmail(), ct);
        var orgId = await CreateOrgAsync(owner, ct);
        var invited = NewEmail();
        var created = await (await InviteAsync(owner, orgId, invited, "viewer", ct)).Content.ReadFromJsonAsync<JsonElement>(ct);
        var token = InviteToken(factory, invited);

        var revoke = await owner.DeleteAsync(new Uri($"/api/v1/orgs/{orgId}/invitations/{created.GetProperty("id").GetGuid()}", UriKind.Relative), ct);
        Assert.Equal(HttpStatusCode.NoContent, revoke.StatusCode);
        var pending = await owner.GetFromJsonAsync<JsonElement>($"/api/v1/orgs/{orgId}/invitations", ct);
        Assert.Equal(0, pending.GetArrayLength());

        using var invitee = await factory.SignedInClientAsync(invited, ct);
        var accept = await invitee.PostJsonAsync("/api/v1/invitations/accept", new { token }, ct);
        Assert.Equal(HttpStatusCode.BadRequest, accept.StatusCode);
    }

    [Fact]
    public async Task Duplicate_pending_invitation_and_existing_member_are_conflicts()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = await TestApiFactory.CreateMigratedAsync(postgres, ct);
        var ownerEmail = NewEmail();
        using var owner = await factory.SignedInClientAsync(ownerEmail, ct);
        var orgId = await CreateOrgAsync(owner, ct);
        var invited = NewEmail();
        await InviteAsync(owner, orgId, invited, "viewer", ct);

        var duplicate = await InviteAsync(owner, orgId, invited, "agent", ct);
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        Assert.Equal("invitation_pending", await duplicate.ProblemCodeAsync(ct));

        var self = await InviteAsync(owner, orgId, ownerEmail, "agent", ct);
        Assert.Equal(HttpStatusCode.Conflict, self.StatusCode);
        Assert.Equal("already_member", await self.ProblemCodeAsync(ct));
    }

    [Fact]
    public async Task Admin_can_invite_agents_but_not_admins()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = await TestApiFactory.CreateMigratedAsync(postgres, ct);
        using var owner = await factory.SignedInClientAsync(NewEmail(), ct);
        var orgId = await CreateOrgAsync(owner, ct);
        using var admin = await JoinAsync(factory, owner, orgId, NewEmail(), "admin", ct);

        Assert.Equal(HttpStatusCode.OK, (await InviteAsync(admin, orgId, NewEmail(), "agent", ct)).StatusCode);
        var adminInvite = await InviteAsync(admin, orgId, NewEmail(), "admin", ct);
        Assert.Equal(HttpStatusCode.Forbidden, adminInvite.StatusCode);
        Assert.Equal("owner_required", await adminInvite.ProblemCodeAsync(ct));
    }

    [Fact]
    public async Task Agents_and_viewers_cannot_manage_members_or_invitations()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = await TestApiFactory.CreateMigratedAsync(postgres, ct);
        using var owner = await factory.SignedInClientAsync(NewEmail(), ct);
        var orgId = await CreateOrgAsync(owner, ct);
        using var agent = await JoinAsync(factory, owner, orgId, NewEmail(), "agent", ct);

        Assert.Equal(HttpStatusCode.Forbidden, (await agent.GetAsync(new Uri($"/api/v1/orgs/{orgId}/members", UriKind.Relative), ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await InviteAsync(agent, orgId, NewEmail(), "viewer", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await agent.GetAsync(new Uri($"/api/v1/orgs/{orgId}/invitations", UriKind.Relative), ct)).StatusCode);
    }

    [Fact]
    public async Task Only_owner_changes_roles_and_owner_role_cannot_be_assigned()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = await TestApiFactory.CreateMigratedAsync(postgres, ct);
        var ownerEmail = NewEmail();
        using var owner = await factory.SignedInClientAsync(ownerEmail, ct);
        var orgId = await CreateOrgAsync(owner, ct);
        var agentEmail = NewEmail();
        using var agent = await JoinAsync(factory, owner, orgId, agentEmail, "agent", ct);
        using var admin = await JoinAsync(factory, owner, orgId, NewEmail(), "admin", ct);
        var members = await MembersAsync(owner, orgId, ct);
        var agentId = MemberIdOf(members, agentEmail);
        var ownerId = MemberIdOf(members, ownerEmail);

        var byAdmin = await admin.PatchAsJsonAsync($"/api/v1/orgs/{orgId}/members/{agentId}", new { role = "viewer" }, ct);
        Assert.Equal(HttpStatusCode.Forbidden, byAdmin.StatusCode);

        var toOwner = await owner.PatchAsJsonAsync($"/api/v1/orgs/{orgId}/members/{agentId}", new { role = "owner" }, ct);
        Assert.Equal(HttpStatusCode.BadRequest, toOwner.StatusCode);

        var ownSelf = await owner.PatchAsJsonAsync($"/api/v1/orgs/{orgId}/members/{ownerId}", new { role = "viewer" }, ct);
        Assert.Equal(HttpStatusCode.Conflict, ownSelf.StatusCode);
        Assert.Equal("owner_role_fixed", await ownSelf.ProblemCodeAsync(ct));

        var promote = await owner.PatchAsJsonAsync($"/api/v1/orgs/{orgId}/members/{agentId}", new { role = "admin" }, ct);
        Assert.Equal(HttpStatusCode.OK, promote.StatusCode);
        Assert.Equal("admin", (await promote.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("role").GetString());

        // The new role takes effect immediately: the former agent can now list members.
        Assert.Equal(HttpStatusCode.OK, (await agent.GetAsync(new Uri($"/api/v1/orgs/{orgId}/members", UriKind.Relative), ct)).StatusCode);
    }

    [Fact]
    public async Task Removal_rules_admin_removes_agents_anyone_leaves_owner_stays_and_access_ends_immediately()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = await TestApiFactory.CreateMigratedAsync(postgres, ct);
        var ownerEmail = NewEmail();
        using var owner = await factory.SignedInClientAsync(ownerEmail, ct);
        var orgId = await CreateOrgAsync(owner, ct);
        var adminEmail = NewEmail();
        var admin2Email = NewEmail();
        var agentEmail = NewEmail();
        var viewerEmail = NewEmail();
        using var admin = await JoinAsync(factory, owner, orgId, adminEmail, "admin", ct);
        using var admin2 = await JoinAsync(factory, owner, orgId, admin2Email, "admin", ct);
        using var agent = await JoinAsync(factory, owner, orgId, agentEmail, "agent", ct);
        using var viewer = await JoinAsync(factory, owner, orgId, viewerEmail, "viewer", ct);
        var members = await MembersAsync(owner, orgId, ct);

        Uri MemberUri(string email) => new($"/api/v1/orgs/{orgId}/members/{MemberIdOf(members, email)}", UriKind.Relative);

        Assert.Equal(HttpStatusCode.Forbidden, (await admin.DeleteAsync(MemberUri(admin2Email), ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.DeleteAsync(MemberUri(ownerEmail), ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.DeleteAsync(MemberUri(agentEmail), ct)).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync(MemberUri(agentEmail), ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await agent.GetAsync(new Uri($"/api/v1/orgs/{orgId}", UriKind.Relative), ct)).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await viewer.DeleteAsync(MemberUri(viewerEmail), ct)).StatusCode); // leaves
        Assert.Equal(HttpStatusCode.Conflict, (await owner.DeleteAsync(MemberUri(ownerEmail), ct)).StatusCode);
    }

    [Fact]
    public async Task Ownership_transfer_swaps_owner_and_admin()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = await TestApiFactory.CreateMigratedAsync(postgres, ct);
        var ownerEmail = NewEmail();
        using var owner = await factory.SignedInClientAsync(ownerEmail, ct);
        var orgId = await CreateOrgAsync(owner, ct);
        var nextEmail = NewEmail();
        using var next = await JoinAsync(factory, owner, orgId, nextEmail, "agent", ct);
        var nextId = MemberIdOf(await MembersAsync(owner, orgId, ct), nextEmail);

        var transfer = await owner.PostJsonAsync($"/api/v1/orgs/{orgId}/transfer-ownership", new { memberId = nextId }, ct);
        Assert.Equal(HttpStatusCode.NoContent, transfer.StatusCode);

        var members = await MembersAsync(next, orgId, ct);
        string RoleOf(string email) => members.Single(m => m.GetProperty("email").GetString() == email).GetProperty("role").GetString()!;
        Assert.Equal("owner", RoleOf(nextEmail));
        Assert.Equal("admin", RoleOf(ownerEmail));

        var again = await owner.PostJsonAsync($"/api/v1/orgs/{orgId}/transfer-ownership", new { memberId = nextId }, ct);
        Assert.Equal(HttpStatusCode.Forbidden, again.StatusCode);
    }

    [Fact]
    public async Task Member_ids_of_another_tenant_are_not_found()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = await TestApiFactory.CreateMigratedAsync(postgres, ct);
        using var ownerA = await factory.SignedInClientAsync(NewEmail(), ct);
        using var ownerB = await factory.SignedInClientAsync(NewEmail(), ct);
        var orgA = await CreateOrgAsync(ownerA, ct);
        var orgB = await CreateOrgAsync(ownerB, ct);
        var memberOfB = (await MembersAsync(ownerB, orgB, ct))[0].GetProperty("id").GetGuid();

        var change = await ownerA.PatchAsJsonAsync($"/api/v1/orgs/{orgA}/members/{memberOfB}", new { role = "viewer" }, ct);
        var remove = await ownerA.DeleteAsync(new Uri($"/api/v1/orgs/{orgA}/members/{memberOfB}", UriKind.Relative), ct);
        var transfer = await ownerA.PostJsonAsync($"/api/v1/orgs/{orgA}/transfer-ownership", new { memberId = memberOfB }, ct);

        Assert.Equal(HttpStatusCode.NotFound, change.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, remove.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, transfer.StatusCode);
    }

    [GeneratedRegex(@"/invite\?token=(?<token>[^\s]+)")]
    private static partial Regex InviteLinkRegex();
}
