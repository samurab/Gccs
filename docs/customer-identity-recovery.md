# Customer identity recovery for one existing Owner

**Implemented locally, disabled by default.** This is an API workflow for a preverified legacy workforce Owner of a single active No-CUI workspace. No browser wizard, account provisioning, invitation, membership change or evidence activation is included. Existing sign-ins keep their current behavior when the configuration is absent.

## Before considering a recovery

1. Independently verify control of the legacy workforce account and the intended customer account. Establish that the workforce directory and object ID belong to the original active Owner. Match the original object ID to the existing FeDril user ID and confirm exactly one membership. Stop for a missing identity, ambiguous ownership, another membership, an existing FeDril account for the new ID, or another active link.
2. Verify an independent operator with the workforce `Gccs.PlatformOperator` role. Verify the two people out of band. Distinct object IDs alone cannot establish separate humans. Use organizational access controls for MFA. Token issue time alone does not prove an interactive sign-in or MFA.
3. Obtain separate change approval before creating an external identity, changing configuration or deploying. Rehearse the additive migration and confirm backup recovery, both JWT authorities, audiences, scopes and actual claim formats in isolation. Restrict access to configuration, logs and the journal. Never put tokens or real identifiers in source, tickets or test fixtures.
4. Use one consistent set of approved cases across API replicas. Apply the migration before enabling a case. No development authentication or membership bypass is supported. Use a PostgreSQL database with the existing transaction and audit writer. The application reads and inserts journal events. Do not grant journal update or delete access for this workflow.

## Server configuration

Use an array at `Authentication:IdentityLinks`. Omit it for normal operation. Use consecutive array indices beginning at zero. A malformed case blocks startup so its subject reservation cannot silently disappear. Each entry needs these GUID fields from trusted records.

| Field | Meaning |
| --- | --- |
| CaseId | New unique recovery case identifier |
| TenantId | FeDril contractor workspace |
| WorkforceDirectoryId | Original workforce directory |
| OwnerId | Original workforce object ID and existing FeDril user ID |
| CustomerDirectoryId | Customer directory |
| CustomerId | Separately verified customer object ID |
| ReviewerId | Independent workforce operator object ID |

The case reserves the two subject IDs. The configured customer cannot use regular tenant routes until approved. A customer token carrying the legacy Owner ID is rejected. Keep the tuple fixed. A different case requires a new case ID. An approval alone cannot resolve a user without the matching server configuration.

## Synthetic exercise and decision sequence

In an isolated test environment, use authenticated API clients with separate sessions. All four routes use POST with JSON body `{"caseId":"<case GUID>"}`. No client-supplied role, email or target user selects the account. Omit the tenant header for these decisions or use the exact case workspace. Use access tokens issued in the last 15 minutes. Recovery enforces the token start and expiry times without a clock-skew allowance. Complete confirmation and approval within 30 minutes of the request.

| Order | Caller and delegated scope | Path | Expected effect |
| --- | --- | --- | --- |
| 1 | Original workforce Owner, `access_as_user` | `/api/platform/identity-links/request` | Records the request and original membership |
| 2 | Pinned customer, `access_as_customer` | `/api/me/identity-links/confirm` | Records proof under the customer object ID. The customer email claim must also match the existing address |
| 3 | Pinned workforce operator, `access_as_user` | `/api/platform/identity-links/approve` | Approves the exact case after independent review |
| 4 | Original workforce Owner or pinned operator, `access_as_user` | `/api/platform/identity-links/revoke` | Ends pending or approved access, including after eligibility changes |

Each accepted step returns 204 and appends a journal event and an audit event in one transaction. Authentication failure can return 401. An unavailable or out-of-sequence decision returns 404. After an uncertain response, reconcile the case history before taking further action. Repeated steps cannot append duplicate events.

After step 3, obtain a customer token issued strictly after approval. Check the original workspace, existing Owner permissions and prior audit authors. Verify denial for another tenant and for invitation acceptance. Customer requests retain the original Microsoft object claim while FeDril resolves its internal user ID to the existing Owner. Ordinary membership, permission and subscription checks still apply. Changes to eligibility can block resolution. Revoke explicitly for permanent termination.

## Journal protection

Use the prepared release bundle or guarded application migration path. Both install and verify the statement trigger in `infra/database/identity-link-protections.sql`. A bare EF migration creates the table only. Recovery checks for the enabled protection before accepting a case or resolving linked access. A missing trigger blocks eligibility. Revocation still bypasses eligibility checks on a running instance. Investigate any unexpected change to the trigger or its function and compare the journal with retained audits before resuming recovery.

## Recovery and rollback

Use step 4 to revoke before removing a case. Verify denial with the previously successful customer token and retain both journals. In-flight requests may already have passed authentication. Coordinate a pause for urgent revocation. Removing configuration alone leaves approved decisions on disk and restoring it could restore access. Never edit the user primary key or backdate audit actors. Retain the additive table and migration record. Earlier migration inventories can reject the new history, so use a compatible forward build for application rollback.

Local verification uses `IdentityLinkTests` and `MigrationDriftGuardTests` with `GCCS_TEST_POSTGRES_CONNECTION` pointing only at an isolated PostgreSQL test service. The integration tests use a local signing key and synthetic issuer metadata. They do not verify Microsoft sign-in, real customer identity creation or production access.
