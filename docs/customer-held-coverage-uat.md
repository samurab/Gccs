# Synthetic UAT exercise for evidence requirements

**Prepared for manual testing.** Use only a separately authorized isolated fixture built from this branch. Keep the original PR #153 exercise and its records separate. No deployment, live activation or real customer data is part of this exercise. Follow the [operator procedure](customer-held-evidence.md) for configuration, identity, expiry and shutdown controls.

## Before testing

Use a fresh synthetic tenant for each method and separate browser sessions for the Compliance Manager custodian and Tenant Admin reviewer. Keep the [synthetic evidence index](../tests/fixtures/customer-held-index.html) open in a separate window. A refresh clears its mappings. Use a fixed test destination for the portal. Inspect and dismiss its handoff without visiting an external site. The index simulates customer lookup only.

The operator supplies the following approved synthetic categories through the exact parent policy for each tenant. The user interface cannot edit the policy. No evidence examples are converted into requirements.

| Tenant and method | Inspection | Training | Assessment |
| --- | ---: | ---: | ---: |
| Alpha · Manual lookup | 1 | 1 | Omitted |
| Beta · Approved portal | 2 | Omitted | 1 |

Numbers mean minimum distinct currently accepted references per category. A count cannot prove distinct documents. Record the branch commit, UTC time, method, actor role, step, actual result and Pass, Fail or Blocked. Never capture IDs, document details or destination addresses. Record a retry separately.

## Method 1 · One reference, two requirements

1. In Alpha open the approved obligation and load references. Expect 0 of 2 covered with both categories outstanding. Verify the obligation is open. This establishes the baseline.
2. Select the two operators. Check that Add stays disabled without a category. Choose Inspection and Training and add once. Expect one pending reference and 0 of 2. Assignment alone earns no credit.
3. Reveal the ID and use the Alpha index to map the retained synthetic version. Save once and look it up. Stop on any mismatch. Confirm the mapping only after a unique exact match. Verify coverage stays at zero and no portal control appears.
4. In the reviewer session independently reveal and look up the reference. Select Reviewed and enter a future UTC date. Expect Record review to remain disabled until at least one acceptance is selected. Select Inspection only and submit. Expect 1 of 2 covered, 50%, with Training outstanding.
5. Reload in both sessions. Verify only Inspection is currently accepted. Leave Alpha unchanged for comparison with Beta.

## Method 2 · Multiple references, one threshold

1. Switch both sessions to Beta. Expect Inspection and Assessment only, 0 of 2, and no Alpha reference.
2. Create one reference for Inspection and Assessment. Create a second for Inspection using the deliberate repeat-pair confirmation. Verify exactly two references. Prepare the portal handoff for the first reference. Verify the fixed destination and dismiss it. Map the first to the current version and the second to the retained version in the Beta index. Save once, check each exact lookup and confirm each separately.
3. Independently check the first reference as reviewer. Accept both categories with a future date. Assessment is covered. Inspection has one of two required reviews. Total coverage is 50%.
4. Re-enter the retained ID in the index, select simulated denial and save. Verify the failed lookup and record Unable to review for the second reference. Expect no change in coverage. Re-enter the same retained ID, clear the denial checkbox and save. Verify the exact mapping and record Needs attention as a synthetic follow-up scenario. Expect the custodian to reconfirm before another review.
5. After reconfirmation, independently verify the second reference and accept Inspection. Expect 2 of 2 covered, 100%. Reload and verify that the obligation remains open. Compare readiness with a separately recorded baseline. No direct readiness credit is expected.
6. Cancel retirement of the second reference. Coverage should remain 100%. Then retire it deliberately. Expect 50% and Inspection outstanding in both sessions after refresh. The first reference still supports Assessment.
7. Return to Alpha. Verify its earlier 50% result and its distinct categories. Open the unapproved sibling in each tenant. Expect no checklist, references, or actions. This checks scope and denial.

## Operator scenarios for separate disposable fixtures

- Without configured requirements, expect coverage unavailable and legacy rows unclassified. In a separate policy revision with configured requirements, check that prior reviews give no credit. A custodian must classify during fresh confirmation and the reviewer must make a new acceptance.
- Advance test time to the UTC due date. Expect the stale coverage to disappear. Reload and verify Overdue and no current credit. A later review replaces prior selections.
- Change the approved policy. Check that reconfirmation removes current credit. With a withdrawn category or invalidated assignment, expect retirement and reissue. Preserve prior audit decisions. A disabled policy denies reads and mutations.
- Compare original counts and audit history before and after any authorized shutdown. Keep the original UAT database untouched.

Stop on any cross-tenant disclosure, incorrect credit, unauthorized action or unexpected new record. Record the discrepancy before recovery. This exercise checks workflow behavior and cannot establish customer repository permissions or document sufficiency.
