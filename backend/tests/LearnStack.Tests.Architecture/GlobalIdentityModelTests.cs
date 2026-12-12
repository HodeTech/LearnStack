using FluentAssertions;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using LearnStack.Infrastructure.DataProtection;
using LearnStack.Modules.Identity.Domain;
using LearnStack.Modules.Identity.Infrastructure.Persistence;
using LearnStack.SharedKernel.DataProtection;
using LearnStack.SharedKernel.Persistence;
using Microsoft.EntityFrameworkCore;
using LearnStack.SharedKernel.Tenancy;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Xunit;

namespace LearnStack.Tests.Architecture;

public sealed class GlobalIdentityModelTests
{
    [Fact]
    public void Historical_Identity_migrations_retain_their_ordered_SQL_operations()
    {
        // These already-applied migrations call shared DDL/manifest helpers.
        // Pin their emitted SQL independently of the latest database census.
        string[] historical = ["20261025201338_create_identity_schema", "20261025232309_add_contextual_identity",
            "20261026035353_correct_identity_parent_mirror_sqlstate", "20261026043921_correct_identity_admission_parent_sqlstate"];
        var actual = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var type in typeof(IdentityDbContext).Assembly.GetTypes())
        {
            var id = type.GetCustomAttribute<MigrationAttribute>()?.Id;
            if (id is null || !historical.Contains(id, StringComparer.Ordinal)) continue;
            var migration = (Migration)Activator.CreateInstance(type)!;
            migration.ActiveProvider = "Npgsql.EntityFrameworkCore.PostgreSQL";
            actual.Add(id + "/up", SqlDigest(migration.UpOperations));
            actual.Add(id + "/down", SqlDigest(migration.DownOperations));
        }
        actual.Should().BeEquivalentTo(new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["20261025201338_create_identity_schema/up"] = "10934bfcd4e627f53453db73923089ef0091e7bb79ad3903148ad6dc8b77f2f9",
            ["20261025201338_create_identity_schema/down"] = "e73bf7c924bd93ff7c5a4b7b280b8662d1c8c92a68322fd08e000bee9b2ea553",
            ["20261025232309_add_contextual_identity/up"] = "b2e35b7a50a6bb282a7fe5ea898b075d6b6a1e104a422ac703bbd35b805fc4ea",
            ["20261025232309_add_contextual_identity/down"] = "3dcf51c56981f939d7e43ab39dca922ccc51bd51ce6a608f79327b5beac20a77",
            ["20261026035353_correct_identity_parent_mirror_sqlstate/up"] = "6d91942839a75e2570f7cc070fe253c8818477525c2af9f86ca51328fd68a39c",
            ["20261026035353_correct_identity_parent_mirror_sqlstate/down"] = "6e349e7ba68d3afd76d663d7f7cf4e5fa5a2beea23cf68eb73543a02c050e1d5",
            ["20261026043921_correct_identity_admission_parent_sqlstate/up"] = "60fbd523095628a9e2d10fb7385c711f25fb3a7ffb16c1761d93e69fecca8625",
            ["20261026043921_correct_identity_admission_parent_sqlstate/down"] = "9ab54f76e69a5638a7295a6cab63c3801c019aaa76cca1e51b29dcd38822edcb",
        });
    }

    private static string SqlDigest(IReadOnlyList<MigrationOperation> operations)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Span<byte> length = stackalloc byte[4];
        foreach (var sql in operations.OfType<SqlOperation>())
        {
            var bytes = Encoding.UTF8.GetBytes(sql.Sql);
            System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(length, bytes.Length);
            hash.AppendData(length);
            hash.AppendData(bytes);
        }
        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    [Fact]
    public void Generated_snapshot_matches_the_current_Identity_model()
    {
        using var context = Modules.ModelOnly<IdentityDbContext>();
        context.Database.HasPendingModelChanges().Should().BeFalse();
    }

    [Fact]
    public void User_Aggregate_Has_No_TenantScoped_Columns()
    {
        using var context = Modules.ModelOnly<IdentityDbContext>();
        context.Model.GetEntityTypes().Select(entity => entity.GetTableName())
            .Should().BeEquivalentTo(["users", "identity_authority", "memberships", "membership_profiles",
                "membership_role_assignments", "roles", "role_permission_grants", "invitations", "identity_provider_event_targets",
                "federation_connections", "data_subject_requests", "data_export_artifacts", "data_export_tickets"]);
        var user = context.Model.FindEntityType(typeof(User))!;
        UnexpectedUserMappings(user).Should().BeEmpty();
        user.GetProperties().Should().HaveCount(14);

        // A correctly classified shadow column can still violate global ownership.
        using var changed = new IdentityDbContext(new DbContextOptionsBuilder<IdentityDbContext>()
            .UseNpgsql("Host=model-only;Database=model-only;Username=model-only")
            .ReplaceService<IModelCustomizer, TenantProfileCustomizer>().Options,
            StaticTenantContextAccessor.Unresolved, EmptyIdentityScope.Instance);
        var dirty = changed.GetService<IDesignTimeModel>().Model;
        PersonalDataModelCensus.Inspect(dirty).Should().BeEmpty();
        UnexpectedUserMappings(dirty.FindEntityType(typeof(User))!).Should().Equal("TenantDisplayName:tenant_display_name");

        // EF requires a CLR member for a complex property. Use a real mapped
        // control whose only direct scalar is the allowed Id column.
        var profile = dirty.FindEntityType(typeof(ProfileControl))!;
        profile.GetProperties().Should().ContainSingle();
        UnexpectedUserMappings(profile).Should().Equal("complex:TenantProfile");

        typeof(ITenantOwned).IsAssignableFrom(typeof(User)).Should().BeFalse();
        typeof(User).GetCustomAttributes(typeof(TenantOwnedAttribute), false).Should().BeEmpty();
        user.GetDeclaredQueryFilters().Should().ContainSingle();
        context.Model.FindEntityType(typeof(IdentityAuthority))!.GetDeclaredQueryFilters().Should().BeEmpty();
        Modules.Mapped.Count(module => module.Domain == typeof(User).Assembly).Should().Be(1);
        Modules.Scoped.Should().Contain(module => module.Domain == typeof(User).Assembly,
            "Identity's contextual roots and contained children require the same tenant/org sweep");
    }

    private static IEnumerable<string> UnexpectedUserMappings(IReadOnlyEntityType user)
    {
        foreach (var property in user.GetProperties())
        {
            var mapping = property.Name + ":" + property.GetColumnName();
            if (mapping is not ("Id:id" or "AuthorityId:authority_id" or "CreatedAt:created_at" or "CreatedBy:created_by"
                or "CreationAuditId:creation_audit_id" or "CreationAuditTimestamp:creation_audit_timestamp"
                or "DeletedAt:deleted_at" or "DeletedBy:deleted_by" or "ProviderSubject:provider_subject"
                or "Status:status" or "SubjectKey:subject_key" or "UpdatedAt:updated_at" or "UpdatedBy:updated_by"
                or "Version:row_version"))
                yield return mapping;
        }

        // EF enumerates complex properties separately, even for leaves stored in users.
        foreach (var complex in user.GetComplexProperties())
            yield return "complex:" + complex.Name;
    }

    private sealed class ProfileControl
    {
        public Guid Id { get; set; }
        public TenantProfile TenantProfile { get; set; } = new();
    }

    private sealed class TenantProfile
    {
        public string DisplayName { get; set; } = string.Empty;
    }

    public sealed class TenantProfileCustomizer(ModelCustomizerDependencies dependencies) : ModelCustomizer(dependencies)
    {
        public override void Customize(ModelBuilder modelBuilder, DbContext context)
        {
            base.Customize(modelBuilder, context);
            modelBuilder.Entity<User>().Property<string>("TenantDisplayName").HasColumnName("tenant_display_name")
                .HasPersonalData(PersonalDataCategory.Identity, "A tenant-authored name belongs on the membership profile.");
            var control = modelBuilder.Entity<ProfileControl>();
            control.HasKey(value => value.Id);
            control.Property(value => value.Id).HasColumnName("id")
                .HasPersonalData(PersonalDataCategory.Identity, "The global user identifier.");
            var profile = control.ComplexProperty(value => value.TenantProfile).IsRequired();
            profile.Property(value => value.DisplayName).HasColumnName("tenant_profile_name")
                .HasAnnotation(PersonalDataClassificationExtensions.CategoryAnnotation, PersonalDataCategory.Identity)
                .HasAnnotation(PersonalDataClassificationExtensions.PurposeAnnotation, "A tenant-authored profile is scoped.");
        }
    }

    [Fact]
    public void User_binding_has_permanent_unique_key_creation_pair_and_sensitive_raw_subject()
    {
        using var context = Modules.ModelOnly<IdentityDbContext>();
        var user = context.Model.FindEntityType(typeof(User))!;
        var binding = user.GetIndexes().Single(index => index.GetDatabaseName() == "ux_users_authority_id_subject_key");
        binding.IsUnique.Should().BeTrue();
        binding.GetFilter().Should().BeNull();
        binding.Properties.Select(property => property.Name).Should().Equal("AuthorityId", "SubjectKey");
        user.FindProperty(nameof(User.CreationAuditId)).Should().NotBeNull();
        user.FindProperty(nameof(User.CreationAuditTimestamp)).Should().NotBeNull();
        user.GetForeignKeys().Should().ContainSingle(key => key.PrincipalEntityType.ClrType == typeof(IdentityAuthority));
        typeof(User).GetProperty(nameof(User.ProviderSubject))!
            .GetCustomAttributes(typeof(PiiSensitiveAttribute), true).Should().ContainSingle();
        foreach (var name in new[] { nameof(User.UpdatedAt), nameof(User.UpdatedBy), nameof(User.DeletedAt), nameof(User.DeletedBy) })
            user.FindProperty(name)!.GetBeforeSaveBehavior().Should().Be(PropertySaveBehavior.Ignore,
                "the creation-only INSERT grant excludes these four NULL columns");
    }
}
