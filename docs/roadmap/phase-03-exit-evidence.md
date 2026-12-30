# Phase 03 exit evidence

**Integrated source qualified and merged, 12 December 2026.** This index applies the
[accepted G17 and G18 decisions](phase-03-delivery-log.md#p03-11-maintainer-review-and-acceptance-2026-12-12).
The [phase status and packet closeouts](phase-03-identity-admin.md)
own delivery state. The [exit conditions](#phase-exit-conditions) map to the
evidence below.
The tables distinguish production subjects and test ownership from
observed execution. The [hosted results](#hosted-qualification) cover the
integrated source. The [human review](#human-accessibility-record) has its
own scope. The [merge record](phase-03-delivery-log.md#p03-11-merge-and-phase-closeout-2026-12-12)
ties the tested tree to the version on `main`.

## Source and execution record

The packet closeouts in the [status table](phase-03-identity-admin.md)
retain the exact historical source and receipt links for D01–D15.
The [historical read-back](phase-03-delivery-log.md#g17--what-qualifies-phase-03-exit)
retains missing B for P03-3/4/8/9/10 and missing A for P03-6/7.
P03-5 has its own verified pair. The selector repair pair on PR #47
belongs to the fix source. PR #48 run [48940167227](https://github.com/HodeTech/LearnStack/actions/runs/48940167227)
attempt 1 passed layout A on tree `c2320b76`. Verification of the 25
original ZIPs covered API digests, entry CRCs and plan-to-receipt case
identity for 6,578 backend and 4,620 integration cases. No historical
attempt supplies the other half of a current pair.

| Reviewed source | Local evidence and limits |
|---|---|
| `bfe90b7e` · tree `4b8e3ab6` | [Step 1](phase-03-delivery-log.md#p03-11-step-1--review-round-2-and-local-closeout-2026-12-12). Error diagnostics, build and inactive gateway. |
| `4d87a928` · tree `5ac7f645` | [Step 2](phase-03-delivery-log.md#p03-11-step-2--review-round-2-and-recovery-closeout-2026-12-12). Held and admitted work, authorized recovery, transaction witnesses. |
| `766e5094` · tree `dc907c91` | [Step 3](phase-03-delivery-log.md#p03-11-step-3--review-round-2-and-projection-closeout-2026-12-12). Signed Audit, confinement, expiry, setup and rollback. |
| `aeeb95fd` · tree `191d6719` | [Step 4](phase-03-delivery-log.md#p03-11-step-4--review-round-2-and-retained-access-closeout-2026-12-12). 5,081 web cases in one run before the last corrections. Browser automation after the corrections includes the 64 MiB failure and restart. |

The reviewed Step 4 web changes are in `57bb498f` (tree `d8b2c996`).
[Step 5](phase-03-delivery-log.md#p03-11-step-5--order-delayed-jobs-with-closure-2026-12-12)
follows the ADR-0111 acceptance in `3bf3202d`. Its initial implementation
is `3a0320eb` (tree `3e4bb8bb`). The 133 selected PostgreSQL cases include
both job orderings and actual installation. The [first review](phase-03-delivery-log.md#p03-11-step-5--review-round-1-corrections-2026-12-12)
at `effadc99` (tree `cf283c0e`) adds terminal invitation refusal,
previous artifact and purge checks, and an exact eligibility predicate
control. Its reruns passed 117 Unit, 18 PostgreSQL and three Architecture cases.

The [second review](phase-03-delivery-log.md#p03-11-step-5--review-round-2-and-delayed-work-closeout-2026-12-12)
at `592441a5` (tree `f2969be6`) verifies both clock skews, the requesting
administrator distinction and cancellation evidence after a rollback.
That revision also adds the Studio invitation recovery hint in both
languages. It is the current product revision for human review.

A separate set of 21 Release architecture cases covered the inherited controls and real classification
census. Six contexts include the empty migration-only Platform context.
The mapped contexts contain Tenancy 10/106, Customization 5/61, Audit
2/35, Education 4/45 and Identity 13/185, each pair giving entities and
scalar properties. That makes 34 entities and 432 properties. SQL-only
stores keep their separate inventories.

The initial Step 6 run used the Release backend tree `324367f3` and
web workspace tree `b3fe8124`. The solution built with zero warnings
and errors. All ten selected integration cases passed, including the
additional Yoga renewal and operator denial. All 5,091 web tests in 145
files passed. An earlier development-server readiness timeout under
concurrent compilation did not recur on either full rerun. No deadline
changed. The separate Unit coverage run passed 5,168 cases. Coverlet
reported 28,624 of 108,277 lines and 19,621 of 55,841 branches in its
instrumented assemblies. The Architecture, Integration and browser
runs are outside those percentages.

The [first Step 6 review](phase-03-delivery-log.md#p03-11-step-6--review-round-1-corrections-2026-12-12)
at `0d72892f` (tree `d61a75dc`) passed 15 targeted Architecture and three
Integration cases. Both additional runs of the simultaneous first-login case
passed. The [second review](phase-03-delivery-log.md#p03-11-step-6--review-round-2-and-local-closeout-2026-12-12)
adds the compiled projection census, complex profile control, catalogue
recount and download browser diagnostics. Neither review changed product code.

The database fixture uses `postgres:18.4-alpine`. The [provider fixture](../../backend/tests/LearnStack.Tests.Integration/TenancyIdentity/KeycloakFixture.cs)
pins Keycloak 26.7.5 by digest. The [inactive gateway](../architecture/30-api-gateway.md)
uses APISIX 3.16.0. The Step 4 schema check used oasdiff 1.33.0 and
the previous SDK from `be82bf19`. Local results apply to the tested
steps. The open-PR pair below covers the integrated test population.

## Deliverables and completion criteria

### Identity, administration, federation and operator proof owners

The [phase matrix](phase-03-identity-admin.md#deliverables)
owns the full many-to-many mapping. The [decision register](phase-03-identity-admin.md#the-decision-register)
links the Accepted packages. The rows below group shared controls once.
Test names identify owners in the source. Execution, hosted qualification and
human observations require separate receipts.

| Coverage | Accepted boundary and production subject | Positive and discriminating control |
|---|---|---|
| D01 · C01 | G1/G3, ADR-0072–0074, 0078, 0080–0081. `GlobalIdentityBindingService`, `TenantIdentityBindingAdmissionMiddleware`, fixed seed adoption | `TenantBffSessionTests.Invitations` takes a new nonseed account through real verification mail and acceptance. Its Native cases recover an actorless lost response without a tenant session. [IdentitySelfEntryHttpTests](../../backend/tests/LearnStack.Tests.Integration/Database/IdentitySelfEntryHttpTests.cs) holds the subject lock until two actorless requests for the same issuer and subject are waiting. HTTP 201 and 200 return the same generated actor with one User and one creation audit. `GlobalIdentityBootstrapTests.Faults` covers the separate seed adoption race and audit rollback. `TenantExistingBindingAdmissionTests` rejects a conflicting actor and an unknown subject. `TenantAuthenticationProfileTests` rejects the system actor. `TenantRealmIssuanceTests`, `IdentitySeederTests` and `SeedAdministrationOriginTests` preserve four bindings and reject incomplete adoption. The common-owner race uses seed adoption. `IdentitySelfEntryHttpTests` bootstraps two distinct provider subjects with the same verified email and observes different actors. |
| C02 | G3/G5, ADR-0073–0074, 0079. `Membership`, `MembershipDirectoryReader`, `MembershipAdministrationReader` | `IdentityMembershipTests` checks populated EF and raw application-role scopes, NULL-organization uniqueness and a new ID after revocation. `MembershipAdministrationProfileTests` permits the exact branch, denies sibling edits and prevents a missing profile from falling back to the tenant record. `IdentityAdministrationReadTests` rechecks revocation before disclosure. `BoundedAdministrationHttpTests.Refusals` submits both a foreign MembershipId and a guessed global UserId. Both return 404. `TenantBffSessionTests.TwoTenants` reads each tenant’s own profile and checks the opposite ID directly under RLS. |
| C03 | G5, ADR-0074, 0076, 0079, 0095, 0099. `RoleGrantAuthorization`, `IdentityMutationLocks`, versioned role manifests | `RoleGrantCommandIntegrationTests` admits a tenant administrator's scoped delegation and rejects organization escalation and self-restoration. `MembershipAdministrationRaceTests` rechecks grants after lock waits. `IdentityMembershipTests.Races` preserves the last administrator under concurrent retirements. `RoleReleaseIntegrationTests`, `BoundedAdministrationHttpTests.CustomFields` and `IdentitySeederTests.WarmPreservation` distinguish explicit adoption from grant restoration. `SeedOperationSourceTests` admits only the finite manifest and rejects a system UUID alone. |
| D02 · C04 | G2/G5–G7, ADR-0076–0077. `OperationClassificationMiddleware`, `MembershipsController`, `AuthorizationBehavior` | `OperationHttpClassificationTests` enumerates endpoints and classifies altered metadata directly. `UndeclaredHttpOperationTests` uses a probe controller. `IdentityAuthorizationHttpTests.Classification` removes the operation declaration on the actual directory action. The same administrator gets 200 and then 403 with no additional directory read. `TenantRealmApiTests.Directory` reaches the directory as administrator and gets a single denied event for a learner. `IdentityAuthorizationHttpTests` verifies no denied dispatch and anonymous public SQL. Direct `ISender.Send` in `RoleGrantCommandIntegrationTests` allows the tenant administrator and returns `forbidden` for the branch actor. |
| C05 | G2/G7, ADR-0076–0077. `LiveTenantMembershipReader`, `CommittedIdentityAuthorizationReader`, `OperationReadWitness` | `IdentityAuthorizationHttpTests` exercises rows 6/7/9/10/14, matching-host revocation and claim-only mismatch evidence outside the host budget. `OperationReadScopeTests` and `MembershipDirectoryIntegrationTests` compare raw SQL and parameterized EF as `learnstack_app`. A missing or stale witness, tampered SQL scope and sibling UPDATE/DELETE cannot borrow the authorized read. |
| D03 · C06 | G4–G6, ADR-0078–0079. `native-administration-client.ts`, SDK `administration-server.ts`, `ProtectedReplayHttpAdmission`, Studio members and roles | `TenantBffSessionTests.Native` reads back an actual profile write after lost output and retries without a second mutation. `bff-administration-routes.test.ts` and `session-store.test.ts` cover cursor transport, current CSRF and withheld late bytes. `BoundedAdministrationHttpTests.Refusals` rejects stale versions. `IdempotencyHttpTests` separates actors and `ModuleReceiptDisclosureTests` denies a previously authorized, now revoked reader. |
| D04 · C07 | G4/G6, ADR-0070, 0078. `AdmitNativeSessionScopeCommandHandler` and `session-store.ts` | `TenantBffSessionTests.Native` uses real Keycloak SSO, separate HTTPS hosts and repeated refresh without new admission events. Its two hosts are one tenant's orgless and branch contexts. `TenantBffSessionTests.TwoTenants` separately proves simultaneous English and Yoga admission for the same provider subject. The provider observes both renewals and a further Yoga renewal after English erasure. A session check on the other host returns anonymous in each direction. `IdentitySelfEntryHttpTests` admits covered branches and denies retired sources. `session-store.test.ts` and `bff-administration-routes.test.ts` withhold old bytes, check exact discovery and retain explicit different-account recovery. |
| D05 · C16 | G3/G5/G6, ADR-0074, 0079. Tenancy `OrganizationsController`, `TenancyAdministrationAuthorization`, `OwnMembershipController` | `TenancyAdministrationTests` exercises create, read, rename, default selection, archive, locale and theme. Branch writes refuse before lookup. `TenancyAdministrationRaceTests` serializes archive/default and last-organization races. `TenancyAdministrationBranchRaceTests` orders profile changes against archival. `IdentityScopeLifecycleTests` rejects foreign scope. `IdentityAuthorizationConventionTests` confines lifecycle reads to the contract. |
| D06 · C08 | G8, ADR-0093. `InvitationEntryController`, `InvitationAcceptanceStore`, `InvitationSmtpDelivery` | `TenantBffSessionTests.Invitations` verifies real mail for new and existing accounts. `CurrentInvitationRecipientReaderTests` makes a fresh observation on acceptance and rejects unusable claims. `native-invitation-http.test.ts` keeps passive requests free of custody. `BoundedAdministrationHttpTests.InvitationEntry` and its race, expiry, scope and atomicity cases require verified current mail, recheck delegation, revoke and reissue under contention, and roll both roots back on MUST failure. `InvitationSmtpRuntimeTests.Process` preserves Unknown after process loss following SMTP acceptance, without automatic resend. |
| D07 · C09 | G9, ADR-0095–0096. `TenantCustomFieldDef`, `MembershipCustomFieldService`, `IdentityUserDataParticipant`, `custom-field-builder.tsx` | `CustomFieldDefinitionConventionTests`, `CustomFieldHttpInputTests` and `CustomFieldDefinitionTests` reject omitted, defaulted and unsupported classification including Payment. `CustomFieldDefinitionIsolationTests` blocks unfenced SQL. `MembershipCustomFieldCommandTests` and `MembershipCustomFieldFenceTests` exercise required sets, withdrawal, retirement and reclassification. `DataExportExecutionTests.Sections` checks withdrawn values with their original classification and evidence in the person's export. |
| D08 · C10 | G19/G9, ADR-0044, 0073, 0095. `PersonalDataModelCensus`, `User`, Identity EF mappings and diagnostic sinks | `GlobalIdentityModelTests` checks the global model and permanent binding key. `DataProtectionConventionTests` adds an unclassified property to a real model, then declares it. `IdentityDiagnosticSinkTests`, `MembershipAdministrationProfileTests` and `MembershipCustomFieldDiagnosticSinkTests` prove positive reads and sink markers, then exclude nested and sensitive canaries from serialized logs, local archive, Sentry, responses and audit capture. `InvitationDatabasePrivacyTests` detects deliberately verbose database diagnostics. |
| D09 · C11 | G10, ADR-0097. `KeycloakIdentityEventProvider`, `ProviderEventIntakeSource`, `ProviderEventTargetPublisher`, `ProviderEventObservationHandler` | `ProviderEventAdapterTests` reads real history, refuses admin writes and tests rotation and disable. Its Mirror helper checks exactly one observation in each of two distinct tenants, covering Active and Suspended Memberships. `ProviderEventStorageTests` covers absent/unbound and closed subjects, same-tenant duplicates, the 257-tenant refusal and outbox atomicity. `ProviderEventFlowTests` checks one attributed Audit observation across restart and delayed completion on MUST failure. `ProviderEventStorageTests.Closure` checks `no_recipient` for an Active person without Memberships. Adding the first one leaves that receipt unchanged on replay and admits a later event. |
| D10 · C12 | G11, ADR-0098. `backchannel-verifier.ts`, `backchannel-bridge.ts`, `session-store.ts` | `TenantBffSessionTests.Backchannel` delivers real signed logout over the trusted TLS bridge, closes the same SSO across hosts and preserves distinct and later sessions. Disabled or untrusted delivery fails. `backchannel-verifier.test.ts` isolates key and token-profile errors. `session-store-backchannel.test.ts` distinguishes replay from changed fingerprints and fences held callbacks, switches and refresh through bounded retirement. |
| D11 · C13 | G12, ADR-0099–0100. `KeycloakFederationProvider`, `FederationOperationRunner`, Studio and sign-in | `FederationProviderTests` exercises two real brokers, OIDC and signed SAML, rejects foreign ownership, unsafe egress and linking by email alone, and checks protected claims. `FederationHttpTests` exercises activation, uncertain completion, resume and corrective disable. `bff-federation.test.ts` and `session-store.test.ts` refuse a browser-selected alias and changed provenance. Brokered login supplies no trusted MFA assurance. |
| D12 · C14 | G13, ADR-0101, 0102, 0104 and ADR-0099 Amendments 10–13. `PlatformOperatorGate`, `PlatformAdminScope`, `KillswitchToggle`, `PlatformOperatorActExecutor`, `IdentityIssuerRebind` | `PlatformOperatorRealmTests` verifies real OTP issuance and rejects the portal client. `PlatformOperatorHttpTests` uses controlled signatures and recording owners to isolate wrong purpose, tenant credentials and missing grants before bypass. `PlatformAdminScopeTests` separately proves PostgreSQL result rollback, operator attribution, cache invalidation and spent-handle refusal. The gate uses configured grants without a Hub call. The real realm operator with delivery-read permission calls the registered outbox inspection route. The empty page still requires a persisted scope-entry row identifying the operator and matching the response correlation ID. The same login cannot inspect personal data requests or add a second scope entry. `PlatformOperatorOnboardingTests` retries partial setup and distinguishes recovery from first setup. `IdentityAuthorityRebindTests` and its Tool and Lock suites verify subject continuity, stale process refusal and lost commit reconciliation. |
| D13 · C15 | G14, ADR-0103 and ADR-0015 Amendment 2. `DeliveryInspection`, `OperatorRecovery` and the [operator runbook](../runbooks/operator-recovery.md) | `PlatformOperatorHttpTests` separates read and write grants on registered routes. `DeliveryInspectionTests` shows quarantine and occupied reservations while denying excluded columns. `DeliveryDispatchStoreTests` replays the exact subscriber, preserving sibling inboxes and producer. `OutboxDispatchStoreTests` resets the eligible producer only. Stale fences and failed MUST writes leave state intact. `DataErasureReplayFloorTests` separates retained tenant evidence from Closing/Closed refusal. No dashboard or job mutation is admitted. |

### Data rights, audit and phase exit

| Coverage | Accepted boundary and production subject | Positive and discriminating control |
|---|---|---|
| D14 · C17 | G15/G16, [ADR-0106](../decisions/0106-subject-data-requests-authority-and-status.md), [ADR-0107](../decisions/0107-data-request-fulfillment-and-account-closure.md) and [ADR-0109](../decisions/0109-subject-data-request-scope-and-recovery.md). Self and administrator exports. | `DataRequestHttpTests.TwoTenants` exports the same learner through each seed tenant's actual HTTP, job, artifact and ticketed batch paths. Both profiles are present in the fixture. Each full document withholds the opposite profile and unrelated administrator. `DataExportExecutionTests.SubjectRows` includes the subject as actor and entity across organizations, merges the matched global envelope and denies foreign actors, tenants and unsupported fields. Administrator reach stays in one exact group. See register items 4, 6, 17 and 34. |
| D14 · C18 | [ADR-0108](../decisions/0108-privileged-audit-redaction.md), [ADR-0110](../decisions/0110-bounded-export-download-and-retained-continuation.md) and [ADR-0111](../decisions/0111-closure-job-eligibility-and-erasure-receipts.md). Ticket custody, erasure and closure. | `DataRequestHttpTests.Batches` and `TenantBffSessionTests.Download` exercise old chunks, final consumption, quota, an interrupted stream and a digest-verified restart. `TenantBffSessionTests.TwoTenants` executes English erasure and confirms both continued and fresh Yoga login. `DataErasureExecutionTests`, `DataErasureReplayFloorTests` and `AccountClosureFinalizeTests` distinguish retained evidence, replay and a committed privileged result. `InvitationSmtpRuntimeTests.Closure`, `DataExportExecutionTests.Closure` and `ProviderEventStorageTests.Closure` cover inactive subjects, concurrent work and rollback. |
| D15 · C19 | [ADR-0033](../decisions/0033-audit-durability-model.md), [ADR-0044](../decisions/0044-audit-write-path.md), ADR-0097, 0101, 0108–0109. Audit participation and attribution. | `AuditPipelineTests` observes a committed MUST row and rolls back on a failed write. `IdentityAuthorizationHttpTests` and `BoundedAdministrationHttpTests.Refusals` exercise real denied access and withhold otherwise successful reads on immediate and deferred audit faults. `PlatformAdminScopeTests` checks attribution, commit failure and reuse after disposal. `UserReferenceLocatorCensusTests` removes an actual registration. For the closure-blocker read, [PlatformOperatorHttpTests](../../backend/tests/LearnStack.Tests.Integration/PlatformOperatorHttpTests.Closure.cs) checks the exact target, read grant, 200/404/409 and duplicate-ticket refusal. [AccountClosureFinalizeTests](../../backend/tests/LearnStack.Tests.Integration/Database/AccountClosureFinalizeTests.cs) checks the returned group, the audit entry and MUST sensitive-read row and refusal of a different target. |
| C20 | G17, [Standard 16](../standards/16-accessibility.md#process), ADR-0078–0079, 0093, 0095, 0099 and 0110. | `admin-data-requests.test.tsx` covers localized Studio confirmation and rejected revoked targets. [html.test.ts](../../frontend/apps/web/src/server/auth/html.test.ts) rejects arbitrary theme CSS. [Browser cases](../../frontend/apps/web/scripts/bff-data-requests-browser.mjs) cover keyboard access at 320 pixels and no-script recovery to sign-in after refusal. The [native Keycloak journey](../../backend/tests/LearnStack.Tests.Integration/TenancyIdentity/TenantBffSessionTests.Continuation.cs) proves fresh interactive sign-in and previous entry retirement. `TenantBffSessionTests.Download` exercises the real retained download. `data-export-download.test.ts` checks deadlines, 429 and 503. The [human record](#human-accessibility-record) reports maintainer acceptance in Brave. |
| D16 · C21 | G17/G18, [ADR-0032](../decisions/0032-exception-handling-logging-and-observability.md), [ADR-0063](../decisions/0063-complete-bounded-ci-test-shards.md) and ADR-0105. | `AnalyzerWiringTests` checks both project sets and planted severity changes. [Step 1](phase-03-delivery-log.md#p03-11-step-1--inactive-gateway-and-compiler-errors-2026-12-12) exercised health, OPTIONS and v1 GET against an instrumented upstream, denying unexpected versions, Hub, dashboard and unsupported methods. See the [integrated pair](#hosted-qualification). |

Two added [catalogue rules](../standards/21-architecture-tests-catalogue.md) complement C17 and C20.

- `Audit_Export_Projection_Has_One_Request_Bound_Entry_Point` checks the
  [compiled reader](../../backend/tests/LearnStack.Tests.Architecture/BackgroundJobAuditExportBoundaryTests.cs)
  and planted missing or additional calls. The
  [installed authority](../../backend/tests/LearnStack.Tests.Integration/Database/GlobalIdentitySchemaTests.ExportAuthority.cs)
  and [job witness](../../backend/tests/LearnStack.Tests.Integration/Database/DataExportExecutionTests.Witness.cs)
  have separate PostgreSQL checks.
- `Retained_Reentry_Requires_Fresh_Interactive_Authentication` combines the
  C20 native entry case with [binding and expiry tests](../../frontend/apps/web/src/server/auth/retained-continuation.test.ts)
  and [batch route and limit tests](../../frontend/apps/web/src/server/auth/native-data-request-client.test.ts).

## Inherited architecture obligations

The [catalogue](../standards/21-architecture-tests-catalogue.md) owns
implementation status. The [inherited list](phase-03-identity-admin.md#inherited-architecture-obligations)
owns the exact rule names. The owners below are the corresponding
production and control tests in list order.

| Obligation | Positive and discriminating control |
|---|---|
| `User_Aggregate_Has_No_TenantScoped_Columns` | `GlobalIdentityModelTests` checks the exact global property and column pairs. A shadow column on the real User and a CLR complex profile on a mapped control pass classification but fail ownership. The separate `DataProtectionConventionTests` controls modify Tenancy. |
| `Every_TenantCustomFieldDef_Declares_PiiCategory` | `CustomFieldDefinitionConventionTests` verifies a required explicit classification, rejecting missing, nullable, wrong-type and defaulted variants. |
| `Tenant_Scoped_Export_Contains_No_Foreign_Tenant_Rows` | [DataRequestHttpTests](../../backend/tests/LearnStack.Tests.Integration/Database/DataRequestHttpTests.TwoTenants.cs) compares the two seed tenants' exported documents for one person under the physical application role. See C17. |
| `Every_PII_Module_RegistersUserReferenceLocator` | `UserReferenceLocatorCensusTests` compares actual PII owners and registered locators and rejects a planted omission. |
| `Permission_Definitions_DeclareScope` and `Permission_Scope_Matches_Resource_Scope` | `IdentityFoundationConventionTests` and `OperationPermissionConventionTests` bind registered keys to declared scopes and detect inconsistent scope. See C03–C05 for actor controls. |
| `Permission_Keys_Match_Convention` and `Permission_Registry_Has_DeniedTest` | `OperationPermissionConventionTests` validates the production registry and its denial evidence. Missing evidence and invalid names refuse. |
| `MustClass_Audit_Writes_Share_The_Business_Transaction` | `AuditPipelineTests` and the C19 production requests cover successful and refused commits. |
| `Tenant_Scope_Widening_Is_Never_Set_From_Request_Input` | `TenancyConventionTests` checks the actual widening owner. `OperationReadScopeTests` separates the trusted witness from request input and stale authority. |
| `PlatformAdminScope_Entry_Requires_Platform_Permission` | `PlatformAdminScopeConventionTests`, `PlatformOperatorRealmTests` and `PlatformOperatorHttpTests` cover the one admitted entry and denial before acquiring platform scope. |
| `Provider_SDK_Types_NotImportedOutsideInfrastructure` | Awaiting backfill. The real Keycloak adapter uses direct HTTP. The first runtime provider SDK owns the nonempty test and its dirty control. |

## Earlier federation and operator dispositions

| Dated handoff | Disposition at source inspection |
|---|---|
| [Federation review, 18 November](phase-03-delivery-log.md#p03-8-pr-review-disposition-2026-11-18) and [closeout, 19 November 2026](phase-03-delivery-log.md#p03-8-merge-and-delivery-closeout-2026-11-19) | `FederationDocumentTransformer` still admits `clientAuthentication` on configuration input only. The read field, response descriptions and bound differences await the maintainer's next federation contract transition under ADR-0100. G20 applies at the first assignable-key addition or grant-union byte change. [Keycloak setup](../../infra/keycloak/README.md) records the closed managed-launch inventory excluding `Federation__*` and `IdentityEvents__*`. Expansion needs a launcher decision. |
| [ADR-0099](../decisions/0099-confined-tenant-federation.md) Amendments 9 and 14 | [Phase 11](phase-11-production-hardening.md) owns production realm invariant readback, registration versus verified-address policy, confirm-link warning and production egress/MFA. The development pre-registration risk remains accepted. Amendment 14 supersedes the original P03-10 handoff. Per-person processing retains the row and broker and reports actor references. Phase 11 Data Operations removes them on whole-tenant offboarding, including archived or deleted tenants with live rows. |
| [Operator closeout, 21 November 2026](phase-03-delivery-log.md#p03-9-merge-and-delivery-closeout-2026-11-21), ADR-0099 Amendments 10–13 | `FederationBrokerOperationsTests` and `FederationProviderTests.Operator` cover the sweep, disable and removal. A mismatching row refuses. An orphan uses the marker tenant without a `tenants` lookup. A live unreadable broker needs disablement and a fresh provider check before removal. A completion records audit success even on provider refusal. Alert on `after_state.outcome`. The [operator](../runbooks/federation-operator.md) owns account review after changes, including an uncertain change found applied. |
| Same closeout, [ADR-0102 Amendment 1](../decisions/0102-production-tenant-onboarding.md) and [ADR-0103 Amendments 1–2](../decisions/0103-operator-recovery-of-asynchronous-work.md) | `OperatorIdentityHandlers` checks the incoming active user but refuses recovery while an active tenant-wide administrator Membership exists. [Onboarding](../runbooks/tenant-onboarding.md) escalates an unusable incumbent to the platform owner. Extending that predicate and recording the failure descriptor cleared by reset remain maintainer decisions. The Platform inspection grant still covers twelve outbox columns. Per-person erasure leaves transport rows intact. Phase 11 purge needs an explicit grant or another principal for excluded actor/correlation predicates. |
| [Filter qualification, 22 November 2026](phase-03-delivery-log.md#adr-0105-merge-and-hosted-qualification-2026-11-22) and [G17, 12 December 2026](phase-03-delivery-log.md#p03-11-maintainer-review-and-acceptance-2026-12-12) | Historical A only at `5eeba2c3` and `db7776b9`. Neither head has verified originals or B. ADR-0105 B/A belongs to `76501822`. The 120-second provider readiness cause remains unproven. The federation Studio and sign-in manual check was still open at that closeout. See the [integrated review](#human-accessibility-record). The operator packet has no UI. The pre-commit ignore check now clears repository-local Git variables inside its temporary lookup. `lint-tooling.test.ts` runs the actual hook with an absolute Git directory and checks unchanged configuration and both file decisions. |

## P03-10 decision register

These numbers refer to the [original register](phase-03-delivery-log.md#p03-10--owed-adr-amendments-and-maintainer-decisions-2026-11-23).
[ADR-0111](../decisions/0111-closure-job-eligibility-and-erasure-receipts.md)
and the dated amendments to ADR-0106–0108 govern the transaction,
grant, ticket and receipt rows. The named tests identify source coverage. The integrated hosted pair and
C20 human acceptance are recorded separately. [Phase 11 Data Operations](phase-11-production-hardening.md#data-operations)
owns the retention and offboarding work marked below.

| Items | Disposition and evidence |
|---|---|
| 1, 5, 8, 25 | `DataRequestStorageTests` and `AccountClosureStorageTests` check the [storage grants](../standards/05-database.md#account-closure-storage), including the app’s request and artifact update columns. Inserts require fences and request deletion is refused. Platform may update `last_refusal`. The guard stamps the system actor, while Audit metadata identifies the operator. The app may only cancel a scheduled closure. |
| 2, 26 | `DataRequestStorageTests` checks the five artifact columns granted for inspection. `DataRequestOperatorOperationsTests` verifies metadata-only pages joined to their requests. |
| 3, 19 | `DataRequestFailureReconciler` and `DataRequestHttpTests.Mutations.cs` distinguish displayed failure from the stored `execution_failed` transition at refiling. Operator inspection reads only. `DataErasureExecutionTests` covers the due erasure case. |
| 4, 6, 17 | [ADR-0109](../decisions/0109-subject-data-request-scope-and-recovery.md#bundle-and-invitation-evidence) replaces the former group limit on personal exports. `DataExportExecutionTests.SubjectRows.cs` covers signed tenant and sentinel selection, 4,096/4,097 Memberships and recorded truncation at 512 KiB with a 1 MiB bundle. `DataExportBundleBuilderTests` covers the 8 MiB Audit allowance and its reduction to half a smaller bundle ceiling. `DataExportParticipantTests` covers exact administrator reach. The separate `AuditUserDataParticipant.MetadataScanWindow` limits each keyed branch to 500,000 rows. Metadata counts beyond that window are lower bounds. |
| 7, 16 | `DataExportDownloadService`, `DataRequestServiceTests` and `DataRequestHttpTests.Batches.cs` cover session binding, three open tickets per binding and twenty total per artifact. A ticket permits any valid start until a successful range reaches the last chunk. Each batch is consecutive. Only the relay imposes sequential order across reads. |
| 9, 11, 33, 57 | `OwnDataRequestScopeTests` and `DataRequestHttpTests` cover retained discovery, a Membership snapshot for filing, and subject-only revocation including replay. [Retained entry](../standards/05-database.md#retained-own-data-request-scope) has eleven HTTP paths in `OwnDataRequestOperation`, including closure, label and batch. The list supplies receipts. Keyed operations are 30, 31, 34, 35 and 37. |
| 10 | [ADR-0106 Amendment 2](../decisions/0106-subject-data-requests-authority-and-status.md#amendment-2--export-hold-decision-and-retained-execution-2026-12-12) keeps export `fulfilling` inside one transaction. `DataExportExecutionTests.Fence.cs` exercises clearing and intervening holds, cancellation and retry. Phase 09 owns the first domain hold source. |
| 12 | [Step 2 review](phase-03-delivery-log.md#p03-11-step-2--review-round-2-and-recovery-closeout-2026-12-12) replaces the four historical checks with transaction-local Role and Tenant insertion receipts. `CreationTransactionWitnessTests` separates equal low bits across epochs using the app role. |
| 13, 58 | Both entry modes require an Active binding. `RetainedDataRequestAdmission` rechecks the admitted witness. For filing, the INSERT guard independently checks the subject under the User fence. `DataRequestServiceStorageTests` and `DataRequestHttpTests.RetainedEntry.cs` cover refusal after Begin and at entry. |
| 14, 46 | `DataExportExecutionTests` and `PostgresDataExportArtifactStore` distinguish unreadability at expiry from chunk removal. There is no intermediate expired-state writer today. A failed scheduled purge appears in [inspection](../runbooks/data-export.md#an-expired-artifact-whose-purge-died). Phase 11 owns purge recovery. |
| 15 | `DataRequestService.CheckCreationAsync`, `DataRequestHttpTests.Administration.cs` and `DataRequestServiceTests` prevent administrator replacement of a readable file regardless of origin. The subject may replace it. |
| 18, 40 | `DataExportTelemetryTests`, `DataExportArtifactStoreTests` and `PlatformOperatorHttpTests` cover download, purge and operator outcomes. Custody event 3193 logs Critical once per tracked pair then Warning. `DataExportJobHandlers` logs failed purge attempts under 7507. |
| 20, 43 | The rebuild warning concerns disposable databases on unreleased intermediate migrations. `MigrationRollbackTests` checks the shipped forward-only guards and preserved state on refusal. |
| 21, 38, 48 | [ADR-0108 Amendment 1](../decisions/0108-privileged-audit-redaction.md#amendment-1--confine-actor-field-redaction-to-the-subject-2026-12-11), `AuditRedactionCanaryTests` and `DataErasureExecutionTests.Redaction.cs` preserve other actors' details and replace matching values at declared pointers. Instance IDs in change paths survive as pseudonymous links outside the entity count. |
| 22, 29, 42 | `DataErasureJobHandlers` runs participants and retained counts in one job transaction under the exclusive tenant fence. Only Identity writes participant data. `DataErasureExecutionTests` checks rollback, retry and serialization. Contending identity writes can return 503. `DataRequestOperatorOperations.CompleteCoreAsync` builds the privileged plan from the locked request for Audit to execute. |
| 23, 24 | The precedent is [ADR-0103 Decision item 1](../decisions/0103-operator-recovery-of-asynchronous-work.md#decision). `TenancyAuditCatalogSource` registers `platform.data_request.inspect` and `audit.redaction.apply`. `DataRequestOperatorOperationsTests` checks the entry and completion rows. |
| 27, 31, 67 | [Reading the result](../runbooks/data-erasure.md#reading-the-result) links the class retention targets. Receipts carry partial counts without a per-class target field. Transport, execution, idempotency, external copies and invitation envelopes lack subject counts. `PostgresIdempotencyStoreTests` covers key expiry and reuse. The 24-hour window gives no deletion guarantee. Phase 11 owns reconciliation and purge. |
| 28, 50 | `AuditRedactionAggregate` and `AuditRedactionPlanTests` check tenant detail through 200 tenants and totals at 201. `RetainedInGroup`, `DataRequestOperatorOperationsTests` and `AccountClosureFinalizeTests.Coverage.cs` distinguish refreshed exact-group Audit counts on erasure receipts from the whole operator report, including unscoped counts where applicable. |
| 30, 44 | `DataErasureGuardTests` requires a matching snapshot for the Revoked-parent clearing exception. Current profiles clear before revocation. `AccountClosureStorageTests.FanOut.cs` admits only a Closing subject's fan-out erasure directly into `fulfilling`. |
| 32 | [ADR-0010 Amendment 6](../decisions/0010-cross-module-communication.md#amendment-6--foundation-port-registrations-are-not-module-to-module-communication-2026-11-22), `UserReferenceLocatorCensusTests` and `UserDataParticipantCensusTests` cover registrations and prohibit cross-module implementation references. |
| 34 | [ADR-0106 Amendment 1](../decisions/0106-subject-data-requests-authority-and-status.md#amendment-1--recheck-membership-before-administrator-erasure-2026-12-11) and `DataErasureExecutionTests.Coverage.cs` block an administrator erasure before participants on Active or Suspended readmission. |
| 35, 51 | `native-data-request-http.test.ts`, `admin-data-requests.test.tsx` and the English and Turkish catalogues cover filing, action and download refusals. A temporary ticket limit and final exhaustion have distinct recovery messages. |
| 36 | `DataRequestOperatorOperationsTests` rejects standalone completion of a closure fan-out. `AccountClosureStorageTests` and `AccountClosureFinalizeTests` cover the privileged transition in Finalize. |
| 37, 55, 64 | [One-time redaction](../runbooks/data-erasure.md#how-long-it-takes) covers pre-existing rows. Concurrent or later records, including refusal records, can retain references. Contention can require a 503 retry. [Closure limits](../runbooks/account-closure.md#what-is-not-here) include platform-only evidence where no group request exists. `DataRequestHttpTests.Closure.cs` excludes closure records from administration. The group's fan-out erasure can still disclose that closure began. |
| 39, 49, 54, 62 | `AuditRedactionExecutor`, `AuditRedactionCanaryTests` and `ClosureAuditRedactionTests` pin descending key ranges, a 100,000-row cut or 64 MiB of decompressed in-scope payload including the crossing row, set lookup from 128 spellings and row-only sentinel batches. Stored-byte estimates are superseded. Abort before commit requires a fresh attempt. |
| 41 | `DataErasureExecutionTests.Coverage.cs` exercises multi-page invitation revocation. The individual invitation rows retain the outcome even when [Audit capture](../decisions/0044-audit-write-path.md) elides oversized changes. |
| 45 | `DataSubjectRequest` and `DataRequestStorageControlTests` bind the 24 hours to creation, with a transaction-time stamp check and database-clock execution guards. Time spent before commit can shorten the visible window. Closure cancellation remains available until Begin. |
| 47 | `DataExportExecutionTests.Sections.cs` and [ADR-0109](../decisions/0109-subject-data-request-scope-and-recovery.md#bundle-and-invitation-evidence) require durable issuer or acceptor attribution. Email alone cannot establish a recipient, even when an earlier offer to that mailbox was accepted. |
| 52 | `DataErasureReplayFloorTests` exercises actual replay after tenant erasure and closure. The [runbook](../runbooks/data-erasure.md#erasure-never-resets-replay) preserves the replay floor alongside [Audit Coverage](../standards/18-audit-coverage.md) and [Identity](../modules/identity/README.md). The later ticket and batching controls above replace preliminary estimates. |
| 53 | [Daily inspection](../runbooks/data-erasure.md#when-to-look) covers the 30-day target. Phase 11 owns the backlog gauge and alerts. |
| 56 | `DataRequestHttpTests.Batches.cs` checks the audited exact-group `IRetainedOrganizationLabelReader` path. [ADR-0110](../decisions/0110-bounded-export-download-and-retained-continuation.md#retained-organization-label) retains legacy discovery and localized fallback. |
| 59 | [ADR-0111](../decisions/0111-closure-job-eligibility-and-erasure-receipts.md) orders both jobs with Begin. [Invitation preparation](../../backend/tests/LearnStack.Tests.Integration/Database/InvitationSmtpRuntimeTests.Closure.cs) covers both clock skews, an admitted plan that may still finish and a later refusal. [Export execution](../../backend/tests/LearnStack.Tests.Integration/Database/DataExportExecutionTests.Closure.cs) covers both origins and lock orders, separate rollback evidence and closure before publication. Closing just the requesting administrator preserves the Active subject's export. [Interrupted reads](../../backend/tests/LearnStack.Tests.Integration/Database/DataExportExecutionTests.SignedCancellation.cs) exercise the signed projection. A failed observation aborts. A previous artifact follows its withdrawal path. |
| 60, 72 | `AccountClosureBeginTests.Bounds.cs`, `ClosureFanOutTests` and `AccountClosureFinalizeTests.Fences.cs` cover the 256-group and 256-Membership-per-tenant ceilings, provider preflight, adoption, User-only then full fences and post-provider retry. Only served groups must be ready with covering snapshots. Finalize completes ready unserved erasures and records remaining unserved groups in the [replay receipt](../decisions/0107-data-request-fulfillment-and-account-closure.md#amendment-1--closure-export-withdrawal-and-replay-receipts-2026-12-12). Phase 11 owns residual data and offboarding. |
| 61, 74 | [ADR-0109](../decisions/0109-subject-data-request-scope-and-recovery.md#recovery-and-the-closure-witness), `AccountClosureStorageTests` and `AccountClosureFinalizeTests` bind User moves to the same person's due or fulfilling closure. A scheduled sibling can complete with Finalize but cannot witness the Closed transition. |
| 63 | `KeycloakAccountRemoval.IsProvidersOwnNotFoundAsync`, `KeycloakAccountRemovalTests` and `AccountRemovalProviderTests` require the exact provider error in an uncompressed JSON 404 of at most 256 bytes. Events 7125 and 7126 distinguish refusal and unfinished calls. |
| 65, 70 | [ADR-0110](../decisions/0110-bounded-export-download-and-retained-continuation.md#download-contract), `DataRequestHttpTests.Batches.cs`, `TenantBffSessionTests.Download.cs` and `bff-data-requests-browser.mjs` cover legacy reads, bounded batches, Chromium interruption and 64 MiB restart, personal and Studio paths. Shared quotas and [ingress limits](../runbooks/data-export.md#capacity) remain. This is automated browser evidence only. |
| 66 | [Retained activity](../standards/07-frontend-architecture.md#retained-activity-and-interactive-re-entry), `retained-activity-html.test.ts` and `retained-continuation.test.ts` cover untimed preparation and fresh interactive entry. Each authorization lasts at most five minutes. `/account/data` uses Accept-Language and fixed neutral styling. The [human record](#human-accessibility-record) gives the scope of the maintainer’s reported result. |
| 68, 71 | `IdentityAdministrationReadTests` and `data-request-administration.test.ts` cover [exact revoked-target verification](../standards/07-frontend-architecture.md#subject-data-requests) using only ID, status and time. The existing Studio query remains. The scope excludes a revoked directory, personal profile and member filter. The member page spends one extra permit on the group list, with the audit row checked by `TenantBffSessionTests.Pages.cs`. |
| 69 | The [local setup skill](../../.claude/skills/local-dev-setup/SKILL.md) covers the account-removal credential and [rotation](../runbooks/account-removal-client.md#rotate-it). Turkish `auth.json` uses `rıza`. `html.test.ts` checks that a missing account gets neither personal link. |
| 73 | [ADR-0109](../decisions/0109-subject-data-request-scope-and-recovery.md#recovery-and-the-closure-witness) confines closure redaction to Membership tenants and the sentinel. Actor details in never-member tenants survive. Phase 11 owns that retention review. |
| 75 | `ClosureLimits` and `ck_users_subject_lifecycle` make the larger defensive bound and empty Active subject unreachable. `ProviderEventSubjectStatusDdl` relies on READ COMMITTED. A wait behind Finalize can time out and dead-letter a delivery. Platform connection diagnostics still depend on safe deployment settings. There is no alternate-isolation or production logging qualification here. |
| 76 | `data-request-html.test.ts` and `admin-data-requests.test.tsx` check notices against observed receipt state. The query selects navigation only. Items 68 and 69 cover the target and terminology. |

## Phase exit conditions

| [Condition](phase-03-identity-admin.md#phase-exit-decision) | Evidence and remaining boundary |
|---|---|
| All deliverables, criteria and decisions | D01–D16 and C01–C21 above. [G17](phase-03-delivery-log.md#p03-11-maintainer-review-and-acceptance-2026-12-12) requires the integrated CI and human receipts. G20 triggers at the first change to assignable keys or grant size. |
| Separate tenant attributes | C02 and C07. [TenantBffSessionTests](../../backend/tests/LearnStack.Tests.Integration/TenancyIdentity/TenantBffSessionTests.TwoTenants.cs) reads both known profile IDs in each scope as `learnstack_app`. A raw query with no tenant predicate sees just the local profile before and after erasure. The same-tenant branch and null-group controls remain. |
| Erasure and continuing access | C18. English loses the membership and its profile values. Yoga retains them, refreshes independently and admits a new login. Administrator contracts lack global closure. The real closure route and membership checks reject the unauthorized caller. |
| Redaction and durable copies | C17–C19 and the [decision register](#p03-10-decision-register). Linkable identifiers remain, including immutable references, recovery evidence and delayed or unscoped actor rows. No physical purge or anonymization claim. |
| Mandatory PII category | C09–C10. Definition validation and mapped values drive treatment. Unclassified or invalid definitions refuse. Expanded editors belong to [Phase 06](phase-06-renderer-admin-studio.md). |
| Authorization and audit | C03–C06, C14 and C19. The modified production endpoint, direct application call and real operation audit prove distinct boundaries. |
| Analyzer escalation | C21. Both descriptors and release metadata are Error. No warning exemption remains. The solution builds in CI-style Release. |
| Inactive gateway | C21. Explicit v1, no Hub key, no active OIDC. Public allowlisting, lint and activation stay with [Phase 11](phase-11-production-hardening.md). |
| Catalogue in CI | The [hosted pair](#hosted-qualification) verifies the complete discovered population and the actual assignments for both layouts. |

## Human accessibility record

Carry the [P03-3 deferral](phase-03-delivery-log.md#p03-3-maintainer-approved-manual-deferral-and-step-10-continuation-2026-10-30),
[P03-4 earlier acceptance](phase-03-delivery-log.md#p03-4-maintainer-manual-accessibility-acceptance-2026-11-05)
and [P03-5 closeout](phase-03-delivery-log.md#p03-5-merge-and-delivery-closeout-2026-11-11)
on their original sources only. The earlier federation review added no
human evidence. P03-9 introduced no UI.

Chromium 156.0.8078.4 rendered the built public preparation document
from `592441a5` with JavaScript disabled, no credential, no form and no
personal record. The [English view at 1,000 pixels](../assets/p03-11/activity-en.png)
and [Turkish view at 320 pixels](../assets/p03-11/activity-tr.png) show the first
disclosure opened with Tab and Enter. The automated check observed visible
keyboard focus and no horizontal overflow. This checks document rendering
only. The native HTTPS journey has separate evidence.

**Maintainer acceptance, 12 December 2026.** The maintainer reported a
successful human check and confirmed completion in Brave. The initial
checklist for `57bb498f` covered English and Turkish, keyboard, screen
reader, focus, form errors, contrast, zoom, narrow reflow, expiry, 429 and
503 recovery across the journeys below. The updated Studio invitation
advice at `592441a5` was included in the follow-up before confirmation.
The result applies to the checklist as a whole. No browser version,
assistive technology name, specific tenant or role, measurements or
per-screen findings were supplied. No full WCAG conformance is claimed.

| Journeys | Checklist supplied for human review |
|---|---|
| Entry, profile, switching | Start without a membership, move through profile editing and switch context. Confirm the selected scope remains clear. |
| Studio members, roles and settings | Navigate, edit, handle a conflict and review a denied change. |
| Invitation and federation | Recover from a stale invitation, resend, review the advice for a confirmed failure and accept. Check sign-in and broker management. |
| Custom fields and consent | Check required choices, labels, validation, notice reading and renewal. |
| Personal data and retained entry | Prepare without a timer, hear the expiry warning, continue with fresh sign-in and recover from a failed download. |
| Studio data requests | Identify the correct revoked membership and group, confirm the action and read the observed result. |

## Hosted qualification

On 12 December the collaborators list showed one write-capable user.
The second-contributor documentation trigger remains inactive. The seven
required checks on `main` are backend, frontend, secret scan, meta, backend
integration, OpenAPI diff and public demo with Lighthouse. No protection,
assignment algorithm or timeout was changed.

[PR #49](https://github.com/HodeTech/LearnStack/pull/49) ran the complete workflow
twice while open. The source includes the [bootstrap](phase-03-delivery-log.md#p03-11-pr-49--native-postgresql-setup-2026-12-12),
[migration](phase-03-delivery-log.md#p03-11-pr-49--storage-and-migration-controls-2026-12-12)
and [seeder controls](phase-03-delivery-log.md#p03-11-pr-49--cold-seeder-observation-and-migration-diagnostics-2026-12-12).
The first two runs retain their original failures.

| Git object | Commit | Tree |
|---|---|---|
| Base, `main` | `be82bf19df52d9a8c4f1c1e0dbbd3bd4e3c81ace` | `c2320b7641c1d0dd81f874b0e1201591f2b7e9fa` |
| Head, `development` | `bd84e3403e4a3685356182160400b7974ca7dfce` | `1458a76d89dd266c36a55cb7468141e772f7573f` |
| Tested merge, parents in the order above | `f0c44fece91dd95db82de11b3ca40f4b07480401` | `1458a76d89dd266c36a55cb7468141e772f7573f` |

| Full attempt | Results | Original ZIPs | Native execution / cleanup | Native peak bytes, cgroup / VM | Slowest producer execution |
|---|---|---|---|---|---|
| [A, attempt 1](https://github.com/HodeTech/LearnStack/actions/runs/48999904977/attempts/1) | 27/27 jobs, 7/7 required | 25, 57,801,484 bytes | 251.200 s / 10.547 s | 595,419,136 / 1,739,595,776 | 1,948.8 s |
| [B, attempt 2](https://github.com/HodeTech/LearnStack/actions/runs/48999904977/attempts/2) | 27/27 jobs, 7/7 required | 25, 57,806,761 bytes | 269.006 s / 10.665 s | 626,163,712 / 1,793,839,104 | 1,862.8 s |

The seven strict checks matched GitHub Actions app 15368 and the jobs of
each attempt. The original producer archives, both aggregates, OpenAPI,
Leakwatch and demo archives were retained with API IDs, SHA-256 digests
and byte counts. Verification included ZIP entry CRCs, inner result hashes,
job and attempt identity, the complete discovery set and each assigned
case ID, name and assembly against the actual passed receipts. All 20
producers completed their own work and cleanup without forced cleanup.
Native receipts show positive preflight and final image inventories,
zero core limits and no remaining owned Docker resources.

Each attempt passed 11,340 backend cases with zero skips. The 6,653
non-Docker cases include 5,168 Unit, 734 Architecture, 16 Contract and
735 Integration. The other 4,687 are 4,656 ordinary Docker cases and
31 native cases. The manifest and plan match across both attempts.

| Digest | SHA-256 |
|---|---|
| Manifest | `6401f296a673369cc0469f9f6ca3946474cb251251e32f0b73caf1b53e1de5dd` |
| Plan | `959d02292835df9ca60188d5f5d7114cc1fa6e4f146bc8fd646f15f6c1a34c7f` |
| A assignment | `101683cea974b55f41ef8fa3d4a1da7ae835951f03220a13f5acab243f054d93` |
| B assignment | `78c675cbaabf23c7125623033b70e9638f735a60073ea5262c4719285e6bb4fd` |

Grouping changed across 427 Architecture and 2,344 ordinary methods.
The 2,312 methods from the shared fixture inventory also changed groups.
In `OutboxDispatchMigrationTests`, the invalid legacy identity and state
constraint methods shared ordinary shard 9 in A and ran in 8 and 10 in B.
Both expired-lease variants passed in both attempts. The earlier
`invalid_state` cause remains unconfirmed. The two seeder contenders
passed on ordinary shard 0 in A and 4 in B.

Toolchain receipts match, including .NET SDK 10.0.405, VSTest
18.7.1-hotfix-26570-119 and xUnit adapter 2.8.2.0. Both attempts used
four-CPU Ubuntu 24 image 20261129.29.1. Individual jobs varied between
AWS kernel 7.0.0-1018-aws and Azure kernel 7.0.0-1020-azure.

Both [frontend A](https://github.com/HodeTech/LearnStack/actions/runs/48999904977/job/150713884081)
and [frontend B](https://github.com/HodeTech/LearnStack/actions/runs/48999904977/job/150729281921)
passed 5,091 web tests in 145 files and 295 SDK tests in 15 files.
The OpenAPI comparisons used the base and head above, verified the two
specification digests and passed the 60 fixtures and policy check.
Both secret scans reported zero results. Each
[demo A](https://github.com/HodeTech/LearnStack/actions/runs/48999904977/job/150713883673)
and [demo B](https://github.com/HodeTech/LearnStack/actions/runs/48999904977/job/150729282029)
receipt verified 27 JSON and HTML report pairs for nine URLs and clean
shutdown. Lighthouse 13.5.0, Playwright 1.64.0 and Chromium revision
1248 produced minimum performance scores of 0.94 and 0.98 respectively
and a minimum automated accessibility score of 1.00 in both attempts.

The [documentation closeout](phase-03-delivery-log.md#p03-11-pr-49--integrated-qualification-2026-12-12)
identifies the three roadmap files changed between the qualified pair and
the final PR head. [Run 49010031150, attempt 1](https://github.com/HodeTech/LearnStack/actions/runs/49010031150/attempts/1)
passed all 27 jobs and seven required checks on `c628af49` in layout A.
It retained the same manifest, plan and 11,340 backend cases, with 5,091 web
and 295 SDK cases. All 25 original archives (57,808,292 bytes) passed SHA-256
and entry CRC verification. This separate run checks the final tree.
The A/B pair remains attributed to `bd84e340`.
