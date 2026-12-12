using System.Net;
using System.Text.Json;
using FluentAssertions;
using LearnStack.Modules.Tenancy.Application.Contracts.Seeding;
using LearnStack.Tools.Seeder;
using Xunit;
using static LearnStack.Tests.Integration.Database.IdentityAuthorizationHttpProof;

namespace LearnStack.Tests.Integration.Database;

public sealed partial class DataRequestHttpTests
{
    [Fact]
    public async Task Tenant_Scoped_Export_Contains_No_Foreign_Tenant_Rows()
    {
        await using var proof = await CreatePreparedAsync();
        using var client = proof.Client();
        var english = SeedData.IdentityMemberships.Single(row => row.MembershipId == LearnerMembership);
        const string YogaName = "Studio export learner";
        var yogaMember = await proof.Database.AddMembershipAsync(SeedData.Yoga, EnglishLearner, displayName: YogaName);

        // Each excluded profile must itself be observable in the other tenant's real export.
        await CheckExportAsync(English, LearnerMembership, english.DisplayName, SeedData.Yoga, yogaMember, YogaName);
        await CheckExportAsync(SeedData.Yoga, yogaMember, YogaName, English, LearnerMembership, english.DisplayName);

        async Task CheckExportAsync(SeedTenant tenant, Guid membership, string name,
            SeedTenant foreign, Guid foreignMembership, string foreignName)
        {
            var id = tenant.TenantId.Value;
            var other = SeedData.IdentityMemberships.Single(row => row.Identity.Tenant == tenant && row.IsFirstAdmin);
            // CountAsync verifies learnstack_app and announces the exact group. Both the subject and an
            // unrelated person's profile must exist there before the subject predicate is exercised.
            (await CountAsync(proof, id, null, """
                SELECT count(*) FROM public.memberships m
                JOIN public.membership_profiles p ON p.tenant_id=m.tenant_id AND p.membership_id=m.id
                WHERE m.tenant_id=@tenant AND m.organization_id IS NULL AND m.status='Active'
                  AND ((m.user_id=@actor AND m.id=@member AND p.display_name=@name)
                    OR (m.user_id=@other AND m.id=@otherMember AND p.display_name=@otherName))
                """, ("tenant", id), ("actor", EnglishLearner.Value), ("member", membership), ("name", name),
                ("other", other.Identity.UserId.Value), ("otherMember", other.MembershipId), ("otherName", other.DisplayName)))
                .Should().Be(2);

            // Both management hosts are tenant-wide, including Yoga whose public host selects an organization.
            var host = SeedAdministrationOriginManifest.Find(tenant.TenantId)!.Host;
            var token = proof.Token(EnglishLearner, tenant);
            using var filed = await SendAsync(client, token, OwnPath + "/exports", "POST", "{}", key: Key(), host: host);
            var request = (await JsonAsync(filed, HttpStatusCode.Accepted)).GetProperty("id").GetGuid();
            await RunExportAsync(proof, id, null, request);
            var path = OwnPath + "/" + request.ToString("D") + "/artifact";
            using var minted = await SendAsync(client, token, path + "/tickets", "POST", "{}", host: host);
            var grant = await JsonAsync(minted);
            var chunks = grant.GetProperty("chunkCount").GetInt32();
            chunks.Should().BeInRange(1, 8, "the complete seeded export fits in one batch");
            var ticket = grant.GetProperty("ticket").GetString();
            using var read = await SendAsync(client, token, path + "/chunk-batches", "POST",
                JsonSerializer.Serialize(new { ticket, startIndex = 0, count = 8 }), host: host);
            var batch = await JsonAsync(read);
            batch.GetProperty("startIndex").GetInt32().Should().Be(0);
            batch.GetProperty("count").GetInt32().Should().Be(chunks);
            batch.GetProperty("chunkCount").GetInt32().Should().Be(chunks);
            var bytes = batch.GetProperty("bytes").GetBytesFromBase64();
            bytes.LongLength.Should().Be(grant.GetProperty("byteCount").GetInt64());

            using var bundle = JsonDocument.Parse(bytes);
            var root = bundle.RootElement;
            root.GetProperty("request").GetProperty("id").GetGuid().Should().Be(request);
            root.GetProperty("request").GetProperty("scope").GetString().Should().Be("tenant");
            root.GetProperty("truncated").EnumerateObject().Should().BeEmpty();
            var members = root.GetProperty("sections").GetProperty("identity").GetProperty("memberships");
            members.GetArrayLength().Should().Be(1);
            members[0].GetProperty("profile").GetProperty("display_name").GetString().Should().Be(name);
            var text = root.GetRawText();
            text.Should().NotContain(foreignName).And.NotContain(other.DisplayName);
            foreach (var excluded in new[] { foreign.TenantId.Value, foreignMembership, other.Identity.UserId.Value, other.MembershipId })
                text.Should().NotContainEquivalentOf(excluded.ToString("D"));
        }
    }
}
