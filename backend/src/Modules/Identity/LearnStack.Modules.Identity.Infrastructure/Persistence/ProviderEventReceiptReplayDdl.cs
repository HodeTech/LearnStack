namespace LearnStack.Modules.Identity.Infrastructure.Persistence;

/// <summary>Preserve accepted receipt reconciliation without reopening expired intake.</summary>
internal static class ProviderEventReceiptReplayDdl
{
    internal static readonly string ReplaceAcceptance = ProviderEventStorageDdl.Accept
        .ReplaceOnce("CREATE FUNCTION", "CREATE OR REPLACE FUNCTION")
        .ReplaceOnce("""
                OR p_occurred<cfg.activation_lower OR p_occurred<clock_timestamp()-make_interval(secs=>cfg.retention_seconds)
                OR p_occurred>clock_timestamp()
            THEN RAISE EXCEPTION 'Provider source refused.'
        """, "    THEN RAISE EXCEPTION 'Provider source refused.'")
        .ReplaceOnce("""
            INSERT INTO public.identity_provider_event_receipts
        """, """
            -- Reconciliation is not new source admission. A retained committed
            -- fingerprint survives source expiry and a legitimate shorter policy.
            SELECT * INTO prior FROM public.identity_provider_event_receipts r
                WHERE r.authority_id=p_authority AND r.realm_id=p_realm AND r.provider_event_id=p_event FOR UPDATE;
            IF FOUND AND prior.accepted_at IS NOT NULL AND prior.fingerprint=fact_hash THEN
                RETURN QUERY SELECT prior.id,prior.disposition,true,prior.target_count; RETURN;
            END IF;
            IF p_occurred<cfg.activation_lower OR p_occurred<clock_timestamp()-make_interval(secs=>cfg.retention_seconds)
                OR p_occurred>clock_timestamp() THEN
                RAISE EXCEPTION 'Provider source refused.' USING ERRCODE='23514';
            END IF;
            INSERT INTO public.identity_provider_event_receipts
        """);

    internal static string ReplaceOnce(this string previous, string expected, string replacement)
    {
        var index = previous.IndexOf(expected, StringComparison.Ordinal);
        if (index < 0 || index != previous.LastIndexOf(expected, StringComparison.Ordinal))
            throw new InvalidOperationException("Provider event migration requires exactly one predecessor match.");
        return previous.Replace(expected, replacement, StringComparison.Ordinal);
    }
}
