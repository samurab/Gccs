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

## Changing an existing Owner's email during recovery

**Implemented locally, API only and disabled by default.** This variant updates the contact email on the original FeDril user. It links a separately authenticated customer identity. It does not rename a Microsoft account, create a mailbox, transfer workspace ownership or change a subscription.

### Preparation

1. Apply the checks above, including independent verification of control of both mailboxes and the two directory identities. The reviewer must be a different person with the designated workforce operator role. Separate logins controlled by one person are insufficient. Directory administrator permissions alone do not meet the operator check.
2. Verify both identity providers issue an unambiguous email claim in the relevant access tokens. The migration rejects a username fallback. Email is an additional check alongside the pinned directory and object IDs. Do not authorize by email alone.
3. Check for an existing FeDril user or pending invitation using the replacement address across workspaces. Resolve conflicts separately. Avoid new invitations or membership changes during the decision window.
4. Test migration 119, `20270102040000_BindOwnerEmailMigration`, and a rollback build that understands this migration before any live change. The migration adds a nullable field on the protected journal. Existing rows retain a null binding. An earlier build with a shorter migration inventory can reject startup.
5. Only after separate authorization, configure a **new** case in the existing server registry. Supply the seven GUID fields above plus both `OriginalEmail` and `ReplacementEmail` as different lowercase ASCII mailbox addresses. Omit both fields for ordinary recovery. Do not put real addresses in source or client requests. Verify the exact mapping with each participant out of band. Keep the case configuration stable across all replicas.

### Local exercise

Use only synthetic accounts. Send the following JSON for the request, confirmation and approval routes listed above.

```json
{"caseId":"<case GUID>","confirmEmailMigration":true}
```

1. Request as the pinned workforce Owner using the original email. The stored address stays unchanged.
2. Confirm as the pinned customer using the replacement email. Workspace access still fails. The stored address stays unchanged.
3. Independently review and approve as the pinned operator. The operator's email must be a single ASCII mailbox address without whitespace and differ from both addresses regardless of case. Verify the reviewer separately because different addresses can belong to one person. A successful transaction changes the contact email and its update metadata, appends the journal decision and writes the audit event. User and membership IDs, grants, and old audit actors stay intact. Each migration decision has an `owner-email-migration-*` audit event. The journal binds the case to both addresses with a case-specific digest. Treat that digest as sensitive.
4. Sign in again with the customer identity. Verify the original workspace, permissions and history. Check that a stale token, an unrelated workspace and an invitation acceptance fail. The configured link is still needed for future sign-ins.
5. To test revocation, use the existing case-only revoke request. Revocation ends linked access and retains the new contact address. A reversal needs a separately reviewed recovery plan. Removing configuration without revocation can leave a restorable approval on disk.

Approval briefly locks tenant, user, membership and invitation tables against concurrent writes. It declines immediately if a conflicting lock exists. A 404 may also indicate an expired or changed case. Reconcile journal, account and audit status before any retry. Never edit previous decisions or apply a destructive downgrade.

## Single operator with a separately enrolled device

**Implemented locally, disabled by default.** This is a separate same-address procedure for one approved No-CUI Owner case. It has no independent reviewer and cannot change the email or create a membership. It uses a separate journal. The two-person rules above still apply to ordinary cases. A single operator who controls configuration, identities and device enrollment remains a concentration of risk. Keep changes independently observable and restrict who can change the deployed plan.

### Preparation

1. Verify the existing Owner, actual workspace, single active membership, absence of other links or competing invitations and control of the intended address. Verify the separate alert inbox out of band. Address comparisons cannot detect aliases or shared access. Obtain approval for the specific exception and provisioning actions. Verify the external directory and customer object ID through a trusted channel. Do not use a workforce guest invitation as a customer login.
2. Rehearse on synthetic identities in staging. Verify that the workforce API receives the delegated scope, operator role and an Entra-signed multi-factor authentication method claim (amr containing mfa). Check the customer API receives the expected directory, object, delegated scope and unambiguous email. Stop on a missing claim. Never copy bearer tokens into a ticket or chat. A recent token by itself does not establish fresh interactive authentication.
3. Build tools/security/OwnerRecovery.swift with swiftc on the trusted Mac. Run the binary with arguments `enroll staging` or `enroll production` once per environment. Read the public key again with `public` and the environment. Verify its origin before pinning it. The device uses a biometric-bound Secure Enclave P-256 signing key. The server verifies possession of the pinned key. It cannot attest the hardware or biometric enrollment remotely. Changes to Touch ID may invalidate access to the key.
4. Apply migration 120 and the journal protections through the release bundle. Verify startup on a schema-compatible rollback build. Retain both journals. Older inventories can reject startup. Validate the actual runtime grants and test protected history and notice delivery. Restrict the runtime to reading and inserting the new journals and receipts. Verify invitation delivery uses managed identity and the configured Azure Communication Services sender.
5. Configure only one case under `Authentication:IdentityLinks:0`. Use the seven pinned GUID fields above with a fresh case ID and set ReviewerId to OwnerId **only for this mode**. Omit both address migration fields. Under that case configure `SingleOperator:PublicKey` (base64 DER SubjectPublicKeyInfo), `OwnerEmail`, `AlertEmail`, `StartsAt` and `EndsAt` under the same SingleOperator section. Use canonical lowercase addresses and UTC timestamps at most 30 minutes apart. Set `Security:SingleOperatorRecovery:Enabled` explicitly to true. Never embed real values in repository files. Keep the case identical across instances.

### Run the case

1. Use a fresh authenticated workforce session at `/platform?recovery=owner`. Enter the independently assigned case ID and request recovery. In a separate customer session sign in at `/app?recovery=owner` after the request. Verify the account and confirm. The customer token must have been issued after the request.
2. Check the alert inbox. The worker reads committed events and records provider acceptance. Delivery can repeat after a crash. Provider acceptance does not prove receipt. A failed send blocks approval until the confirmation alert is accepted. Escalate persistent failures and check the journal before retrying any decision.
3. Obtain the signing challenge in the workforce session. Run the helper with `sign` and the correct environment. Enter the trusted case ID and challenge at the local prompts. Compare all displayed IDs with the approved plan. Only the operator may authorize with Touch ID. Paste the signature into the approval form. Never forward a signature or approve an unfamiliar challenge.
4. After approval sign out of the customer session and sign back in at `/app`. Check the original workspace, Owner permissions, preserved prior authors, wrong-workspace denial and alert receipts. Approval expiry closes the decision window. An approved link remains usable while the same case is configured and eligible.
5. For rollback, the original workforce Owner can revoke from the workforce form even after expiry or loss of the signing device. Verify access denial and receipt of the final alert before removing configuration. Do not reuse case IDs or edit prior decisions. Do not leave single-operator configuration on a fallback build. Reconcile all approvals and notifications before switching builds.

The decision POST bodies use `caseId` and `singleOperator: true`. The additional workforce route is `/api/platform/identity-links/challenge`. Only approval needs a `signature` in base64 IEEE P1363 format. Case IDs, proof and signatures stay out of URLs. Normal workspace routes still require a new customer token after approval.
