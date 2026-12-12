using System.Text.RegularExpressions;
using FluentAssertions;
using LearnStack.Modules.Identity.Infrastructure.Persistence;
using LearnStack.Modules.Tenancy.Infrastructure.Persistence;
using LearnStack.Infrastructure.Persistence;
using LearnStack.SharedKernel.Identity;
using LearnStack.SharedKernel.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Npgsql;
using Xunit;

namespace LearnStack.Tests.Integration.Database;

public sealed partial class GlobalIdentitySchemaTests
{
    internal static IReadOnlyDictionary<string, string> WithCheckProofs { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["users"] = nameof(Global_User_INSERT_refuses_wrong_or_absent_subject_scope),
        ["identity_authority"] = nameof(Authority_anchor_writes_require_the_deployment_owner_and_singleton_installation),
        ["identity_creation_capacity"] = nameof(Authority_anchor_writes_require_the_deployment_owner_and_singleton_installation),
    };

    [Fact]
    public async Task Global_User_INSERT_refuses_wrong_or_absent_subject_scope()
    {
        await using var database = await DisposableSchemaDatabase.CreateAsync(fixture.Postgres);
        await InstallAuthorityAsync(database.MigrationConnectionString);
        var own = NewSubject();
        await InsertPairAsync(database.AppConnectionString, own);
        // Isolate WITH CHECK from the earlier INSERT capacity fence. This
        // disposable fixture removes only that fence; observed writes still
        // connect as learnstack_app and must fail the actual self policy.
        await using (var setup = (NpgsqlConnection)await PostgresFixture.OpenAsync(database.MigrationConnectionString))
            await ExecuteAsync(setup, null, """
                DROP TRIGGER tg_users_creation_capacity ON public.users;
                DROP TRIGGER tg_users_creation_capacity_record ON public.users;
                """);
        foreach (var missing in new[] { false, true })
        {
            await using var app = (NpgsqlConnection)await PostgresFixture.OpenAsync(database.AppConnectionString);
            await using var transaction = await app.BeginTransactionAsync();
            (await ScalarAsync<bool>(app, transaction, """
                SELECT bool_and(has_column_privilege(current_user,'public.users',column_name,'INSERT'))
                FROM unnest(ARRAY['id','authority_id','subject_key','provider_subject','status','creation_audit_id',
                    'creation_audit_timestamp','created_at','created_by','row_version']) AS column_name
                """)).Should().BeTrue();
            if (missing) await ClearAsync(app, transaction);
            else await AnnounceAsync(app, transaction, own);
            var insert = () => InsertUserAsync(app, transaction, NewSubject(), Guid.CreateVersion7(), Guid.CreateVersion7(), DateTimeOffset.UtcNow);
            (await insert.Should().ThrowAsync<PostgresException>()).Which.SqlState.Should().Be("42501",
                "the initial row must fail self WITH CHECK before any deferred creation witness can run");
            await transaction.RollbackAsync();
        }
        await using var read = (NpgsqlConnection)await PostgresFixture.OpenAsync(database.AppConnectionString);
        await using var scope = await read.BeginTransactionAsync();
        await AnnounceAsync(read, scope, own);
        (await ScalarAsync<long>(read, scope, "SELECT count(*) FROM public.users")).Should().Be(1);
    }

    [Fact]
    public async Task Authority_anchor_writes_require_the_deployment_owner_and_singleton_installation()
    {
        await using var database = await DisposableSchemaDatabase.CreateAsync(fixture.Postgres);
        var appInstall = () => InstallAuthorityAsync(database.AppConnectionString);
        (await appInstall.Should().ThrowAsync<PostgresException>()).Which.SqlState.Should().Be("42501");
        await using (var owner = (NpgsqlConnection)await PostgresFixture.OpenAsync(database.MigrationConnectionString))
            await ExecuteAsync(owner, null, "GRANT INSERT ON public.identity_authority TO learnstack_app");
        await using (var app = (NpgsqlConnection)await PostgresFixture.OpenAsync(database.AppConnectionString))
            (await ScalarAsync<bool>(app, null, "SELECT has_table_privilege(current_user,'public.identity_authority','INSERT')")).Should().BeTrue();
        // The test-only grant is committed on this isolated database. A valid
        // first singleton row must now be refused by WITH CHECK itself.
        (await appInstall.Should().ThrowAsync<PostgresException>()).Which.SqlState.Should().Be("42501");
        await InstallAuthorityAsync(database.MigrationConnectionString);
        await using (var app = (NpgsqlConnection)await PostgresFixture.OpenAsync(database.AppConnectionString))
        {
            (await ScalarAsync<long>(app, null, "SELECT count(*) FROM public.identity_authority")).Should().Be(1);
            foreach (var statement in new[] { "UPDATE public.identity_authority SET issuer=issuer", "DELETE FROM public.identity_authority", "TRUNCATE public.identity_authority" })
            {
                var mutation = () => ExecuteAsync(app, null, statement);
                (await mutation.Should().ThrowAsync<PostgresException>()).Which.SqlState.Should().Be("42501");
            }
        }
        await AssertCreationCapacityWithCheckAsync(database);
    }

    private static async Task AssertCreationCapacityWithCheckAsync(DisposableSchemaDatabase database)
    {
        // This platform control has no TenantId. Use the installed authority as
        // its valid parent, and isolate WITH CHECK from the denied table grant.
        await using var owner = (NpgsqlConnection)await PostgresFixture.OpenAsync(database.MigrationConnectionString);
        var metadata = await CapacityProtectionAsync(owner);
        (await ScalarAsync<bool>(owner, null, """
            SELECT relrowsecurity AND relforcerowsecurity FROM pg_class
            WHERE oid='public.identity_creation_capacity'::regclass
            """)).Should().BeTrue();
        (await ScalarAsync<long>(owner, null, "SELECT count(*) FROM public.identity_creation_capacity")).Should().Be(1);
        await using var app = (NpgsqlConnection)await PostgresFixture.OpenAsync(database.AppConnectionString);
        (await ScalarAsync<string>(app, null, "SELECT current_user")).Should().Be("learnstack_app");
        (await ScalarAsync<bool>(app, null,
            "SELECT has_table_privilege(current_user,'public.identity_creation_capacity','INSERT')")).Should().BeFalse();
        await using var insert = new NpgsqlCommand("""
            INSERT INTO public.identity_creation_capacity
                (authority_id,minute_window,minute_attempts,day_window,day_attempts,allocated_users)
            VALUES (@authority,date_trunc('minute',clock_timestamp()),0,date_trunc('day',clock_timestamp()),0,0)
            """, app);
        insert.Parameters.AddWithValue("authority", GlobalIdentitySchemaFixture.Authority.Value);
        try
        {
            // Test-owned setup only, in a new database with no retained Users.
            // Removing the existing row avoids a duplicate-key counterexample.
            await ExecuteAsync(owner, null, """
                DELETE FROM public.identity_creation_capacity;
                GRANT INSERT ON public.identity_creation_capacity TO learnstack_app;
                """);
            (await ScalarAsync<bool>(app, null,
                "SELECT has_table_privilege(current_user,'public.identity_creation_capacity','INSERT')")).Should().BeTrue();
            var write = () => insert.ExecuteNonQueryAsync();
            var refused = (await write.Should().ThrowAsync<PostgresException>()).Which;
            refused.SqlState.Should().Be(PostgresErrorCodes.InsufficientPrivilege);
            refused.MessageText.Should().Contain("row-level security");
            (await ScalarAsync<long>(owner, null, "SELECT count(*) FROM public.identity_creation_capacity")).Should().Be(0);

            // Commit only the WRITE predicate fault. USING, FORCE RLS, columns,
            // parent, constraints and the granted statement are unchanged.
            await ExecuteAsync(owner, null,
                "ALTER POLICY identity_creation_capacity_owner ON public.identity_creation_capacity WITH CHECK (true)");
            (await insert.ExecuteNonQueryAsync()).Should().Be(1,
                "the identical valid app write must become observable when only WITH CHECK is weakened");
            (await ScalarAsync<long>(owner, null, """
                SELECT count(*) FROM public.identity_creation_capacity
                WHERE authority_id=(SELECT authority_id FROM public.identity_authority WHERE id=1)
                  AND minute_attempts=0 AND day_attempts=0 AND allocated_users=0
                """)).Should().Be(1);
        }
        finally
        {
            await ExecuteAsync(owner, null, """
                ALTER POLICY identity_creation_capacity_owner ON public.identity_creation_capacity
                    WITH CHECK (current_user='learnstack_migration');
                REVOKE INSERT ON public.identity_creation_capacity FROM learnstack_app;
                """);
        }
        (await CapacityProtectionAsync(owner)).Should().Be(metadata,
            "the isolated control restores exact policy, owner, RLS and ACL metadata");
        (await ScalarAsync<bool>(app, null,
            "SELECT has_table_privilege(current_user,'public.identity_creation_capacity','INSERT')")).Should().BeFalse();
    }

    private static Task<string> CapacityProtectionAsync(NpgsqlConnection owner) => ScalarAsync<string>(owner, null, """
        SELECT jsonb_build_object('owner',c.relowner,'rls',c.relrowsecurity,'force',c.relforcerowsecurity,'acl',c.relacl,
            'policies',(SELECT jsonb_agg(jsonb_build_array(policyname,permissive,roles,cmd,qual,with_check) ORDER BY policyname)
                FROM pg_policies WHERE schemaname='public' AND tablename='identity_creation_capacity'))::text
        FROM pg_class c WHERE c.oid='public.identity_creation_capacity'::regclass
        """);

    [Fact]
    public async Task Applied_function_bodies_signatures_privileges_and_trigger_callers_match_the_compiled_migration()
    {
        await using var owner = (NpgsqlConnection)await PostgresFixture.OpenAsync(fixture.Postgres.MigrationConnectionString);
        (await FunctionViolationsAsync(owner)).Should().BeEmpty();
    }

    [Theory]
    [InlineData("body", "fn_identity_audit_evidence:body")]
    [InlineData("privilege", "fn_identity_audit_evidence:public-execute")]
    [InlineData("caller", "fn_identity_user_creation_audit_guard:trigger-callers")]
    [InlineData("extra-definer", "public:definer-census")]
    [InlineData("prepare-owner", "fn_identity_invitation_prepare_allowed:execution-owner")]
    [InlineData("publish-grant", "fn_identity_export_publish_allowed:execution-grantees")]
    [InlineData("export-verifier-grant", "fn_identity_verify_subject_export_request:execution-grantees")]
    [InlineData("export-policy-grant", "membership_allowed:execution-grantees")]
    public async Task Applied_function_inspector_rejects_committed_widening_and_a_clean_twin_passes(
        string fault, string expectedViolation)
    {
        await using var clean = await DisposableSchemaDatabase.CreateAsync(fixture.Postgres);
        await using var dirty = await DisposableSchemaDatabase.CreateAsync(fixture.Postgres);
        await using (var owner = (NpgsqlConnection)await PostgresFixture.OpenAsync(dirty.MigrationConnectionString))
        {
            (await FunctionViolationsAsync(owner)).Should().BeEmpty();
            var definition = CompiledFunctions().Single(function => function.Name == "fn_identity_audit_evidence");
            var mutation = fault switch
            {
                "body" => definition.Definition.Replace("CREATE FUNCTION", "CREATE OR REPLACE FUNCTION", StringComparison.Ordinal)
                    .Replace(definition.Body, "\nBEGIN RETURN true; END\n", StringComparison.Ordinal),
                "privilege" => "GRANT EXECUTE ON FUNCTION public.fn_identity_audit_evidence(uuid,timestamptz,uuid,bytea,uuid,text,text) TO PUBLIC",
                "caller" => "DROP TRIGGER tg_users_creation_audit ON public.users",
                "export-verifier-grant" => "GRANT EXECUTE ON FUNCTION public.fn_identity_verify_subject_export_request(uuid,uuid,uuid) TO learnstack_app",
                "prepare-owner" => "ALTER FUNCTION public.fn_identity_invitation_prepare_allowed(uuid,uuid,uuid) OWNER TO learnstack_app",
                "publish-grant" => "GRANT EXECUTE ON FUNCTION public.fn_identity_export_publish_allowed(uuid) TO learnstack_platform",
                "export-policy-grant" => "GRANT EXECUTE ON FUNCTION audit_export_private.membership_allowed(uuid,uuid) TO learnstack_audit_export",
                "extra-definer" => """
                    CREATE FUNCTION public.fn_unrelated_definer_probe() RETURNS boolean
                    LANGUAGE sql SECURITY DEFINER SET search_path=pg_catalog AS $$ SELECT true $$;
                    REVOKE ALL ON FUNCTION public.fn_unrelated_definer_probe() FROM PUBLIC;
                    """,
                _ => throw new InvalidOperationException("Unknown planted function fault."),
            };
            // No surrounding transaction: the fault commits before independent connections inspect it.
            if (fault == "prepare-owner")
                await fixture.Postgres.ExecuteAsSuperuserAsync(mutation, new NpgsqlConnectionStringBuilder(dirty.MigrationConnectionString).Database!);
            else
                await ExecuteAsync(owner, null, mutation);
        }

        await using (var observer = (NpgsqlConnection)await PostgresFixture.OpenAsync(dirty.MigrationConnectionString))
            (await FunctionViolationsAsync(observer)).Should().Contain(expectedViolation);
        await using (var observer = (NpgsqlConnection)await PostgresFixture.OpenAsync(clean.MigrationConnectionString))
            (await FunctionViolationsAsync(observer)).Should().BeEmpty();

        if (fault == "body")
        {
            var subject = NewSubject();
            (await MissingEvidenceAsync(clean.AppConnectionString, subject)).Should().BeFalse();
            (await MissingEvidenceAsync(dirty.AppConnectionString, subject)).Should().BeTrue(
                "the committed replacement really widens the app-callable evidence result");
        }
        if (fault == "caller")
        {
            await InstallAuthorityAsync(clean.MigrationConnectionString);
            await InstallAuthorityAsync(dirty.MigrationConnectionString);
            var orphan = () => InsertOrphanAsync(clean.AppConnectionString, NewSubject());
            (await orphan.Should().ThrowAsync<PostgresException>()).Which.SqlState.Should().Be("23514");
            await InsertOrphanAsync(dirty.AppConnectionString, NewSubject());
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Independent_app_probe_detects_a_committed_self_RLS_widening(bool widened)
    {
        await using var database = await DisposableSchemaDatabase.CreateAsync(fixture.Postgres);
        await InstallAuthorityAsync(database.MigrationConnectionString);
        var own = NewSubject();
        var foreign = NewSubject();
        await InsertPairAsync(database.AppConnectionString, own);
        var foreignPair = await InsertPairAsync(database.AppConnectionString, foreign);
        if (widened)
        {
            await using var owner = (NpgsqlConnection)await PostgresFixture.OpenAsync(database.MigrationConnectionString);
            await ExecuteAsync(owner, null, "ALTER POLICY users_isolation ON public.users USING (true)");
        }

        await using var app = (NpgsqlConnection)await PostgresFixture.OpenAsync(database.AppConnectionString);
        await using var transaction = await app.BeginTransactionAsync();
        await AnnounceAsync(app, transaction, own);
        // Raw SQL deliberately omits EF's independent filter: it must observe the RLS fault.
        await using var read = new NpgsqlCommand("SELECT count(*) FROM public.users WHERE id=@foreign", app, transaction);
        read.Parameters.AddWithValue("foreign", foreignPair.Target);
        ((long)(await read.ExecuteScalarAsync())!).Should().Be(widened ? 1 : 0);
        (await ScalarAsync<long>(app, transaction, "SELECT count(*) FROM public.users")).Should().Be(widened ? 2 : 1,
            "the clean twin must see its own row, so an empty table or missing SELECT grant cannot mask the boundary");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Owner_DELETE_probe_detects_guard_removal_while_app_delete_stays_denied(bool removed)
    {
        await using var database = await DisposableSchemaDatabase.CreateAsync(fixture.Postgres);
        await InstallAuthorityAsync(database.MigrationConnectionString);
        var subject = NewSubject();
        var pair = await InsertPairAsync(database.AppConnectionString, subject);
        if (removed)
        {
            await using var setup = (NpgsqlConnection)await PostgresFixture.OpenAsync(database.MigrationConnectionString);
            await ExecuteAsync(setup, null, "DROP TRIGGER tg_users_no_delete ON public.users");
        }

        await using (var app = (NpgsqlConnection)await PostgresFixture.OpenAsync(database.AppConnectionString))
            (await ScalarAsync<bool>(app, null, "SELECT has_table_privilege(current_user,'public.users','DELETE')")).Should().BeFalse();
        await using var owner = (NpgsqlConnection)await PostgresFixture.OpenAsync(database.MigrationConnectionString);
        (await ScalarAsync<long>(owner, null, "SELECT count(*) FROM public.users")).Should().Be(1,
            "the owner arm must expose an actual target before the mutation probe");
        await using var delete = new NpgsqlCommand("DELETE FROM public.users WHERE id=@target", owner);
        delete.Parameters.AddWithValue("target", pair.Target);
        if (removed)
        {
            (await delete.ExecuteNonQueryAsync()).Should().Be(1);
            (await ScalarAsync<long>(owner, null, "SELECT count(*) FROM public.users")).Should().Be(0);
        }
        else
        {
            var mutate = () => delete.ExecuteNonQueryAsync();
            (await mutate.Should().ThrowAsync<PostgresException>()).Which.SqlState.Should().Be("23514");
            (await ScalarAsync<long>(owner, null, "SELECT count(*) FROM public.users")).Should().Be(1);
        }
    }

    internal static async Task<IReadOnlyList<string>> FunctionViolationsAsync(NpgsqlConnection owner)
    {
        var expected = CompiledFunctions();
        var issues = new List<string>();
        var actualDefiners = await SchemaQueries.ReadStringsAsync(owner, """
            SELECT p.proname FROM pg_proc p JOIN pg_namespace n ON n.oid=p.pronamespace
            WHERE n.nspname='public' AND p.prosecdef ORDER BY p.proname
            """, null);
        if (!actualDefiners.SequenceEqual(expected.Where(function => function.Definer).Select(function => function.Name).Order(StringComparer.Ordinal)))
            issues.Add("public:definer-census");

        var privateFunctions = await SchemaQueries.ReadStringsAsync(owner, """
            SELECT p.proname FROM pg_proc p WHERE p.pronamespace='audit_export_private'::regnamespace ORDER BY p.proname
            """, null);
        if (!privateFunctions.SequenceEqual(["membership_allowed", "read_page", "verified_scope"]))
            issues.Add("audit_export_private:function-census");

        foreach (var function in expected)
        {
            await using var command = new NpgsqlCommand("""
                SELECT p.prosrc,pg_get_function_result(p.oid),p.prosecdef,p.proretset,l.lanname,r.rolname,r.rolbypassrls,
                    p.provolatile::text,COALESCE(p.proconfig,ARRAY[]::text[]),pg_get_function_identity_arguments(p.oid),
                    p.pronargdefaults,has_function_privilege('learnstack_app',p.oid,'EXECUTE'),
                    EXISTS(SELECT 1 FROM aclexplode(COALESCE(p.proacl,acldefault('f',p.proowner))) a WHERE a.grantee=0 AND a.privilege_type='EXECUTE'),
                    ARRAY(SELECT (CASE WHEN a.grantee=0 THEN 'PUBLIC' ELSE pg_get_userbyid(a.grantee)::text END)
                        || CASE WHEN a.is_grantable THEN ':grant-option' ELSE '' END
                        FROM aclexplode(COALESCE(p.proacl,acldefault('f',p.proowner))) a
                        WHERE a.grantee<>p.proowner AND a.privilege_type='EXECUTE' ORDER BY a.grantee),
                    p.proisstrict,p.proparallel::text,p.proleakproof
                FROM pg_proc p JOIN pg_roles r ON r.oid=p.proowner JOIN pg_language l ON l.oid=p.prolang
                WHERE p.oid=to_regprocedure(@signature)
                """, owner);
            command.Parameters.AddWithValue("signature", function.Signature);
            await using (var reader = await command.ExecuteReaderAsync())
            {
                if (!await reader.ReadAsync()) { issues.Add(function.Name + ":missing-signature"); continue; }
                if (reader.GetString(0).Trim() != function.Body.Trim()) issues.Add(function.Name + ":body");
                if (NormalizeReturn(reader.GetString(1)) != NormalizeReturn(function.ReturnType)
                    || reader.GetBoolean(3) != function.ReturnType.StartsWith("table", StringComparison.OrdinalIgnoreCase))
                    issues.Add(function.Name + ":return-type");
                var executionOwner = function.Name == "fn_audit_read_subject_export" ? "learnstack_audit_export" : "learnstack_migration";
                if (reader.GetBoolean(2) != function.Definer || reader.GetString(4) != function.Language
                    || reader.GetString(5) != executionOwner || reader.GetBoolean(6)) issues.Add(function.Name + ":execution-owner");
                if (reader.GetString(7) != function.Volatility || !reader.GetFieldValue<string[]>(8).SequenceEqual(["search_path=pg_catalog"]))
                    issues.Add(function.Name + ":execution-settings");
                if (reader.GetString(9) != function.IdentityArguments || reader.GetInt16(10) != 0) issues.Add(function.Name + ":arguments");
                if (reader.GetBoolean(11) != function.AppCallable) issues.Add(function.Name + ":app-execute");
                if (reader.GetBoolean(12)) issues.Add(function.Name + ":public-execute");
                // The two lock observers read only the calling backend's own pg_locks rows; the closure's users trigger
                // exception and request-guard arrows call them as learnstack_platform (ADR-0107 § 8).
                var permittedGrantees = function.Name is "fn_identity_lock_held" or "fn_identity_contextual_lock_key"
                    or "fn_tenancy_tenant_created_in_xact"
                    ? new[] { "learnstack_app", "learnstack_platform" }
                    : function.Name == "verified_scope" ? new[] { "learnstack_app", "learnstack_audit_export", "learnstack_identity_rebind" }
                    : function.Name is "fn_jobs_verify_subject_export_attempt" or "fn_identity_verify_subject_export_request"
                        or "read_page" ? new[] { "learnstack_audit_export" }
                    : function.AppCallable ? new[] { "learnstack_app" }
                    : function.Name is "fn_identity_provider_event_accept" or "fn_identity_provider_event_claim" or "fn_identity_provider_event_retire"
                    ? new[] { "learnstack_identity_ingress" } : [];
                if (!reader.GetFieldValue<string[]>(13).Order(StringComparer.Ordinal).SequenceEqual(permittedGrantees))
                    issues.Add(function.Name + ":execution-grantees");
                if (reader.GetBoolean(14) != function.Strict || reader.GetString(15) != "u" || reader.GetBoolean(16))
                    issues.Add(function.Name + ":execution-properties");
            }
            var actualCallers = new List<TriggerContract>();
            await using var triggers = new NpgsqlCommand("""
                SELECT t.tgname,n.nspname||'.'||c.relname,t.tgtype::integer,t.tgdeferrable,t.tginitdeferred,t.tgenabled::text
                FROM pg_trigger t JOIN pg_class c ON c.oid=t.tgrelid JOIN pg_namespace n ON n.oid=c.relnamespace
                WHERE t.tgfoid=to_regprocedure(@signature) AND NOT t.tgisinternal ORDER BY t.tgname
                """, owner);
            triggers.Parameters.AddWithValue("signature", function.Signature);
            await using (var reader = await triggers.ExecuteReaderAsync())
                while (await reader.ReadAsync())
                    actualCallers.Add(new(reader.GetString(0), reader.GetString(1), reader.GetInt32(2),
                        reader.GetBoolean(3), reader.GetBoolean(4), reader.GetString(5)));
            if (!actualCallers.SequenceEqual(function.Triggers)) issues.Add(function.Name + ":trigger-callers");
        }
        return issues;
    }

    private static CanonicalFunction[] CompiledFunctions()
    {
        // Read every compiled Up operation in the same order as the EF migrator,
        // including central installers and later body-only replacements.
        using var context = new IdentityDbContext(new DbContextOptionsBuilder<IdentityDbContext>()
            .UseNpgsql("Host=model-only;Database=model-only;Username=model-only").Options,
            StaticTenantContextAccessor.Unresolved, EmptyIdentityScope.Instance);
        var assembly = context.GetService<IMigrationsAssembly>();
        var migrationSql = assembly.Migrations.OrderBy(pair => pair.Key, StringComparer.Ordinal)
            .Select(pair => string.Join("\n", assembly.CreateMigration(pair.Value, context.Database.ProviderName!).UpOperations
                .OfType<SqlOperation>().Select(operation => operation.Sql))).ToArray();
        migrationSql.Should().NotBeEmpty("the actual Identity migration assembly is the function census source");
        using var platform = new PlatformDbContext(new DbContextOptionsBuilder<PlatformDbContext>()
            .UseNpgsql("Host=model-only;Database=model-only;Username=model-only").Options);
        var platformMigrations = platform.GetService<IMigrationsAssembly>();
        // The custody migration introduces this closed provider function set.
        // Every later Platform Up operation participates too: retaining only the
        // initial installer would compare an upgraded database with stale bodies.
        var providerMigrations = platformMigrations.Migrations.OrderBy(pair => pair.Key, StringComparer.Ordinal)
            .SkipWhile(pair => pair.Key != "20261104180000_add_invitation_smtp_custody").ToArray();
        providerMigrations.Should().NotBeEmpty("the exact provider installation boundary must exist in the compiled chain");
        var providerSql = string.Join("\n", providerMigrations.SelectMany(pair =>
            platformMigrations.CreateMigration(pair.Value, platform.Database.ProviderName!).UpOperations
                .OfType<SqlOperation>().Select(operation => operation.Sql)));
        var sql = string.Join("\n", migrationSql) + "\n" + providerSql;
        var identityAndProviderFunctions = EffectiveFunctionDeclarations(sql);
        using var tenancy = new TenancyDbContext(new DbContextOptionsBuilder<TenancyDbContext>()
            .UseNpgsql("Host=model-only;Database=model-only;Username=model-only").Options,
            StaticTenantContextAccessor.Unresolved);
        var tenancyMigrations = tenancy.GetService<IMigrationsAssembly>();
        var tenancySql = string.Join("\n", tenancyMigrations.Migrations.OrderBy(pair => pair.Key, StringComparer.Ordinal)
            .SelectMany(pair => tenancyMigrations.CreateMigration(pair.Value, tenancy.Database.ProviderName!).UpOperations
                .OfType<SqlOperation>().Select(operation => operation.Sql))
            .Where(statement => statement.Contains("fn_tenancy_own_field_consent_scope", StringComparison.Ordinal)
                || statement.Contains("fn_tenancy_capture_tenant_creation", StringComparison.Ordinal)));
        var tenancyFunctions = EffectiveFunctionDeclarations(tenancySql)
            .Where(match => match.Groups["attributes"].Value.Contains("SECURITY DEFINER", StringComparison.OrdinalIgnoreCase))
            .ToArray();
        tenancyFunctions.Select(match => match.Groups["name"].Value).Should().BeEquivalentTo(
            ["fn_tenancy_own_field_consent_scope", "fn_tenancy_capture_tenant_creation", "fn_tenancy_tenant_created_in_xact"]);
        sql += "\n" + tenancySql;
        // The independently bootstrapped entry is installed before EF and owned by the projection role.
        var entry = FunctionDeclaration().Matches(File.ReadAllText(RepositoryPath.AuditExportScript())).Single();
        var functions = identityAndProviderFunctions.Concat(tenancyFunctions).Append(entry).Select(match =>
        {
            var name = match.Groups["name"].Value.ToLowerInvariant();
            var schema = match.Groups["schema"].Value.ToLowerInvariant();
            var parameters = FunctionParameters(match);
            var types = parameters.Select(parameter => parameter[(parameter.IndexOf(' ') + 1)..]).ToArray();
            var attributes = Regex.Replace(match.Groups["attributes"].Value, @"\s+", " ").ToUpperInvariant();
            var triggers = TriggerDeclaration().Matches(sql).Where(trigger => trigger.Groups["function"].Value == name)
                .Select(trigger => new TriggerContract(trigger.Groups["name"].Value, "public." + trigger.Groups["table"].Value,
                    (trigger.Groups["attributes"].Value.Contains("FOR EACH ROW", StringComparison.Ordinal) ? 1 : 0)
                    | (trigger.Groups["timing"].Value == "BEFORE" ? 2 : 0)
                    | (trigger.Groups["events"].Value.Split(" OR ", StringSplitOptions.TrimEntries).Aggregate(0, (mask, command) => mask | (command switch { "INSERT" => 4, "DELETE" => 8, "UPDATE" => 16, "TRUNCATE" => 32, _ => 0 }))),
                    trigger.Groups["attributes"].Value.Contains("DEFERRABLE", StringComparison.Ordinal),
                    trigger.Groups["attributes"].Value.Contains("INITIALLY DEFERRED", StringComparison.Ordinal), "O"))
                .OrderBy(trigger => trigger.Name, StringComparer.Ordinal).ToArray();
            return new CanonicalFunction(name, schema + "." + name + "(" + string.Join(',', types) + ")",
                string.Join(", ", parameters),
                match.Groups["returns"].Value.ToLowerInvariant(), attributes.Contains("SECURITY DEFINER", StringComparison.Ordinal),
                name is "fn_audit_read_subject_export" or "verified_scope" or "membership_allowed"
                    || Regex.IsMatch(sql, @"GRANT\s+EXECUTE\s+ON\s+FUNCTION\s+public\." + Regex.Escape(name)
                    + @"\([^;]*?\)\s+TO\s+learnstack_app\s*;", RegexOptions.IgnoreCase, TimeSpan.FromSeconds(5)),
                match.Groups["body"].Value, match.Value, triggers,
                FunctionLanguage().Match(attributes).Groups[1].Value.ToLowerInvariant(),
                attributes.Contains("IMMUTABLE", StringComparison.Ordinal) ? "i"
                    : attributes.Contains("STABLE", StringComparison.Ordinal) ? "s" : "v",
                attributes.Contains("STRICT", StringComparison.Ordinal));
        }).OrderBy(function => function.Name, StringComparer.Ordinal).ToArray();
        functions.Should().HaveCount(55, "ADR-0111 adds two exact job eligibility projections");
        functions.Count(function => function.Definer).Should().Be(29);
        foreach (var signature in new[]
        {
            "public.fn_identity_invitation_prepare_allowed(uuid,uuid,uuid)", "public.fn_identity_export_publish_allowed(uuid)",
        })
        {
            var check = functions.Single(function => function.Signature == signature);
            (check.ReturnType, check.Definer, check.AppCallable, check.Language, check.Volatility)
                .Should().Be(("boolean", true, true, "plpgsql", "v"));
            check.Triggers.Should().BeEmpty();
        }
        AssertSubjectExportFunctions(functions);
        functions.Single(function => function.Name == "fn_data_request_administrator_standing").Signature
            .Should().Be("public.fn_data_request_administrator_standing(uuid,uuid)");
        functions.Single(function => function.Name == "fn_data_request_administrator_standing").ReturnType
            .Should().Be("table(subject_eligible boolean, other_eligible boolean)");
        functions.Single(function => function.Name == "fn_identity_provider_event_subject_status").Signature
            .Should().Be("public.fn_identity_provider_event_subject_status(uuid)");
        functions.Single(function => function.Name == "fn_identity_user_status").Signature
            .Should().Be("public.fn_identity_user_status(uuid)");
        functions.Single(function => function.Name == "fn_identity_own_data_request_scopes").Signature
            .Should().Be("public.fn_identity_own_data_request_scopes(uuid,uuid,uuid,text,uuid,uuid,integer)");
        functions.Single(function => function.Name == "fn_tenancy_own_field_consent_scope").Signature
            .Should().Be("public.fn_tenancy_own_field_consent_scope(uuid,uuid,uuid,text,uuid,uuid,integer)",
                nameof(MembershipFieldConsentStorageTests.Definer_scope_is_subject_and_host_capped_with_a_closed_bounded_interface));
        functions.SelectMany(function => function.Triggers).Should().HaveCount(42,
            "the Role and Tenant triggers capture insertions and the data-request functions add four mutation guards, three deferred completeness triggers (the chunk pair and the "
            + "completed export's artifact) and three parent-scope triggers; the closure adds no trigger");
        var globalNames = EffectiveFunctionDeclarations(migrationSql[0])
            .Select(match => match.Groups["name"].Value.ToLowerInvariant()).ToHashSet(StringComparer.Ordinal);
        globalNames.Should().NotBeEmpty("the first Identity migration installs its confined global functions");
        foreach (var function in functions)
        {
            var forbidden = function.Name.StartsWith("fn_identity_provider_", StringComparison.Ordinal)
                ? ProviderForbiddenFunctionBody()
                : function.Name.StartsWith("fn_invitation_", StringComparison.Ordinal) ? EntryForbiddenFunctionBody()
                : function.Name is "fn_identity_creation_attempt_admission" or "fn_identity_self_membership_scopes" or "fn_identity_invitation_entry" or "fn_tenancy_own_field_consent_scope"
                    or "fn_identity_own_data_request_scopes" or "fn_data_request_administrator_standing"
                    or "fn_audit_read_subject_export" or "read_page" or "verified_scope"
                ? EntryForbiddenFunctionBody()
                : globalNames.Contains(function.Name) ? ForbiddenFunctionBody() : ContextualForbiddenFunctionBody();
            forbidden.IsMatch(function.Body).Should().BeFalse(
                "the canonical body admits no dynamic SQL, authority setters, or row-returning reader");
        }
        return functions;
    }

    private static void AssertSubjectExportFunctions(CanonicalFunction[] functions)
    {
        // The bootstrap runs with administrative privileges. Independently pin the entire
        // forwarding body so a changed installation script cannot bless its own widening.
        functions.Single(function => function.Name == "fn_audit_read_subject_export").Body.Trim().Should().Be("""
            BEGIN
                IF session_user <> 'learnstack_app' OR current_user <> 'learnstack_audit_export' THEN
                    RAISE EXCEPTION 'Subject export refused.' USING ERRCODE='42501';
                END IF;
                RETURN QUERY SELECT * FROM audit_export_private.read_page(
                    p_job, p_attempt, p_request, p_tenant, p_org, p_nonce, p_ordinal, p_after, p_after_id, p_expires, p_finish, p_mac);
            END
            """);
        // The row policy reads a single active, owner-private sequence. Its only source is this
        // transaction's temporary relation. Pin the complete selector independently of the migration.
        functions.Single(function => function.Name == "verified_scope").Body.Trim().Should().Be("""
            BEGIN
                IF current_user<>'learnstack_audit_export' OR session_user<>'learnstack_app' THEN RETURN; END IF;
                RETURN QUERY SELECT s.tenant,s.person,s.binding,s.authority,s.members FROM pg_temp.ls_audit_export_sequence s
                    WHERE s.active AND s.pid=pg_backend_pid() AND s.xid=pg_current_xact_id_if_assigned();
            END
            """);
        const string Page = "(uuid,uuid,uuid,uuid,uuid,uuid,integer,timestamp with time zone,uuid,bigint,boolean,bytea)";
        const string Envelope = """
            TABLE(row_id uuid, at_time timestamptz, module_name text, operation_name text, result_code text,
                entity_kind text, entity_key text, actor uuid, address text, agent text, old_state jsonb,
                new_state jsonb, delta jsonb, is_sentinel boolean, is_own_membership boolean, over_bound boolean, total_count bigint)
            """;
        foreach (var (signature, result, definer, execute) in new (string, string, bool, bool)[]
        {
            ("public.fn_audit_read_subject_export" + Page, Envelope, true, true),
            ("public.fn_jobs_verify_subject_export_attempt(uuid,uuid,uuid,uuid,uuid,bigint)", "boolean", true, false),
            ("public.fn_identity_verify_subject_export_request(uuid,uuid,uuid)",
                "TABLE(subject uuid, subject_key text, authority_id uuid, membership_ids text[], over_bound boolean)", true, false),
            ("audit_export_private.read_page" + Page, Envelope, false, false),
            // PostgreSQL checks EXECUTE at policy initialization. App still has no USAGE on this schema.
            ("audit_export_private.membership_allowed(uuid,uuid)", "boolean", false, true),
            ("audit_export_private.verified_scope()", "TABLE(tenant uuid, person uuid, binding text, authority uuid, members text[])", false, true),
        })
        {
            var function = functions.Single(candidate => candidate.Signature == signature);
            NormalizeReturn(function.ReturnType).Should().Be(NormalizeReturn(result), signature);
            function.Definer.Should().Be(definer, signature);
            function.AppCallable.Should().Be(execute, signature);
        }
    }

    private static async Task InstallAuthorityAsync(string connectionString)
    {
        await using var owner = (NpgsqlConnection)await PostgresFixture.OpenAsync(connectionString);
        await using var insert = new NpgsqlCommand("INSERT INTO public.identity_authority(id,authority_id,issuer) VALUES(1,@authority,@issuer)", owner);
        insert.Parameters.AddWithValue("authority", GlobalIdentitySchemaFixture.Authority.Value);
        insert.Parameters.AddWithValue("issuer", GlobalIdentitySchemaFixture.Issuer);
        await insert.ExecuteNonQueryAsync();
        await ExecuteAsync(owner, null, """
            INSERT INTO public.identity_creation_capacity(authority_id,minute_window,day_window,allocated_users)
            SELECT authority_id,clock_timestamp(),clock_timestamp(),0 FROM public.identity_authority
            """);
    }

    private static async Task<bool> MissingEvidenceAsync(string connectionString, GlobalIdentitySubject subject)
    {
        await using var app = (NpgsqlConnection)await PostgresFixture.OpenAsync(connectionString);
        await using var transaction = await app.BeginTransactionAsync();
        await AnnounceAsync(app, transaction, subject);
        return await EvidenceAsync(app, transaction, subject, Guid.CreateVersion7(), Guid.CreateVersion7(),
            DateTimeOffset.UtcNow, "identity-bootstrap", "success");
    }

    private static async Task InsertOrphanAsync(string connectionString, GlobalIdentitySubject subject)
    {
        await using var app = (NpgsqlConnection)await PostgresFixture.OpenAsync(connectionString);
        await using var transaction = await app.BeginTransactionAsync();
        await AnnounceAsync(app, transaction, subject);
        await InsertUserAsync(app, transaction, subject, Guid.CreateVersion7(), Guid.CreateVersion7(), DateTimeOffset.UtcNow);
        await transaction.CommitAsync();
    }

    private sealed record CanonicalFunction(string Name, string Signature, string IdentityArguments, string ReturnType,
        bool Definer, bool AppCallable, string Body, string Definition, TriggerContract[] Triggers, string Language, string Volatility, bool Strict);
    private sealed record TriggerContract(string Name, string Table, int Type, bool Deferrable, bool InitiallyDeferred, string Enabled);

    private static string NormalizeReturn(string value) => Regex.Replace(value.ToLowerInvariant().Replace("timestamp with time zone", "timestamptz", StringComparison.Ordinal), @"\s+", "");

    [GeneratedRegex(@"\bCREATE\s+(?<replace>OR\s+REPLACE\s+)?FUNCTION\s+(?<schema>public|audit_export_private)\.(?<name>[a-z0-9_]+)\s*\((?<parameters>[^)]*)\)\s+RETURNS\s+(?<returns>TABLE\s*\([^)]*\)|[a-z]+)\s+(?<attributes>.*?)\bAS\s+(?<delimiter>\$[a-z0-9_]*\$)(?<body>.*?)\k<delimiter>\s*;", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex FunctionDeclaration();
    [GeneratedRegex(@"LANGUAGE\s+(\w+)", RegexOptions.IgnoreCase)]
    private static partial Regex FunctionLanguage();
    [GeneratedRegex(@"CREATE (?<constraint>CONSTRAINT )?TRIGGER (?<name>\w+)\s+(?<timing>BEFORE|AFTER)\s+(?<events>(?:INSERT|UPDATE|DELETE|TRUNCATE)(?:\s+OR\s+(?:INSERT|UPDATE|DELETE|TRUNCATE))*) ON public\.(?<table>\w+)(?<attributes>.*?)EXECUTE FUNCTION public\.(?<function>\w+)\(\);", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex TriggerDeclaration();
    [GeneratedRegex(@"\bEXECUTE\b|\bset_config\s*\(|\bRETURN\s+QUERY\b|\bSELECT\s+(?!1\b)", RegexOptions.IgnoreCase)]
    private static partial Regex ForbiddenFunctionBody();
    [GeneratedRegex(@"\bEXECUTE\b|\bset_config\s*\(", RegexOptions.IgnoreCase)]
    private static partial Regex ProviderForbiddenFunctionBody();
    [GeneratedRegex(@"\bEXECUTE\b|\bset_config\s*\(|\bRETURN\s+QUERY\b|\bpg_(?:try_)?advisory_(?:xact_)?lock(?:_shared)?\s*\(", RegexOptions.IgnoreCase)]
    private static partial Regex ContextualForbiddenFunctionBody();
    [GeneratedRegex(@"\bEXECUTE\b|\bset_config\s*\(|\bpg_(?:try_)?advisory_(?:xact_)?lock(?:_shared)?\s*\(", RegexOptions.IgnoreCase)]
    private static partial Regex EntryForbiddenFunctionBody();
}
