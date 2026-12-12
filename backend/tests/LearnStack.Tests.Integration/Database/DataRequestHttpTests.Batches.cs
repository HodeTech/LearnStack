using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using FluentAssertions;
using LearnStack.SharedKernel.DataProtection;
using LearnStack.Tools.Seeder;
using Npgsql;
using Xunit;
using static LearnStack.Tests.Integration.Database.IdentityAuthorizationHttpProof;
using static LearnStack.Tests.Integration.Database.IdentityMembershipFixture;

namespace LearnStack.Tests.Integration.Database;

public sealed partial class DataRequestHttpTests
{
    private static Task<HttpResponseMessage> BatchAsync(HttpClient client, string token, Guid request, string ticket,
        int startIndex, bool retained, int count = 8) =>
        retained
            ? EntrySendAsync(client, token, "/chunk-batches?group=tenant", JsonSerializer.Serialize(new { requestId = request, ticket, startIndex, count }))
            : SendAsync(client, token, OwnPath + "/" + request.ToString("D") + "/artifact/chunk-batches", "POST",
                JsonSerializer.Serialize(new { ticket, startIndex, count }));

    [Fact]
    public async Task Retained_batches_download_a_stored_64_MiB_artifact_in_one_authorization_through_the_real_visitor_quota()
    {
        await using var proof = await CreatePreparedAsync();
        var tenant = English.TenantId.Value;
        const int size = 64 * 1024 * 1024;
        var (request, _, expected) = await DataExportTestKit.StoreBundleAsync(proof.Database.AppConnectionString,
            tenant, null, EnglishLearner.Value, LearnerMembership, size);
        using var client = RetainedClient(proof);
        var token = NativeToken(proof, EnglishLearner);
        using var minted = await EntrySendAsync(client, token, "/tickets?group=tenant", JsonSerializer.Serialize(new { requestId = request }));
        var grant = await JsonAsync(minted);
        grant.GetProperty("chunkCount").GetInt32().Should().Be(512);
        grant.GetProperty("byteCount").GetInt32().Should().Be(size);
        var ticket = grant.GetProperty("ticket").GetString()!;
        using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var length = 0;
        var retried = false;
        for (var start = 0; start < 512;)
        {
            using var response = await BatchAsync(client, token, request, ticket, start, true);
            if (response.StatusCode == HttpStatusCode.TooManyRequests && !retried)
            {
                start.Should().Be(59 * 8, "the ticket and each batch spend exactly one of sixty visitor permits");
                response.Headers.RetryAfter?.Delta.Should().NotBeNull();
                await Task.Delay(response.Headers.RetryAfter!.Delta!.Value + TimeSpan.FromSeconds(1));
                retried = true;
                continue;
            }

            response.StatusCode.Should().Be(HttpStatusCode.OK);
            response.Headers.CacheControl?.NoStore.Should().BeTrue();
            var wire = await response.Content.ReadAsByteArrayAsync();
            wire.Length.Should().BeLessThanOrEqualTo(1536 * 1024);
            using var json = JsonDocument.Parse(wire);
            var batch = json.RootElement;
            batch.EnumerateObject().Select(property => property.Name).Should().Equal("startIndex", "count", "chunkCount", "bytes");
            batch.GetProperty("startIndex").GetInt32().Should().Be(start);
            batch.GetProperty("count").GetInt32().Should().Be(8);
            batch.GetProperty("chunkCount").GetInt32().Should().Be(512);
            var bytes = batch.GetProperty("bytes").GetBytesFromBase64();
            bytes.Length.Should().Be(1024 * 1024);
            length += bytes.Length;
            digest.AppendData(bytes);
            start += 8;
        }

        retried.Should().BeTrue();
        length.Should().Be(size);
        digest.GetHashAndReset().Should().Equal(expected);
        (await AuditCountAsync(proof, tenant, null, "identity.data_export.read_chunk")).Should().Be(64);
        using var consumed = await BatchAsync(client, token, request, ticket, 0, true);
        await ProblemAsync(consumed, HttpStatusCode.NotFound, "not_found");
    }

    [Fact]
    public async Task A_corrupt_final_batch_discloses_nothing_and_the_same_ticket_serves_the_repaired_short_final_batch()
    {
        await using var proof = await CreatePreparedAsync();
        var tenant = English.TenantId.Value;
        const int size = 9 * DataRequestLimits.ChunkPlaintextBytes + 57;
        var (request, artifact, expected) = await DataExportTestKit.StoreBundleAsync(proof.Database.AppConnectionString,
            tenant, null, EnglishLearner.Value, LearnerMembership, size);
        using var client = RetainedClient(proof);
        var token = proof.Token(EnglishLearner, English);
        var path = OwnPath + "/" + request.ToString("D") + "/artifact";
        using var minted = await SendAsync(client, token, path + "/tickets", "POST", "{}");
        var ticket = (await JsonAsync(minted)).GetProperty("ticket").GetString()!;
        using (var foreign = await BatchAsync(client, proof.Token(EnglishAdmin, English), request, ticket, 0, false))
            await ProblemAsync(foreign, HttpStatusCode.NotFound, "not_found");
        using (var crossed = await BatchAsync(client, token, request, ticket, 0, true))
            await ProblemAsync(crossed, HttpStatusCode.NotFound, "not_found");
        using (var outside = await BatchAsync(client, token, request, ticket, 10, false))
            await ProblemAsync(outside, HttpStatusCode.NotFound, "not_found");
        foreach (var retained in new[] { false, true })
        {
            foreach (var invalid in new[] { -1, 0, 9, int.MaxValue })
            {
                using var refused = await BatchAsync(client, token, request, ticket, 0, retained, invalid);
                await ProblemAsync(refused, HttpStatusCode.BadRequest, "validation_failed");
            }
        }

        using var first = await BatchAsync(client, token, request, ticket, 0, false);
        var prefix = (await JsonAsync(first)).GetProperty("bytes").GetBytesFromBase64();
        using var legacy = await ChunkAsync(client, token, request, ticket, 0);
        (await JsonAsync(legacy)).GetProperty("bytes").GetBytesFromBase64().Should().Equal(prefix[..DataRequestLimits.ChunkPlaintextBytes]);

        await FlipLastTagAsync();
        using (var refused = await BatchAsync(client, token, request, ticket, 8, false))
        {
            var problem = await ProblemAsync(refused, HttpStatusCode.NotFound, "not_found");
            problem.TryGetProperty("bytes", out _).Should().BeFalse();
        }
        (await CountAsync(proof, tenant, null, "SELECT count(*) FROM public.data_export_tickets WHERE consumed_at IS NOT NULL"))
            .Should().Be(0);
        await FlipLastTagAsync();
        using var final = await BatchAsync(client, token, request, ticket, 8, false);
        var suffix = await JsonAsync(final);
        suffix.GetProperty("startIndex").GetInt32().Should().Be(8);
        suffix.GetProperty("count").GetInt32().Should().Be(2);
        suffix.GetProperty("chunkCount").GetInt32().Should().Be(10);
        SHA256.HashData([.. prefix, .. suffix.GetProperty("bytes").GetBytesFromBase64()]).Should().Equal(expected);
        using var spent = await ChunkAsync(client, token, request, ticket, 0);
        await ProblemAsync(spent, HttpStatusCode.NotFound, "not_found");

        // Fault injection only. Every disclosure and verification runs through the app role.
        async Task FlipLastTagAsync()
        {
            await using var owner = (NpgsqlConnection)await PostgresFixture.OpenAsync(proof.Database.MigrationConnectionString);
            await using var transaction = await owner.BeginTransactionAsync();
            await ExecuteAsync(owner, transaction, "ALTER TABLE public.data_export_chunks DISABLE TRIGGER tg_data_export_chunks_mutation_guard");
            await ScopeAsync(owner, transaction, tenant);
            await ExecuteAsync(owner, transaction, """
                UPDATE public.data_export_chunks SET tag=set_byte(tag, 0, get_byte(tag, 0) # 1)
                WHERE artifact_id=@artifact AND chunk_index=9
                """, ("artifact", artifact));
            await ExecuteAsync(owner, transaction, "ALTER TABLE public.data_export_chunks ENABLE TRIGGER tg_data_export_chunks_mutation_guard");
            await transaction.CommitAsync();
        }
    }

    [Fact]
    public async Task The_retained_scope_label_is_confined_to_the_exact_host_and_group_and_keeps_discovery_unchanged()
    {
        await using var proof = await CreatePreparedAsync();
        using var client = RetainedClient(proof);
        var branch = English.DefaultOrganization;
        await proof.Database.AddMembershipAsync(English, EnglishLearner, branch.OrganizationId);
        var token = NativeToken(proof, EnglishLearner);
        using (var scopes = await EntrySendAsync(client, token, "/scopes"))
            foreach (var item in (await JsonAsync(scopes)).GetProperty("items").EnumerateArray())
                item.EnumerateObject().Select(p => p.Name).Should().Equal("tenantId", "organizationId");

        const string path = "/scope-label?group=";
        using (var wide = await EntrySendAsync(client, token, path + "tenant"))
            (await JsonAsync(wide)).GetProperty("displayName").ValueKind.Should().Be(JsonValueKind.Null);
        using (var exact = await EntrySendAsync(client, token, path + branch.OrganizationId.Value.ToString("D")))
        {
            var label = await JsonAsync(exact);
            label.EnumerateObject().Select(p => p.Name).Should().Equal("displayName");
            label.GetProperty("displayName").GetString().Should().Be(branch.DisplayName);
        }
        using (var sibling = await EntrySendAsync(client, token, path + English.SecondOrganization.OrganizationId.Value.ToString("D")))
            await ProblemAsync(sibling, HttpStatusCode.NotFound, "not_found");
        using (var foreign = await EntrySendAsync(client, token, path + "tenant", host: SeedData.Yoga.Host))
            await ProblemAsync(foreign, HttpStatusCode.NotFound, "not_found");
        foreach (var malformed in new[] { "/scope-label", path + "tenant&limit=1", path + "tenant&group=tenant" })
        {
            using var refused = await EntrySendAsync(client, token, malformed);
            await ProblemAsync(refused, HttpStatusCode.BadRequest, "validation_failed");
        }
        (await AuditCountAsync(proof, English.TenantId.Value, branch.OrganizationId.Value, "identity.data_request.read_scope_label"))
            .Should().Be(1);
        (await AuditCountAsync(proof, English.TenantId.Value, null, "identity.data_request.read_scope_label")).Should().Be(1);
    }
}
