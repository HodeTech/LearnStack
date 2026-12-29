using LearnStack.SharedKernel.Audit;
using LearnStack.SharedKernel.Identifiers;
using LearnStack.SharedKernel.Permissions;

namespace LearnStack.Infrastructure.Audit;

/// <summary>
/// The scoped buffer the audit write path composes its rows from, and the port a handler
/// designates its row's subject through.
/// </summary>
/// <remarks>
/// <para>
/// <b>Scoped, and the lifetime is the execution rather than the transaction.</b> That is
/// what makes <see cref="State"/> a value someone <em>sets</em> and never one this type
/// infers: a rollback leaves every field here intact, so a buffer that guessed its own
/// state from what it held would report durability for rows the database discarded
/// (<see href="../../../docs/decisions/0033-audit-durability-model.md">ADR-0033
/// Amendment 2 § 2</see>).
/// </para>
/// <para>
/// <b>Not thread-safe, deliberately.</b> One DI scope is one execution and one logical
/// thread of execution; a lock here would buy nothing and would suggest a concurrency
/// this object is not designed for. Two requests get two instances. Nested requests share
/// this one and run one inside the other, which is what makes a stack of frames a correct
/// model of them. The common audit coordinator also uses this stack to determine which
/// invocation owns reconciliation; no async-flow state is shared across captures.
/// </para>
/// <para>
/// It lives in <c>LearnStack.Infrastructure.Audit</c> rather than in the Audit module,
/// because the interceptor that fills it is attached to <b>every</b> module's
/// <c>DbContext</c> and this assembly references <c>LearnStack.SharedKernel</c> and
/// nothing else
/// (<see href="../../../docs/decisions/0044-audit-write-path.md">ADR-0044 § 11</see>).
/// </para>
/// </remarks>
public sealed class AuditStateCapture : IAuditStateCapture, IAuditSubject
{
    /// <summary>The frame anything declared or captured with no frame open belongs to.</summary>
    private const int RequestFrame = 0;

    private readonly List<CapturedEntityChange> _changes = [];

    /// <summary>The frame each entry of <see cref="_changes"/> was captured in, by index.</summary>
    private readonly List<int> _changeFrames = [];

    private readonly List<AuditIntent> _intents = [];

    /// <summary>The frame each entry of <see cref="_intents"/> was declared in, by index.</summary>
    /// <remarks>
    /// By position and not by <see cref="AuditIntent.Id"/>: the bookkeeping must not rest on
    /// an id being unique within a request, which is a property of whichever
    /// <c>IGuidFactory</c> is registered rather than of this buffer.
    /// </remarks>
    private readonly List<int> _intentFrames = [];

    /// <summary>The open frames, innermost last.</summary>
    private readonly List<int> _openFrames = [];
    private readonly Dictionary<int, OperationInvocation> _authorizationFrames = [];

    private int _framesOpened;

    /// <inheritdoc />
    public IReadOnlyList<CapturedEntityChange> Changes => _changes;

    /// <inheritdoc />
    public IReadOnlyList<AuditIntent> Intents => _intents;

    /// <inheritdoc />
    public AuditIntentState State { get; private set; } = AuditIntentState.None;

    /// <inheritdoc />
    public bool HasOpenFrame => _openFrames.Count != 0;

    /// <summary>
    /// What faulted the <c>COMMIT</c>, when <see cref="State"/> is
    /// <see cref="AuditIntentState.Indeterminate"/>.
    /// </summary>
    /// <remarks>
    /// Kept so the reconcile step can log the cause beside the row it writes. Not on the
    /// interface: nothing in the write path branches on it, and a port that exposed it
    /// would invite one to.
    /// </remarks>
    public Exception? IndeterminateCause { get; private set; }

    private int CurrentFrame => _openFrames.Count == 0 ? RequestFrame : _openFrames[^1];

    /// <inheritdoc />
    public void Add(CapturedEntityChange change)
    {
        ArgumentNullException.ThrowIfNull(change);

        var identity = _intents.SingleOrDefault(intent => intent.GlobalIdentity is not null)?.GlobalIdentity;
        if (identity is not null && (change.EntityType != identity.Descriptor.EntityType.Name
            || change.EntityId != identity.TargetUserId.Value.ToString("D") || change.BeforeJson is not null))
            throw new InvalidOperationException("Global capture admits only its one new identity target.");

        _changes.Add(change);
        _changeFrames.Add(CurrentFrame);
    }

    /// <inheritdoc />
    public IReadOnlyList<CapturedEntityChange> ChangesOf(AuditIntent intent)
    {
        ArgumentNullException.ThrowIfNull(intent);

        var position = _intents.FindIndex(declared => ReferenceEquals(declared, intent));

        if (position < 0)
        {
            throw new InvalidOperationException(
                $"The intent for {intent.Operation} is not one this capture holds — it was never "
                + "declared here, or it is a copy from before its frame closed — so there is no "
                + "request whose writes it could describe. Read it from Intents.");
        }

        // A frame may declare several intents for distinct aggregate types. Each sees
        // the entire frame and the composer selects its own type. Two independent
        // intents for one type must use separate frames to avoid sharing changes.
        var frame = _intentFrames[position];
        var own = new List<CapturedEntityChange>();

        for (var index = 0; index < _changes.Count; index++)
        {
            if (_changeFrames[index] == frame)
            {
                own.Add(_changes[index]);
            }
        }

        return own;
    }

    /// <inheritdoc />
    public void OpenFrame()
    {
        if (_intents.Any(intent => intent.GlobalIdentity is not null))
            throw new InvalidOperationException("A global creation capture cannot contain a nested audit frame.");
        _openFrames.Add(++_framesOpened);
    }

    /// <inheritdoc />
    public void CloseFrame(AuditIntentResult result)
    {
        ArgumentNullException.ThrowIfNull(result);

        if (_openFrames.Count == 0)
        {
            throw new InvalidOperationException(
                "CloseFrame was called with no frame open. Every audit coordinator invocation "
                + "opens exactly one frame and closes it in its finally.");
        }

        var frame = _openFrames[^1];
        _openFrames.RemoveAt(_openFrames.Count - 1);

        for (var index = 0; index < _intents.Count; index++)
        {
            if (_intentFrames[index] == frame)
            {
                _intents[index] = _intents[index] with { Result = result };
            }
        }
    }

    /// <inheritdoc />
    public void DeclareIntent(AuditIntent intent)
    {
        ArgumentNullException.ThrowIfNull(intent);

        if (intent.GlobalIdentity is { } identity)
        {
            identity.RequireIntent(intent);
            if (_openFrames.Count != 1 || _intents.Count != 0 || _changes.Count != 0 || State != AuditIntentState.None)
                throw new InvalidOperationException("Global creation requires one fresh central audit frame.");
        }
        else if (_intents.Any(existing => existing.GlobalIdentity is not null))
            throw new InvalidOperationException("An ordinary intent cannot join global identity creation.");

        _intents.Add(intent);
        _intentFrames.Add(CurrentFrame);

        // Only out of None. Intents are plural and a joiner declares its own after the
        // owner has already written — moving the state back to Pending there would tell
        // the reconcile step nothing had been written, and it would write the owner's
        // rows a second time.
        if (State == AuditIntentState.None)
        {
            State = AuditIntentState.Pending;
        }
    }

    /// <inheritdoc />
    public void AttachAuthorization(AuthorizationAuditContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (!HasOpenFrame) return; // HTTP policy checks have no resource-intent frame.
        var frame = CurrentFrame;
        // A direct inner policy act can have no resource frame of its own. It
        // still owns its denial occurrence, but cannot overwrite its parent's
        // resource context. A post-lock recheck of the same act may refresh it.
        if (_authorizationFrames.TryGetValue(frame, out var owner) && !ReferenceEquals(owner, context.Invocation)) return;
        _authorizationFrames.TryAdd(frame, context.Invocation);
        for (var index = 0; index < _intents.Count; index++)
        {
            var intent = _intents[index];
            if (_intentFrames[index] != frame) continue;
            if (intent.GlobalIdentity is not null || intent.TenantId != context.TenantId
                || intent.OrganizationId != context.OrganizationId || intent.ActorUserId != context.Actor)
                throw new InvalidOperationException("Authorization evidence does not belong to the current resource frame.");
            _intents[index] = intent with { Authorization = context };
        }
    }

    public void AttachProviderEvent(ProviderEventAuditEvidence evidence)
    {
        ArgumentNullException.ThrowIfNull(evidence);
        if (!HasOpenFrame) throw new InvalidOperationException("Provider evidence requires an actual audit frame.");
        var candidates = Enumerable.Range(0, _intents.Count).Where(index => _intentFrames[index] == CurrentFrame
            && _intents[index].Operation == "audit.provider_event.observe").ToArray();
        if (candidates.Length != 1 || _intents[candidates[0]].ProviderEvent is not null)
            throw new InvalidOperationException("Provider evidence requires one unclaimed observation intent.");
        var index = candidates[0];
        var attached = _intents[index] with { ProviderEvent = evidence };
        evidence.BindTo(attached);
        _intents[index] = attached;
    }

    /// <inheritdoc />
    public void WithholdProviderEvent(ProviderEventAuditEvidence evidence)
    {
        ArgumentNullException.ThrowIfNull(evidence);
        if (!HasOpenFrame || State != AuditIntentState.Pending)
            throw new InvalidOperationException("Provider observation is withheld only from an actual pending audit frame.");
        var candidates = Enumerable.Range(0, _intents.Count).Where(index => _intentFrames[index] == CurrentFrame
            && _intents[index].Operation == "audit.provider_event.observe").ToArray();
        if (candidates.Length != 1 || _intents[candidates[0]] is not
            {
                ProviderEvent: null, ModuleName: "audit", OperationClass: OperationClass.Must, OrganizationId: null,
                GlobalIdentity: null, Authorization: null, JobId: null, ParentJobId: null,
            } intent
            || intent.TenantId != evidence.TenantId || intent.CausationId != evidence.EventId
            || intent.ActorUserId != UserId.SystemActor || intent.EntityType != typeof(ProviderEventAuditEvidence))
            throw new InvalidOperationException("Provider observation withholding requires its one unclaimed delivery intent.");
        _intents.RemoveAt(candidates[0]);
        _intentFrames.RemoveAt(candidates[0]);
    }

    /// <inheritdoc />
    public void Designate<TId>(IAggregateRoot<TId> aggregate)
        where TId : struct, IStronglyTypedId<Guid>
    {
        ArgumentNullException.ThrowIfNull(aggregate);

        // Guid's own ToString — the "D" format, invariant by definition — because that is
        // the text AuditChangeTrackerInterceptor renders a Guid-keyed root's entity_id as:
        // the key through its converter, then ToString(). The subject and the capture are
        // compared as text, so they must be spelled one way;
        // Designation_and_capture_render_one_key is the guard.
        Designate(aggregate.GetType(), aggregate.Id.Value.ToString());
    }

    public void DesignateProjection(IAuditProjectionSubject projection)
    {
        ArgumentNullException.ThrowIfNull(projection);
        if (projection.AuditProjectionKey is not { Length: > 0 and <= 256 } key || key.Any(char.IsControl))
            throw new ArgumentException("The audit projection key is invalid.", nameof(projection));
        Designate(projection.GetType(), key);
    }

    /// <summary>
    /// Binds <paramref name="entityId"/> to the innermost frame's intents whose declared
    /// type <paramref name="aggregateType"/> is.
    /// </summary>
    /// <remarks>
    /// <c>IsAssignableFrom</c> rather than equality, so a runtime subtype of the declared
    /// aggregate — a proxy — designates what its base type declared.
    /// </remarks>
    public void Designate(Type aggregateType, string entityId)
    {
        ArgumentNullException.ThrowIfNull(aggregateType);
        ArgumentException.ThrowIfNullOrWhiteSpace(entityId);

        var frame = CurrentFrame;

        for (var index = 0; index < _intents.Count; index++)
        {
            var intent = _intents[index];

            if (_intentFrames[index] != frame
                || intent.EntityType is null
                || !intent.EntityType.IsAssignableFrom(aggregateType))
            {
                continue;
            }

            if (intent.SubjectId is null)
            {
                _intents[index] = intent with { SubjectId = entityId };
            }
            else if (!string.Equals(intent.SubjectId, entityId, StringComparison.Ordinal))
            {
                // Not a second opinion the composer could reconcile: one row is about one
                // instance, and a handler naming two has not decided which.
                throw new InvalidOperationException(
                    $"{intent.Operation} already designated {intent.EntityType.Name} "
                    + $"{intent.SubjectId} as its subject; a request's row is about one "
                    + $"instance, and {entityId} would be a second.");
            }
        }
    }

    /// <inheritdoc />
    public void MarkWrittenInTransaction() => State = AuditIntentState.WrittenInTransaction;

    /// <inheritdoc />
    public void MarkCommitted() => State = AuditIntentState.Committed;

    /// <inheritdoc />
    public void MarkRolledBack() => State = AuditIntentState.RolledBack;

    /// <inheritdoc />
    public void MarkIndeterminate(Exception cause)
    {
        ArgumentNullException.ThrowIfNull(cause);

        IndeterminateCause = cause;
        State = AuditIntentState.Indeterminate;
    }

    /// <inheritdoc />
    public void Clear()
    {
        _authorizationFrames.Clear();
        _changes.Clear();
        _changeFrames.Clear();
        _intents.Clear();
        _intentFrames.Clear();
        _openFrames.Clear();
        _framesOpened = 0;
        IndeterminateCause = null;
        State = AuditIntentState.None;
    }
}
