using System.Text.Json;
using LearnStack.Infrastructure.Messaging;
using LearnStack.SharedKernel.Audit;
using LearnStack.SharedKernel.DataProtection;
using LearnStack.SharedKernel.Errors;
using LearnStack.SharedKernel.Identifiers;
using LearnStack.SharedKernel.Persistence;
using LearnStack.SharedKernel.Tenancy;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using NpgsqlTypes;

namespace LearnStack.Modules.Audit.Infrastructure.DataRequests;

/// <summary>
/// Audit reads subject data on the announced transaction. Only a self export uses the job-bound projection
/// of <see href="../../../../../docs/decisions/0109-subject-data-request-scope-and-recovery.md">ADR-0109</see>.
/// An administrator gets exactly the request's organization (including null) under ordinary RLS.
/// Retained counts keep the original group and frozen Membership predicates of ADR-0107 § 6.
/// </summary>
/// <remarks>
/// <para>
/// <b>Index-served statements.</b> Each ordinary selection is a union of branches, each one equality on an indexed column
/// set: the actor on <c>ix_audit_log_actor_user_id_timestamp</c> and the subject's User or Membership entity on
/// <c>ix_audit_log_tenant_id_entity_type_entity_id_timestamp</c>. A row two branches select is counted and exported
/// once (the union is on the primary key). The selection, its count and the actor and entity counts are therefore
/// exact and bounded by the subject's own rows, not by the tenant's.
/// </para>
/// <para>
/// <b>The metadata count is "at least".</b> A Membership in the authorization evidence is the acting principal's own
/// (the audit composer refuses authorization attribution whose actor is not the row's actor), so that reference is
/// read exactly inside the actor branch. The causal-actor and affected-user references cannot be index-served under
/// the row policy: PostgreSQL applies a non-leakproof qual, and every JSON operator is one, only after the policy,
/// so no expression index can carry the subject's value. They are read in the newest
/// <see cref="MetadataScanWindow"/> rows carrying such a key in each branch of the reach;
/// <c>audit_metadata_reference</c> is exact while each branch holds at most that many such rows and a lower bound
/// beyond it, never more than the truth. Exact counting at any size needs the references as plain columns, a change
/// to the audit table's shape that needs its own decision.
/// </para>
/// <para>
/// <b>The window is the reach's, not the tenant's.</b> The reach has two branches, the group's organization
/// (<c>organization_id = @organization</c>) and the tenant-level rows (<c>organization_id IS NULL</c>, left out of
/// an administrator's organization request). Each is its own newest-first seek on its own partial index
/// (<c>ix_audit_log_tenant_id_organization_id_person_reference</c>,
/// <c>ix_audit_log_tenant_id_tenant_level_person_reference</c>), cut at the window, so a row of another
/// organization is never read only to be dropped by the row policy (a small organization in a tenant whose other
/// organizations hold millions of keyed rows reads only its own), no sort runs over a window, and one statement
/// reads at most two windows. The two branches name exactly what the policy shows the job's transaction, which
/// never holds the tenant-wide scope.
/// </para>
/// <para>
/// The statements run under <see cref="StatementBudget"/>; a statement that cannot finish inside it rolls the job's
/// transaction back and the runtime retries the export.
/// </para>
/// <para>
/// <b>What a record holds.</b> The envelope (time, module, operation, outcome, entity type) and who acted, as
/// <c>self</c>, <c>system</c> or <c>third_party</c>; the address and user agent only of a row the subject acted in;
/// the payload columns only for a row about the subject's own Membership (and so its profile) or a consent the
/// subject recorded, rewritten by <see cref="AuditPayloadProjection"/>. Metadata, correlation, reason and every
/// identifier stay out. A sentinel row discloses only the five envelope fields.
/// </para>
/// <para>
/// <b>Bounds.</b> Newest first, keyset-paged on <c>(timestamp, id)</c>, under the section's 8 MiB cap: a cap hit is
/// declared with the records included and the records in total.
/// </para>
/// </remarks>
public sealed partial class AuditUserDataParticipant(IUnitOfWork unit, ITenantContext tenant,
    IDataRequestExportWitness? witness = null) : IUserDataParticipant
{
    public const string ParticipantKey = "audit";
    public const string Collection = "entries";

    /// <summary>The final record reports whether the selected reach was exhausted within the cap.</summary>
    public const string ScopeCollection = "audit_scope";

    public const string ReachTenantSubjectWhole = "tenant_subject_whole";
    public const string ReachOrganizationOnly = "organization_only";
    public const string ReachTenantLevelOnly = "tenant_level_only";

    private const int MembershipLimit = 4_096;
    private const int ScopeReserveBytes = 256;

    /// <summary>
    /// The wall-clock budget of one audit statement. Larger than the 5-second default of the other participants'
    /// reads, because the audit table is the one that grows without bound until Phase 11's retention, and still
    /// bounded, so a degraded database fails the attempt for the runtime's retry rather than holding the job's
    /// transaction. At 1.9 million rows of one tenant the selection statements measured about 2 ms each; at 2.3 million
    /// the metadata count measured about 1 ms for an organization without keyed rows of its own and 1.2 to 1.6 s for
    /// one whose branch fills a window (the Audit module's performance budget records the measurements).
    /// </summary>
    public static readonly TimeSpan StatementBudget = TimeSpan.FromSeconds(15);

    /// <summary>
    /// How many of the newest rows carrying a causal-actor or affected-user key the metadata count examines in each
    /// branch visible to the ordinary retained-count transaction (the group's organization and/or tenant-level
    /// rows). ADR-0109 grants whole-tenant self export only to the witnessed export reader. That grant never
    /// authorizes a metadata scan of another organization. These references cannot be index-served
    /// under the row policy (the JSON operators are not leakproof, so PostgreSQL evaluates them only after the
    /// policy), so the read is bounded by rows, which the index seeks per branch, and <c>audit_metadata_reference</c>
    /// is exact up to this many such rows per branch and a lower bound beyond it.
    /// </summary>
    public const int MetadataScanWindow = 500_000;

    private const int Page = 200;

    // The reach every branch repeats: the tenant, and for an administrator's request the group's organization.
    private const string Reach = """
        tenant_id = @tenant AND (NOT @scoped OR organization_id IS NOT DISTINCT FROM @organization)
        """;

    private const string ActorBranch = "SELECT id, \"timestamp\" FROM public.audit_log WHERE " + Reach
        + " AND actor_user_id = @subject";

    private const string UserBranch = "SELECT id, \"timestamp\" FROM public.audit_log WHERE " + Reach
        + " AND entity_type = 'User' AND entity_id = @subject_text";

    private const string MembershipBranch = "SELECT id, \"timestamp\" FROM public.audit_log WHERE " + Reach
        + " AND entity_type = 'Membership' AND entity_id = ANY(@memberships)";

    // The subject as actor or entity: the union of three index-served branches, a row in two of them once.
    private const string CountSql = "SELECT count(*) FROM (" + ActorBranch + " UNION " + UserBranch + " UNION "
        + MembershipBranch + ") AS selected";

    // Keyset page, newest first: each branch reads at most one page below the cursor in its own index order, and the
    // union's newest page is the page of the whole selection.
    private const string Below = " AND \"timestamp\" <= @after_timestamp AND (\"timestamp\", id) < (@after_timestamp, @after_id)"
        + " ORDER BY \"timestamp\" DESC, id DESC LIMIT @page";

    private const string PageSql = "WITH page AS ((" + ActorBranch + Below + ") UNION (" + UserBranch + Below + ") UNION ("
        + MembershipBranch + Below + """
        ))
        SELECT a.id, a."timestamp", a.module, a.operation, a.outcome, a.entity_type, a.entity_id, a.actor_user_id,
               CASE WHEN a.actor_user_id = @subject THEN host(a.ip_address) END,
               CASE WHEN a.actor_user_id = @subject THEN a.user_agent END,
               CASE WHEN disclosure.payload THEN a.before_state END,
               CASE WHEN disclosure.payload THEN a.after_state END,
               CASE WHEN disclosure.payload THEN a.changes END
        FROM page AS p
        JOIN public.audit_log AS a ON a.id = p.id AND a."timestamp" = p."timestamp"
        CROSS JOIN LATERAL (SELECT (a.entity_type = 'Membership' AND lower(a.entity_id) = ANY(@memberships))
            OR (a.entity_type = 'MembershipFieldConsent' AND a.actor_user_id = @subject) AS payload) AS disclosure
        ORDER BY a."timestamp" DESC, a.id DESC
        LIMIT @page
        """;

    // The actor rows, and the entity rows (the User and Membership branches are disjoint by entity type).
    private const string RetainedSql = "SELECT (SELECT count(*) FROM (" + ActorBranch + ") AS actor), (SELECT count(*) FROM ("
        + UserBranch + ") AS self) + (SELECT count(*) FROM (" + MembershipBranch + ") AS membership)";

    // The partial indexes' key predicate, repeated literally by both window branches so the planner can prove each
    // index applies (20261122074947_index_audit_log_data_request_selection).
    private const string PersonReferenceKeys = """
        (metadata ? 'causal_actor_user_id' OR (metadata -> 'authorization') ? 'causal_actor_user_id'
                OR (metadata -> 'provider_event') ? 'affected_user_id')
        """;

    // The subject named as causal actor (top level or in the authorization evidence) or as a provider event's
    // affected user, tested on a window's rows after the window is cut.
    private const string SubjectReference = """
        metadata ->> 'causal_actor_user_id' = @subject_text
               OR metadata #>> '{authorization,causal_actor_user_id}' = @subject_text
               OR metadata #>> '{provider_event,affected_user_id}' = @subject_text
        """;

    // A metadata person reference: a frozen Membership in the authorization evidence, read inside the actor branch
    // (exact), or a SubjectReference, read in the newest MetadataScanWindow keyed rows of each branch of the reach (a
    // lower bound past the window). Each branch is its own ordered, limited seek on its partial index, so neither the
    // other branch nor another organization's keyed rows are read, and no sort runs over the window: the group's
    // organization (a null @organization, the tenant-wide group, matches no row), and the tenant-level rows, which an
    // administrator's request reads only for the tenant-wide group.
    private const string MetadataSql = "SELECT count(*) FROM (" + ActorBranch + """
         AND COALESCE(metadata -> 'authorization' -> 'memberships', '[]'::jsonb) ?| @memberships
        UNION
        SELECT id, "timestamp" FROM (
            SELECT id, "timestamp", metadata FROM public.audit_log
            WHERE tenant_id = @tenant AND organization_id = @organization
              AND
        """ + " " + PersonReferenceKeys + """

            ORDER BY "timestamp" DESC
            LIMIT @window
        ) AS organization_window
        WHERE
        """ + " " + SubjectReference + """

        UNION
        SELECT id, "timestamp" FROM (
            SELECT id, "timestamp", metadata FROM public.audit_log
            WHERE tenant_id = @tenant AND organization_id IS NULL AND (NOT @scoped OR @organization IS NULL)
              AND
        """ + " " + PersonReferenceKeys + """

            ORDER BY "timestamp" DESC
            LIMIT @window
        ) AS tenant_level_window
        WHERE
        """ + " " + SubjectReference + """

        ) AS referenced
        """;

    private static readonly DateTime FirstPageTimestamp = new(9999, 12, 31, 0, 0, 0, DateTimeKind.Utc);
    private static readonly Guid FirstPageId = Guid.Parse("ffffffff-ffff-ffff-ffff-ffffffffffff");

    public string Key => ParticipantKey;

    public long? ExportSectionCapBytes => DataRequestLimits.AuditSectionBytes;

    public async Task ExportAsync(UserDataSubject subject, IUserDataExportWriter writer, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(subject);
        ArgumentNullException.ThrowIfNull(writer);
        RequireGroup(subject);
        try
        {
            if (subject.Kind != DataRequestKind.Export || subject.Origin is not (DataRequestOrigin.Self or DataRequestOrigin.Administrator))
            {
                throw new InvalidOperationException("Only a personal or administrator export can read the audit section.");
            }

            var cap = writer.ReserveSectionTail(ScopeReserveBytes);
            var selection = new Selection(subject);
            var total = subject.Origin == DataRequestOrigin.Self
                ? await ExportSelfAsync(subject, writer, selection, cancellationToken).ConfigureAwait(false)
                : await ExportGroupAsync(subject, writer, selection, cancellationToken).ConfigureAwait(false);
            if (selection.Stop == UserDataExportAppend.BundleCeilingReached)
            {
                return;
            }

            if (selection.Stop == UserDataExportAppend.SectionCapReached)
            {
                writer.DeclareTruncated(Collection, selection.Included, total
                    ?? throw new InvalidOperationException("A capped audit selection requires a total."));
            }

            writer.ReserveSectionTail(0);
            var scope = await UserDataExportRecord.AppendAsync(writer, ScopeCollection, json =>
            {
                json.WriteStartObject();
                json.WriteString("reach", ReachOf(subject));
                json.WriteBoolean("complete", !selection.OverBound && selection.Stop == UserDataExportAppend.Appended);
                if (selection.OverBound || selection.Stop == UserDataExportAppend.SectionCapReached)
                {
                    json.WriteStartObject("truncated");
                    json.WriteString("reason", selection.OverBound ? "membership_limit" : "section_bytes");
                    json.WriteNumber("limit", selection.OverBound ? MembershipLimit : cap);
                    json.WriteEndObject();
                }

                json.WriteEndObject();
            }, cancellationToken).ConfigureAwait(false);
            if (scope == UserDataExportAppend.SectionCapReached)
            {
                throw new InvalidOperationException("The Audit scope exceeds its reserved space.");
            }
        }
        catch
        {
            unit.MarkRollbackOnly();
            throw;
        }
    }

    public async Task<IReadOnlyCollection<RetainedReferenceCount>> DescribeRetainedAsync(UserDataSubject subject,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(subject);
        RequireGroup(subject);
        long actor;
        long entity;
        await using (var references = Command(RetainedSql, subject))
        {
            (actor, entity) = await ExecuteAsync(async token =>
            {
                await using var row = await references.ExecuteReaderAsync(token).ConfigureAwait(false);
                return await row.ReadAsync(token).ConfigureAwait(false) ? (row.GetInt64(0), row.GetInt64(1)) : (0L, 0L);
            }, cancellationToken).ConfigureAwait(false);
        }

        long metadata;
        await using (var command = Command(MetadataSql, subject))
        {
            command.Parameters.AddWithValue("window", MetadataScanWindow);
            metadata = (long)(await ExecuteAsync(token => command.ExecuteScalarAsync(token), cancellationToken).ConfigureAwait(false))!;
        }

        return
        [
            new(RetainedReferenceKind.AuditActorReference, actor),
            new(RetainedReferenceKind.AuditEntityReference, entity),
            new(RetainedReferenceKind.AuditMetadataReference, metadata),
        ];
    }

    /// <summary>Completeness is relative to this declared reach (ADR-0109).</summary>
    /// <summary>Reach reported by the export section. Retained counts use the ordinary group connection.</summary>
    public static string ReachOf(UserDataSubject subject)
    {
        ArgumentNullException.ThrowIfNull(subject);
        return subject.Origin == DataRequestOrigin.Self
            ? ReachTenantSubjectWhole
            : subject.Group.IsTenantWide ? ReachTenantLevelOnly : ReachOrganizationOnly;
    }

    /// <summary>Only personal Membership and consent rows may carry payloads.</summary>
    public static bool DisclosesPayload(AuditRow row, UserDataSubject subject) =>
        !row.IsSentinel && row.EntityType switch
        {
            "Membership" => row.EntityId is { } id && Guid.TryParseExact(id, "D", out var membership)
                && (subject.MembershipIds.Contains(membership) || subject.Origin == DataRequestOrigin.Self && row.IsOwnMembership),
            "MembershipFieldConsent" => row.Actor == subject.SubjectUserId.Value,
            _ => false,
        };

    /// <summary>The closed actor vocabulary of an exported row.</summary>
    public static string? ActorOf(AuditRow row, UserDataSubject subject) => row.Actor switch
    {
        null => null,
        { } actor when actor == subject.SubjectUserId.Value => AuditPayloadProjection.Self,
        { } actor when actor == UserId.SystemActor.Value => "system",
        _ => AuditPayloadProjection.ThirdParty,
    };

    public static void WriteRecord(Utf8JsonWriter json, AuditRow row, UserDataSubject subject, IReadOnlySet<Guid> own)
    {
        json.WriteStartObject();
        json.WriteString("at", new DateTimeOffset(row.Timestamp, TimeSpan.Zero));
        json.WriteString("module", row.Module);
        json.WriteString("operation", row.Operation);
        json.WriteString("outcome", row.Outcome);
        WriteText(json, "entity_type", row.EntityType);
        if (row.IsSentinel)
        {
            json.WriteEndObject();
            return;
        }

        var actor = ActorOf(row, subject);
        WriteText(json, "actor", actor);

        // The address and agent are the actor's: disclosed only when the actor is the subject.
        if (actor == AuditPayloadProjection.Self)
        {
            WriteText(json, "ip_address", row.IpAddress);
            WriteText(json, "user_agent", row.UserAgent);
        }

        if (DisclosesPayload(row, subject))
        {
            // The verified census stays in PostgreSQL. Extend the frozen aliases for this entity alone.
            if (row.EntityType == "Membership" && row.IsOwnMembership && subject.Origin == DataRequestOrigin.Self)
            {
                var membership = Guid.ParseExact(row.EntityId!, "D");
                if (!own.Contains(membership))
                {
                    own = new HashSet<Guid>(own) { membership };
                }
            }

            json.WriteStartObject("payload");
            json.WritePropertyName("before");
            AuditPayloadProjection.Write(json, row.BeforeState, own);
            json.WritePropertyName("after");
            AuditPayloadProjection.Write(json, row.AfterState, own);
            json.WritePropertyName("changes");
            AuditPayloadProjection.Write(json, row.Changes, own);
            json.WriteEndObject();
        }

        json.WriteEndObject();
    }

    public static IReadOnlySet<Guid> Own(UserDataSubject subject) =>
        new HashSet<Guid>(subject.MembershipIds) { subject.SubjectUserId.Value };

    private NpgsqlCommand Command(string sql, UserDataSubject subject)
    {
        var command = new NpgsqlCommand(sql, (NpgsqlConnection)unit.Connection, (NpgsqlTransaction)unit.Transaction!)
        {
            CommandTimeout = (int)StatementBudget.TotalSeconds,
        };
        command.Parameters.AddWithValue("tenant", tenant.TenantId.Value);
        command.Parameters.AddWithValue("scoped", subject.Origin != DataRequestOrigin.Self);
        command.Parameters.AddWithValue("organization", NpgsqlDbType.Uuid, (object?)subject.Group.OrganizationId?.Value ?? DBNull.Value);
        command.Parameters.AddWithValue("subject", subject.SubjectUserId.Value);
        command.Parameters.AddWithValue("subject_text", subject.SubjectUserId.Value.ToString("D"));
        command.Parameters.Add(new NpgsqlParameter("memberships", NpgsqlDbType.Array | NpgsqlDbType.Text)
        {
            Value = subject.MembershipIds.Select(membership => membership.ToString("D")).ToArray(),
        });
        return command;
    }

    private async Task<T> ExecuteAsync<T>(Func<CancellationToken, Task<T>> statement, CancellationToken cancellationToken)
    {
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        budget.CancelAfter(StatementBudget);
        try
        {
            return await statement(budget.Token).ConfigureAwait(false);
        }
        catch (Exception failure) when (OperatorRecoveryFaults.IsTransientDatabaseFault(failure, cancellationToken))
        {
            unit.MarkRollbackOnly();
            throw new InfrastructureException("Audit export read unavailable.");
        }
        catch (NpgsqlException)
        {
            // An explicit database refusal (including an invalid witness) is not a transient outage.
            unit.MarkRollbackOnly();
            throw new InvalidOperationException("Audit export read unavailable.");
        }
    }

    /// <summary>The shared group check, and the statements' own precondition: the announced transaction they run on.</summary>
    private void RequireGroup(UserDataSubject subject)
    {
        UserDataParticipantGuard.RequireGroup(subject, tenant);
        if (!unit.HasActiveTransaction || unit.IsRollbackOnly
            || unit.GetTenantContextAnnouncement(unit.Transaction) is not { } announcement
            || announcement.TenantId != tenant.TenantId || announcement.OrganizationId != tenant.OrganizationId)
        {
            throw new InvalidOperationException("A participant reads only the announced group of its request.");
        }
    }

    private static string? Text(NpgsqlDataReader reader, int ordinal) => reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);

    private static void WriteText(Utf8JsonWriter json, string name, string? value)
    {
        if (value is null)
        {
            json.WriteNull(name);
        }
        else
        {
            json.WriteString(name, value);
        }
    }

    /// <summary>One selected row, read and dropped page by page.</summary>
    public sealed record AuditRow(AuditEntryId Id, DateTime Timestamp, string Module, string Operation, string Outcome, string? EntityType,
        string? EntityId, Guid? Actor, string? IpAddress, string? UserAgent, string? BeforeState, string? AfterState, string? Changes,
        bool IsSentinel = false, bool IsOwnMembership = false)
    {
        public override string ToString() => nameof(AuditRow);
    }
}

/// <summary>Registers the Audit module's participant from its own boundary (ADR-0107 § 1).</summary>
public static class AuditDataRequestRegistration
{
    public static IServiceCollection AddAuditUserDataParticipant(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IUserDataParticipant, AuditUserDataParticipant>());
        return services;
    }
}
