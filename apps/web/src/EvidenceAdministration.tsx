import { useEffect, useRef, useState } from "react";
import { parsePolicy, type PolicySummary, ReferenceDenied, requestReference } from "./lib/customerHeldEvidence";
import "./customerHeldEvidence.css";

const path = "/api/external-references/administration";
const labels = { request: "Request 30-day renewal", approve: "Approve renewal", suspend: "Suspend integration" };
type Decision = keyof typeof labels;
const timestamp = (value: string) => new Date(value).toISOString().slice(0, 16).replace("T", " ") + " UTC";

export function EvidenceAdministration() {
  const [view, setView] = useState<PolicySummary>();
  const [message, setMessage] = useState("");
  const [checkedAt, setCheckedAt] = useState(0);
  const [busy, setBusy] = useState(false);
  const [decision, setDecision] = useState<Decision>();
  const active = useRef<AbortController | null>(null);
  useEffect(() => () => active.current?.abort(), []);

  // Invalidate time-sensitive actions when the decision window or policy expires.
  useEffect(() => {
    if (!view) return;
    const deadlines = [view.status === "Active" && view.expiresAt, view.pending?.decisionDeadline]
      .filter((date): date is string => !!date).map(Date.parse);
    if (!deadlines.length) return;
    const timer = window.setTimeout(() => {
      setDecision(undefined);
      setView(undefined);
      setMessage("Refresh to check the latest authorization and deadlines.");
    }, Math.min(86400000, Math.max(0, Math.min(...deadlines) - Date.now())));
    return () => window.clearTimeout(timer);
  }, [view]);

  async function load(action?: Decision) {
    if (active.current) return;
    const controller = new AbortController();
    active.current = controller;
    const { signal } = controller;
    setBusy(true);
    setDecision(undefined);
    setMessage(action ? "Saving decision…" : "Checking authorization…");
    setView(undefined);
    try {
      if (action) {
        const body = { binding: view?.binding, ...(action === "approve" && { requestId: view?.pending?.id }) };
        await requestReference(path + "/" + action, signal, body);
      }
      const policy = parsePolicy(await requestReference(path, signal));
      if (signal.aborted) return;
      setCheckedAt(Date.now());
      setView(policy);
      setMessage(action ? "Decision recorded. Authorization refreshed." : "");
    } catch (error) {
      if (!signal.aborted) setMessage(error instanceof ReferenceDenied
        ? "Evidence administration is unavailable for this account or policy."
        : "Could not verify the current state. Refresh before trying again.");
    } finally {
      active.current = null;
      if (!signal.aborted) setBusy(false);
    }
  }

  return <section className="route-panel customer-held evidence-admin" aria-label="Customer-held evidence administration">
    <div className="route-panel__intro">
      <h2>Customer-held evidence administration</h2>
      <p>No-CUI only. Keep documents, mapping details and approval records in your workspace.</p>
    </div>
    <div className="reference-actions">
      <button type="button" disabled={busy} onClick={() => void load()}>
        {view ? "Refresh authorization" : "Check authorization"}
      </button>
      <span role="status">{message}</span>
    </div>
    {view && <>
      <div className="policy-summary">
        <div>Authorization<strong>{view.status} · Revision {view.revision}</strong></div>
        {view.mode && <div>Method<strong>{view.mode === "ManualLookup" ? "Manual lookup" : "Approved portal configured"}</strong></div>}
        {view.expiresAt && <div>Expires<strong>{timestamp(view.expiresAt)}</strong></div>}
        {view.mode && <div>References needing reconfirmation<strong>{view.reconfirmationCount}</strong></div>}
      </div>
      {view.status === "Suspended" ? <p>Contact the authorized operator to review reactivation.</p> : <>
        {view.status === "Expired" ? <p role="status">Expired. Evidence access is paused until renewal.</p> :
          view.expiresAt && Date.parse(view.expiresAt) - checkedAt <= 7 * 86400000 &&
          <p role="status">Authorization expires within seven days.</p>}
        <p>Renewal keeps the same method, scope and requirements. Existing references need reconfirmation and review.</p>
        {view.pending && <div>
          <strong>Renewal pending · Proposed expiry {timestamp(view.pending.proposedExpiry)}</strong>
          <p>Decision due {timestamp(view.pending.decisionDeadline)}. {view.pending.requestedByMe
            ? "Another Owner or Admin must approve your request."
            : !view.canApprove ? "Approval is unavailable. Check the requester’s current access." : ""}</p>
        </div>}
        <div className="reference-actions">
          {!decision && <>
            {view.canRequest && <button onClick={() => setDecision("request")} type="button">{labels.request}</button>}
            {view.canApprove && <button onClick={() => setDecision("approve")} type="button">{labels.approve}</button>}
            {view.canSuspend && <button onClick={() => setDecision("suspend")} type="button">Suspend integration</button>}
          </>}
          {decision && <>
            <p>{decision === "suspend" ? "Suspension immediately stops this tenant’s evidence workflow and cancels pending renewal. An operator must restore access."
              : decision === "request" ? "Add 30 days to the later of the current expiry or now. A different administrator must approve within 24 hours."
              : "Confirm that you independently verified the unchanged scope, transfer approval and proposed expiry."}</p>
            <button type="button" onClick={() => void load(decision)}>Confirm · {labels[decision]}</button>
            <button type="button" onClick={() => setDecision(undefined)}>Cancel</button>
          </>}
        </div>
      </>}
      <details><summary>Administration history · Last 20 actions</summary>
        {!view.history.length && <p>No administration actions recorded.</p>}
        <ol>{view.history.map((event, index) => <li key={index}>
          {timestamp(event.occurredAt)} · {event.action}{event.expiresAt && " · Expiry " + timestamp(event.expiresAt)}
        </li>)}</ol>
      </details>
    </>}
  </section>;
}
