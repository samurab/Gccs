# Customer-held evidence operating procedure

**Implemented, disabled by default.** Internal No-CUI workflow. No activation, deployment, customer contact or production migration is authorized by this document. **Do not claim** document viewing, verified customer access, certification, compliance, readiness credit or an assessment boundary determination.

## Boundary and operators

The contractor approves the parent context and combined metadata, including whether the opaque code itself is eligible. Exclude CUI, FCI, restricted information, protection data, credentials, customer documents, titles, paths, file URLs, version labels, findings and approval records. Do not paste them into FeDril, logs, tickets or screenshots. Retain raw approvals and version mappings in the contractor environment. No uploads, customer API connection, resolver or automated transfer are part of this flow.

FeDril maintains the application, tenant controls, configuration validation, audit, shutdown and release process. The contractor controls users, devices, permissions, publishing, mapping, retention, repository logs and destination review. It can operate alone. An optional service provider may help inside the customer environment under explicit customer authority. There is no delegated FeDril workflow here. Do not grant contractor roles to circumvent missing expiring delegation.

## Access and lifecycle

See [OpenAPI](api/openapi.yaml) and [database model](database-models.md). All routes use the authenticated tenant, active user and active contractor membership on an active or trialing NoCui tenant. Require ViewContracts, ViewObligations and ViewEvidence, the current No-CUI acknowledgement, applicable data-handling notice, an active contract explicitly marked `NoFciOrCui`, nonremoved clause, published obligation and current policy for that exact association. Owner, Admin, Compliance Manager and Contributor are the supported contractor roles. Neither Advisor nor Auditor qualifies.

| Action | Additional authority and effect |
| --- | --- |
| GET collection under contract-obligations/{contractClauseId}/{obligationId}/external-references | Summary, revision, freshness, server capabilities and eligible candidates for managers. No code or target. |
| POST collection | ManageEvidence assigns two distinct active members by membership ID. Send a new request UUID and current policy binding. Reload after ambiguous failures before creating again. Duplicate IDs conflict. |
| POST reveal-code | Only assigned custodian during setup or reconfirmation, or assigned reviewer while review is available. Returns the private code after audit. |
| POST prepare-portal | Same stage and actor restrictions plus ApprovedPortal. Returns only the static URL and a deadline of at most 30 seconds. |
| POST confirm-mapping | Assigned custodian with ManageEvidence confirms one exact retained version. |
| POST review | Assigned reviewer with ApproveEvidence records Reviewed with a future UTC calendar date, NeedsAttention to suspend and remap, or UnableToReview to retry without credit. Due dates become overdue at the start of that UTC date. |
| POST retire | ManageEvidence permanently closes the reference, including when an assignee leaves. History remains. |

Commands use /api/external-references/{internalId}/ and the current revision and policy binding. Never use the lookup code as a route key. Only the review command accepts an outcome and optional due date. Internal storage also records scope, assignments, immutable identifiers, lifecycle, actors and UTC timestamps. No generic evidence, report, search, AI, notification, score or obligation update is requested. Every feature business event records the current tenant policy revision. A Reviewed event preserves its UTC due date even after remapping or retirement. A successful prepare event records preparation only. Audit failure withholds disclosure and rolls back the transaction. Reload after a conflict or lost response. A new version always needs a new code.

## Controlled configuration

A separately authorized operator provisions the initial scope, global settings and changes of method or authorized host by appending records to gccs.external_reference_policies on the shared primary under change control. Separate operator insert privileges from the runtime role. Verify under the actual runtime role that it can read policies and acquire the required SHARE table lock. A SELECT-only grant was insufficient for that lock on PostgreSQL 18. Verify separately that the runtime cannot append policies or change the protection functions or triggers. Owner-based local tests do not establish production grants. Do not broaden access to resolve a failed check. Never grant customer database access. Serialize operator changes, verify the expected last sequence and approval independently, and inspect the result on every instance. Never edit old rows. Missing, malformed or expired settings deny use. A database failure cannot authorize an action.

A null tenant_id is global. Only the exact payload Enabled opens the global switch. Disabled closes it. Each global change invalidates **every** older tenant setting. A tenant row uses the exact tenant UUID and a strict JSON payload. Its revision equals the number of rows for that tenant including this row, invalid rows and stops. Each enabled change needs a fresh sanitized approval ID. One exact clause/obligation pair per tenant is supported at a time. Changing scope makes earlier parents unavailable until freshly authorized. No implicit fallback. The sequence and full payload bind decisions even if settings are restored. Reconfirm then review again after a change.

### Customer-held evidence administration

**Implemented locally for both methods, disabled by default.** In Settings, an Owner or Admin selects **Check authorization**. The API requires an active contractor membership with ManageUsers and the evidence read permissions. It rechecks the real membership even in development. Selecting Owner in the development role picker does not confer an Owner membership.

1. Check the method, revision, UTC expiry and count of references requiring reconfirmation. The portal indicator confirms a validated configuration only. The optional Method 2 configuration panel displays the authorized landing page. FeDril does not test customer access. An in-panel reminder appears on refresh within seven days of expiry. The optional renewal notification worker is described below.
2. The API and PostgreSQL permit requests and approvals starting exactly 168 hours before expiration. Before then the screen displays the opening time. Choose **Request 30-day renewal** and confirm. The proposed expiry is the later of the current expiry or request time, plus 30 days. Expired scopes can be renewed only if the current notice, parent, method, transfer approval, global authorization and all other eligibility checks still pass. Requesting changes no policy.
3. A different active Owner or Admin in the same tenant checks the proposal from their own session, independently verifies the unchanged scope and contractor approval, then confirms **Approve renewal** within 24 hours. Both users must still qualify. An expired proposal can be replaced. A policy change supersedes outstanding requests. On a conflict or uncertain response, refresh and inspect the history before acting.
4. To withdraw before the decision deadline, the requester uses **Withdraw request** then **Confirm · Withdraw request**. The server checks the same active membership, policy binding and request ID. A withdrawal leaves expiration, revision and previous decisions intact. A pre-upgrade early request stays visible until withdrawal or timeout and cannot be approved early. Selecting **Cancel** only dismisses a confirmation.
5. On approval, look for **Renewal approved** and the new expiry. Verify that the new revision preserves the method, exact obligation, requirements and destination. Existing eligible references require custodian reconfirmation and another independent review. Earlier records remain intact. Check the last 20 administration events and actor names in Settings and the associated actor events in the audit log. Operator changes made outside this workflow are separate from this event list.
6. **Suspend integration** appears in a separate row below the renewal actions. Cancel any open confirmation first. Suspension requires confirmation from one administrator. It appends a tenant stop and prevents further use of the pending request. Independently restrict any customer workspace if necessary. Only an authorized operator can restore a suspended policy, change the authorized host, provision the initial scope or operate the global switch. If the screen cannot safely load a policy, use the existing operator shutdown procedure.

**Identity and audit.** The screen shows current display names matched through the tenant membership. Names can change or coincide. Use the underlying immutable actor and membership identifiers in the journal for investigation. The withdrawal journal links to the original request. Each accepted withdrawal records an EvidencePolicyWithdrawn audit event in the same transaction. The administration history excludes reference codes, document locations and portal addresses.

**Installation and rollback.** Keep `EvidenceAdministration:Enabled` false until the schema, protection installer and database role separation are verified. Apply the additive AddEvidencePolicyWithdrawals migration and install the reviewed protections SQL together before enabling the updated API and web client. Run the updated protection installer even if the withdrawal journal already exists. It recognizes the initial and withdrawal-capable policy writers by body digest and checks ownership and privileges before upgrading in place. The updated writer refuses renewal requests and approvals while a portal proposal is pending for the same tenant and policy revision. Suspension remains available for active authorizations. Stop and review an unrecognized installation. Retain both journals and keep administration disabled on application rollback. Older clients cannot interpret withdrawal events. Use separate migration, runtime and policy operator identities. The runtime needs read access to the action and withdrawal journals and explicit execution permission on `gccs.apply_evidence_policy_action(uuid,uuid,bigint,text,uuid)`. Execution is revoked from PUBLIC. Never grant the runtime direct policy or journal inserts, object ownership or the ability to alter guards. Verify both the existing SHARE lock and SHARE ROW EXCLUSIVE mutation lock with the actual role. The application is the trusted identity boundary. The database function accepts identities from that service and must never be exposed to customer connections. Restrict definer ownership to a reviewed database principal with the needed rights. A database owner used for local tests is unsuitable as a live runtime. Verify denial and audit rollback on a separate fixture before operational approval.

Disable administration to stop browser changes. This switch does not suspend existing authorizations. Use the operator stop for that purpose. Preserve the additive schema and journal during application rollback. Never downgrade through the journal migration or change historical rows.

**Testing.** Use a separate empty loopback PostgreSQL database named `evidence_policy_test` for `GCCS_TEST_POLICY_DATABASE`. Its integration test creates synthetic global and tenant policies. Never point it at a UAT database. The existing `GCCS_TEST_POSTGRES_CONNECTION` remains separate. Run the ExternalReference endpoint suite, both frontend evidence suites and the release migration check. Exercise both methods with two independent active administrative memberships, including a pending request, a stale submission, a suspension and verification of unchanged history in the other tenant.

### Method 2 customer portal configuration

**Implemented locally, off by default.** In **Settings → Customer-held evidence administration → Check authorization**, an eligible Owner or Admin can propose the first landing page or replace it within the operator-authorized customer host. Manual lookup has no portal controls. The host is a trust boundary. Verify its ownership independently before provisioning. A matching hostname alone cannot establish ownership, page contents, redirects or permissions.

1. For initial setup, the operator provisions the existing approved tenant, clause, obligation, notice, transfer approval, requirements, unique approval ID, revision and UTC expiration with `mode` set to `PortalSetup`, `enabled` set to false and `approvedHost` set to the reviewed bare GCC High host. Omit origin, page, approvedPage and procedureId. This scope has no evidence access. Existing active ApprovedPortal policies already identify their host. Expired setup needs operator review. A suspended integration cannot use setup to resume.
2. In the portal panel enter the complete neutral HTTPS site page, for example `https://synthetic.sharepoint.us/sites/Lookup/SitePages/Index.aspx`. Use **Validate URL**. This checks the format and authorized host locally. The API revalidates on submission. Never enter file URLs, credentials, reference IDs, evidence details or sensitive names. FeDril stores the neutral landing page as configuration. It makes no network request to that page.
3. Choose **Request portal approval** and confirm. The previous page stays in effect while pending. The requester can withdraw. The deadline is the earlier of 24 hours and scope expiry. Resolve a pending renewal before proposing a page and vice versa. Refresh after conflicts or uncertain submissions.
4. A different eligible administrator checks the in-app notification and opens Settings. Review the exact proposed page against the customer's independently verified configuration and check permissions separately. Choose **Approve portal** or **Reject portal** and confirm. The decision contains only the original binding and request ID. Approval appends a new policy revision with the same expiry, scope and requirements. Reconfirm affected references and review again. Rejection and withdrawal preserve the previous policy. Previously disclosed links may remain visible for up to 30 seconds. Revoke customer-side access separately.
5. Refresh and check administration history. The portal approval alert and optional synthetic email use fixed wording with no destination. Approval and rejection notify the requester. The journal retains the page on the proposal and links the decision to it. Generic audit events exclude URLs. A new policy revision supersedes prior proposals.

**API and installation.** GET `/api/external-references/administration` supplies the optional portal panel. POST beneath it to `portal-request` with binding and url or to `portal-approve`, `portal-reject`, `portal-withdraw` with binding and requestId. Apply migrations through `20261230192000_AddPortalDecisions` before the updated protection installer. Verify journal read access and explicit EXECUTE on `gccs.apply_portal_decision(uuid,uuid,bigint,text,uuid,text)` only for the reviewed runtime role, with no direct writes. Require separate review of definer ownership, grants, backups and deployment. The new switch `EvidenceAdministration:PortalConfigurationEnabled` depends on both administration and notifications being enabled. Keep the same settings on all instances. Email delivery remains separately gated.

**Rollback.** Stop new proposals and resolve pending decisions before disabling the portal switch across all instances. This leaves approved destinations and history in place. For a safety stop suspend the integration separately. Preserve the migration, journal and protection functions. Before rolling back to binaries that cannot parse the new notice kinds, disable evidence notifications and workers. Do not rewrite notice history.

**Focused verification.** Use `ExternalReferencePortalTests.cs` and `EvidenceAdministration.test.tsx` with fresh synthetic fixtures. Check the handoff against the newly approved page and reject a stale binding. Customer site access, authentication, redirect behavior and live email delivery need separate validation.

### Renewal notifications

**Implemented locally for Manual lookup and Approved portal.** Delivery is off by default. The standard tenant notification bell lists current alerts. The Dashboard shows **Evidence renewal awaiting your approval** to an eligible independent approver, including after a message is read. Select **Review in Settings** and **Check authorization**. Verify the tenant, method, requester, scope, proposed expiry and UTC deadline in the authenticated workspace before making any decision. A notification never authorizes a decision. The existing two-person checks still run on submission.

| Event | Eligible recipients |
| --- | --- |
| Within seven days of policy expiry, before expiry and without a pending proposal | Owners and Admins |
| New proposal, 12 hours left, 2 hours left | Other Owners and Admins while both sides remain eligible |
| Approval or proposal timeout | Original requester |
| Withdrawal | Other Owners and Admins |
| Suspension | Owners and Admins |

Eligibility requires a current active tenant membership, active account, No-CUI posture, current acknowledgements and administrative permissions. The worker rechecks the current policy and membership. A stale or resolved decision prompt is suppressed. It sends only the current reminder stage on a delayed pass. Outcome notices are displayed for up to 24 hours on the same policy revision. The dashboard refreshes notification data on focus, on a local decision and each minute while visible. Refresh the authorization itself before acting on another administrator's changes.

**Configuration and recovery**

1. Apply the additive AddEvidenceRenewalNotices migration with the earlier reviewed policy guards. Keep both administration and notifications off during installation. Give the application only the required read, insert and update permissions on gccs.evidence_notices. Keep policy writer and audit safeguards in place.
2. After separate operational approval, the existing EvidenceAdministration:Enabled switch and EvidenceAdministration:NotificationsEnabled together enable the inbox and minute worker on PostgreSQL. Existing eligible pending requests can be picked up on the next scan. An existing authorization needs no new submission. Keep InvitationDelivery:Enabled false for local UAT. The synthetic test injects a memory-only sender.
3. External email also depends on the separately approved InvitationDelivery configuration, an HTTPS FeDril web origin and the recipient's Evidence requests preference. The email contains a fixed event message, applicable UTC time and a Settings link. Names, tenant identifiers, evidence references, portal URLs and documents stay out of the email. Open Settings in the correct tenant to see names and details. Never include evidence in a reply.
4. Notification creation and local cancellation are transactional with the administrative change. The unique per-membership event key and a committed claim prevent competing workers from resending the same email. A message already handed to an external provider cannot be recalled. Sent records provider acceptance. Claimed after an interruption or Unconfirmed after an ambiguous outcome needs operator reconciliation with the provider before any retry. No automatic replay occurs. A suppressed email is not backfilled.
5. Disable notifications to stop new delivery and hide renewal notices. Preserve the table and audit entries during rollback. This setting does not disable the authorization itself. Inspect EvidenceNotification audit entries alongside the administration journal. Provider delivery, bounce handling and live tenant configuration need separate operational validation.

**Regression exercise** — Run ExternalReferenceEndpointTests against the isolated PostgreSQL fixture described above, including Renewal_notifications_are_scoped_durable_and_rechecked. Verify both methods with separate requester and approver sessions. Check the Dashboard and bell, mark an alert read, refresh Settings, and verify that withdrawal, approval, expiry or suspension clears the decision prompt. Confirm that the other tenant cannot read or mark the item. Use only synthetic users and the test sender.

### Operator templates

Disabled templates follow. Replace placeholders only in a separately approved configuration process. The expiry uses UTC with Z. Confirm the current notice version and explicit manual transfer approval. Never add navigation fields to ManualLookup, even null. For ApprovedPortal compare origin and page to independently reviewed approvedHost and approvedPage. Require one lowercase ASCII tenant label and literal safe site/page segments. No alternate ports, query, redirect, fragment, sharing link, encoding or wildcard. Matching fields alone cannot prove independent customer approval.

```json
{
  "tenantId": "<tenant-uuid>", "contractClauseId": "<clause-uuid>", "obligationId": "<catalog-key>",
  "enabled": false, "mode": "ManualLookup", "revision": 1, "expiresAt": "2000-01-01T00:00:00Z",
  "approvalId": "EXAMPLE", "noticeVersion": "no-cui-mvp-v1", "manualTransferApproved": false,
  "procedureId": "EXAMPLE"
}
```

```json
{
  "tenantId": "<tenant-uuid>", "contractClauseId": "<clause-uuid>", "obligationId": "<catalog-key>",
  "enabled": false, "mode": "ApprovedPortal", "revision": 1, "expiresAt": "2000-01-01T00:00:00Z",
  "approvalId": "EXAMPLE", "noticeVersion": "no-cui-mvp-v1", "manualTransferApproved": false,
  "origin": "https://<tenant>.sharepoint.us", "approvedHost": "<tenant>.sharepoint.us",
  "page": "/sites/<site>/SitePages/<page>.aspx", "approvedPage": "/sites/<site>/SitePages/<page>.aspx"
}
```

## Evidence requirements and coverage

**Implemented locally, optional and disabled without an approved policy.** Both methods use the same checklist. The contractor identifies the applicable requirements for this exact tenant, clause and obligation. A qualified reviewer checks their basis and the combined metadata before any operational use. Obligation evidence examples are illustrative. They never populate the checklist automatically. Never encode titles, document identity, findings, locations, customer categories or version information in a policy.

The optional `requirements` member of a reviewed policy is a list like this synthetic example. This fragment cannot enable the workflow.

```json
{
  "requirements": [
    { "code": "Inspection", "minimumReviews": 2 },
    { "code": "Training", "minimumReviews": 1 }
  ]
}
```

Only Inspection, Training, CorrectiveAction, Assessment and ManagementApproval are supported. Each can appear once, with an integer threshold from 1 through 10. Missing requirements leave ordinary reference tracking available with coverage unavailable. An empty, duplicate, unrecognized or malformed list invalidates the policy. If a category is unsuitable for this boundary, omit the configuration and seek review. Do not substitute an inaccurate category.

- A manager selects one or more applicable categories when creating a reference. The assigned custodian confirms the exact retained mapping. A legacy unclassified reference can be classified once during confirmation under a new policy. Prior reviews grant no credit.
- The reviewer explicitly selects the assigned requirements satisfied by that reference when recording Reviewed with a future UTC date. Unselected requirements receive no credit from this reference. Use Needs attention or Unable to review when appropriate. Record details only inside the customer workspace.
- Each category counts distinct references with current, explicit acceptance. It is covered once that count reaches its threshold. The percentage counts covered categories over all applicable categories, rounded down. No configured list means no percentage. Multiple reviews of one reference count at most once. FeDril cannot verify whether distinct references point to distinct documents or versions. The contractor checks that independently.
- Overdue, retired, invalidated, unconfirmed and unsuccessful reviews do not count. Recheck the list after a policy change. When a category is removed, retire and reissue the affected references as an operating procedure. Reintroducing that category can make an unretired assignment eligible for reconfirmation. Assignments are immutable once made. A mistaken assignment or new version needs a replacement reference. Approval changes require a fresh policy revision, reconfirmation and new review.
- Coverage is calculated when the list is read. Policy and review expiry and membership loss do not create synthetic review events. The existing audit captures assignment, review and lifecycle decisions. Historical audit records remain intact. Coverage does not complete obligations or change reporting, readiness or compliance results.

See the [separate synthetic coverage exercise](customer-held-coverage-uat.md).

## Synthetic walkthrough and customer procedure

1. In an isolated fixture, assign two different people from **Obligation detail → Customer-held evidence → Load references**. Select **Add external reference**. The custodian deliberately reveals the reference ID.
2. For ManualLookup, independently open the approved workspace using the customer procedure. For ApprovedPortal, separately prepare the page, inspect the host and explicitly follow the short-lived link. Manually enter the code only inside the workspace. Stop on mismatch, expiry or unexpected redirects. Never use another method as fallback.
3. In the proposed SharePoint GCC High setup the contractor restricts a customer-only index and document library separately. Use ReferenceCode (unique indexed text), EvidenceLocation (internal existing-access link), EvidenceVersion, MappingStatus, Custodian and VerifiedOn. Limit edit rights to custodians, give reviewers only authorized read access, and test library and direct-link denial independently. A view filter is insufficient. Retain prior versions. Match exactly one active code and verify the precise retained version before confirmation. Never repoint an existing mapping. The fixed page may contain a List web part. Customer administrators verify publication rights, authentication redirects and the complete navigation chain.
4. Use the standalone fixture below to distinguish a retained version from the current one. Reject missing, ambiguous, retired and inaccessible entries. The custodian confirms the mapping. The reviewer independently checks it and returns to record only the permitted outcome. No click, return, timeout or successful lookup constitutes review.
5. On a handover, the contractor records named verifiers and times internally. Its access administrator revokes outgoing FeDril membership and tests old sessions. Its repository administrator separately revokes customer permissions and sessions, reviews credentials and tests direct-link denial. The custodian verifies retained versions. A membership role, person or status change or a user status change invalidates affected assignments in PostgreSQL. Reinstatement does not restore them. ReissueRequired permits retirement only. Retire unresolved work, authorize replacements individually and reissue with new codes. Test denial before new grants. Preserve original actors, mappings and decisions. An unchanged procedure requires no software deployment.

## Shutdown and recovery

For an incident, stop the affected tenant by appending a disabled row, or append a global Disabled row. Verify denial on each instance. Restrict the customer page and index separately. Preserve minimal event IDs and times, alert the incident owner through approved channels and review disclosure history. A disclosed code or link cannot be recalled. An already displayed link can remain usable until local expiry or closure if policy changes without a browser signal. Require customer-side access checks on every visit. Verify reverse proxy, browser, telemetry, replay and diagnostic body/query exclusions before any pilot. Never attach sensitive traces. Resume only after fresh approval, revision, mapping confirmation and human review.

**Verify the database target before testing.** The EF design-time factory reads `GCCS_DATABASE` and otherwise selects the local Docker database on port 15432. Setting `ConnectionStrings__GccsDatabase` for the API does not redirect that factory. For isolated verification, generate the migration script offline. Use a separate empty local database, verify the server, database name and data directory in the target session, and apply the script only there. Check the API connection separately before startup.

Apply all seven migrations through approved migration controls in this order.

1. `20261226041831_AddCustomerHeldReferences`
2. `20261226042900_InvalidateRevokedReferenceAssignments`
3. `20261227010000_AddReferenceRequirements`
4. `20261229230000_AddEvidencePolicyActions`
5. `20261230030000_AddEvidencePolicyWithdrawals`
6. `20261230035702_AddEvidenceRenewalNotices`
7. `20261230192000_AddPortalDecisions`

The API runs EF migrations on startup when a database connection is configured. EF adds the requirement columns and check constraint. The protection script installs the assignment guard after migration. The policy reader denies access until the guard is present and enabled. The [standalone protections script](../infra/database/customer-held-reference-protections.sql) installs the triggers and checks their registration in one statement. The first installation invalidates any preexisting nonretired assignments because their revocation history is unknown. Review trigger ownership, SQL privileges and lock impact first. The reader denies access without the readiness function or when a required trigger is missing or disabled. This registration check cannot attest the function bodies or operator permissions.

The staging workflow appends the script to the generated idempotent SQL before packaging and applying it. Production promotion consumes those same migration bytes. Do not authorize policy inserts between schema creation and protection installation. On partial failure keep access disabled, inspect the database under change control and obtain approval for recovery. Never drop history to force a retry. Inspect locks, existing keys, backup and recovery first. Use a disposable database to test upgrade from the previous revision and repeat installation of the complete protection bundle. The administration journal migration is forward-only, even when empty. For populated systems disable, retain schema and history, and use a compatible application rollback or reviewed forward fix. Restrictive foreign keys prevent destructive removal of referenced parents. Investigate blocked maintenance instead of bypassing protections.

## Local acceptance walkthrough

Use the [standalone synthetic index](../tests/fixtures/customer-held-index.html) only with synthetic data in a separate offline window. Keep that window open. Closing or refreshing it clears all mappings. Empty saves and conflicting assignments leave existing entries unchanged. Saving one version preserves the other. Re-enter the same retained ID to change its simulated access. A reset requires a new synthetic mapping exercise.

An open, visible reference panel checks for changes every five seconds and when its window regains focus. Checks pause during requests, disclosures and retirement prompts. A hidden tab closes the panel. Reload references before acting after another operator makes a change. If a creation result is uncertain, reload and inspect the existing entries before submitting again. When both assignees already share a non-retired reference on this obligation, confirm that another item or version needs a separate reference. This UI prompt cannot establish identity of customer-held files.

Use separate browser contexts for each actor. Use synthetic data only. In the obligation-assignment fixture change the test contract posture from `FciOnly` to `NoFciOrCui` at creation. Do not relabel existing records to obtain access. Before enabling either policy verify that both collections deny access. After local opt-in verify a second unapproved parent per tenant remains unavailable.

1. For **Manual lookup**, open Obligations as Alpha Compliance Manager. Find Synthetic-local-alpha, open View details and choose Load references. Check for an empty summary without a destination. Assign Tenant Alpha ComplianceManager and Tenant Alpha TenantAdmin as custodian and reviewer respectively. Add a reference.
2. Show the reference ID. Enter it manually in a disconnected synthetic index against retained version 3.0. Dismiss the code. Check that the attestation is necessary, then confirm the mapping. Reload if the panel closed when hidden.
3. In the Alpha Admin context load the same obligation, reveal the code and independently verify the one active readable mapping. Record Reviewed with a date seven UTC days ahead and reload. Verify no score change.
4. For **Approved customer portal**, use Beta and Synthetic-local-beta with the corresponding Beta actors. Add two references. Check for different codes. Prepare each link separately with Open customer portal. Check that the code disappears, inspect the identical fixed target and dismiss. Check expiry after 31 seconds. Only follow Continue in the intercepted automated test.
5. Independently map the two Beta codes to retained and current versions in an offline index. Confirm each mapping and review as Beta Admin. Exercise UnableToReview for unavailable access and NeedsAttention for an incorrect mapping. Check retry and reconfirmation respectively. Retire a test reference and verify it stays closed after reload.
6. For both methods verify an unassigned operator cannot reveal, prepare, attest or review. Record only case IDs, pass/fail and sanitized observations. Keep the index separate. Never paste codes or links into test records.

## Verification and acceptance

Use a fresh isolated loopback PostgreSQL instance with synthetic data only. For local browser fixtures, apply all pending EF migrations and then run `psql -X -v ON_ERROR_STOP=1 -f infra/database/customer-held-reference-protections.sql` with the disposable database selected through PGHOST, PGPORT, PGUSER and PGDATABASE. Verify `SELECT gccs.external_reference_protections_ready();` returns true before preparing synthetic approvals. The PostgreSQL feature tests install the script in their own test database. Confirm the database and output directories before execution. Set GCCS_TEST_POSTGRES_CONNECTION only for the dedicated PostgreSQL tests. The real browser spec needs two preconfigured local tenants, separate active users and acknowledged notices as described in [the fixture contract](../apps/web/e2e-real/customer-held-evidence.spec.ts). Provide dedicated loopback PLAYWRIGHT_BASE_URL and PLAYWRIGHT_API_URL. Use new Playwright output paths on each run. Never use staging or customer services.

```sh
dotnet build Gccs.slnx
dotnet test tests/Gccs.Api.Tests/Gccs.Api.Tests.csproj --filter 'FullyQualifiedName~ExternalReference'
node --test tests/fixtures/customer-held-index.test.mjs
npm run lint:openapi
npm run lint:web
npm run test:web
npm run build:web
npm run test:e2e -- customer-held-evidence.spec.ts --output "$(mktemp -d)"
FEDRIL_LOCAL_REFERENCE_FIXTURE=1 npm run test:e2e:real -- customer-held-evidence.spec.ts --output "$(mktemp -d)"
```

Evidence references below identify reproducible checks, not retained customer results. Local passes apply only to the specified fixtures. Both means ManualLookup and ApprovedPortal. Live customer validation remains pending for every row.

| Method | Prerequisite and check | Expected | Local observation | Owner | Evidence location | Status |
| --- | --- | --- | --- | --- | --- | --- |
| Both | Active pair, assigned users | Only eligible actor at each stage | API and local Chromium exercised separate actors on two tenants | FeDril | ExternalReferenceEndpointTests | Pass |
| Both | Shared catalog key, different parents | No substitution or cross-tenant access | Composite keys rejected mismatches | FeDril | ExternalReferencePostgresTests | Pass |
| ManualLookup | No destination configured | No portal or outbound traffic | Intercepted browser observed neither | FeDril | e2e/customer-held-evidence.spec.ts | Pass |
| ApprovedPortal | Two synthetic codes | Same fixed page without code or opener | Local interception checked request and headers | FeDril | e2e/customer-held-evidence.spec.ts | Pass |
| Both | Separate mappings for retained and current versions | Exact match only | Synthetic index distinguished both | Contractor custodian | tests/fixtures/customer-held-index.test.mjs | Pass |
| Both | Missing, ambiguous, retired or unreadable mapping | Fail closed | Standalone fixture returned no version | Contractor custodian | tests/fixtures/customer-held-index.test.mjs | Pass |
| Both | Revoked membership and replacement | Old access denied, history retained | Retire and reissue exercised | FeDril | ExternalReferenceEndpointTests | Pass |
| Both | Expired review or adverse outcome | No automatic credit | Lifecycle evaluated due dates and remapping | FeDril | ExternalReferencePolicyTests | Pass |
| Both | Failed audit and concurrent submissions | No disclosure or partial write, one winner | PostgreSQL fault injection and conflict | FeDril | ExternalReferenceEndpointTests | Pass |
| Both | Policy change and shutdown | Old approval cannot revive | Global stop, malformed update and reused revisions denied | FeDril | ExternalReferencePostgresTests | Pass |
| Both | Sensitive markers across all sinks | No code or target outside intentional disclosure | Local checks covered API bodies, audit, logs, reports, evidence search, AI retrieval and browser storage. Gateway and telemetry verification outstanding | FeDril operations | Restricted release evidence | Pending |
| Both | Denied device, account, direct link and revoked sessions | Customer denies access independently | No customer tests | Contractor access administrator | Customer access log | Pending |
| Both | Partner change, retained versions and unresolved assignments | Verify both revocations and replacement authorization | No customer handover | Contractor owner | Customer handover record | Pending |
| ApprovedPortal | Published page and redirect chain | Only approved path and approved authentication | No live navigation | Contractor site administrator | Customer page review | Pending |

Before code merge, verify intended diff, compatible migration, local High checks, no unresolved defects, current reviewed head, approvals, required GitHub checks and deployment effects. A push to main triggers the staging workflow. Do not merge without an authorized deployment path. Pilot activation separately requires contractor acceptance of all live checks, metadata and transfer eligibility, access and retention proof, operator shutdown rehearsal, release approval and explicit activation authority. See [control implications](security-control-implications.md).
