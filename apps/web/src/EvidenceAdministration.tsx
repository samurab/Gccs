import { useEffect, useEffectEvent, useRef, useState } from "react";
import { parsePolicy, type PolicySummary, ReferenceDenied, requestReference, validPortalPage } from "./lib/customerHeldEvidence";
import "./customerHeldEvidence.css";

export const evidenceNotificationOpened = "fedril:evidence-notification-opened";
const path = "/api/external-references/administration";
const labels = {
  "portal-request": "Request portal approval", "portal-approve": "Approve portal", "portal-withdraw": "Withdraw portal request",
  "portal-reject": "Reject portal", request: "Request 30-day renewal", approve: "Approve renewal", withdraw: "Withdraw request", suspend: "Suspend integration" };
type Decision = keyof typeof labels;
const timestamp = (value: string) => new Date(value).toISOString().slice(0, 16).replace("T", " ") + " UTC";

export function EvidenceAdministration() {
  const [view, setView] = useState<PolicySummary>();
  const [message, setMessage] = useState("");
  const [approved, setApproved] = useState(false);
  const [checkedAt, setCheckedAt] = useState(0);
  const [busy, setBusy] = useState(false);
  const [decision, setDecision] = useState<Decision>();
  const [url, setUrl] = useState("");
  const [validated, setValidated] = useState(false);
  const portal = view?.portal;
  const proposal = portal?.pending;
  const active = useRef<AbortController | null>(null);
  const passive = useRef<AbortController | null>(null);
  useEffect(() => () => {
    active.current?.abort();
    passive.current?.abort();
  }, []);

  // Only synchronize an explicitly opened panel. A rejection or withdrawal
  // changes the pending request and history without changing policy revision.
  const synchronize = useEffectEvent(async () => {
    if (!view || active.current || document.hidden) return;
    passive.current?.abort();
    const controller = new AbortController();
    passive.current = controller;
    const { signal } = controller;
    try {
      const latest = parsePolicy(await requestReference(path, signal));
      if (signal.aborted || JSON.stringify(latest) === JSON.stringify(view)) return;
      setView(latest);
      setCheckedAt(Date.now());
      setMessage("Authorization updated. Review the current details.");
    } catch (error) {
      if (signal.aborted) return;
      setView(undefined);
      setMessage(error instanceof ReferenceDenied
        ? "Evidence administration is unavailable for this account or policy."
        : "Could not verify the current state. Refresh before trying again.");
    } finally {
      if (passive.current === controller) passive.current = null;
    }
    setDecision(undefined);
    setValidated(false);
    setUrl("");
    setApproved(false);
  });

  useEffect(() => {
    const refresh = () => void synchronize();
    const timer = window.setInterval(refresh, 30000);
    window.addEventListener("focus", refresh);
    window.addEventListener(evidenceNotificationOpened, refresh);
    document.addEventListener("visibilitychange", refresh);
    return () => {
      window.clearInterval(timer);
      window.removeEventListener("focus", refresh);
      window.removeEventListener(evidenceNotificationOpened, refresh);
      document.removeEventListener("visibilitychange", refresh);
    };
  }, []);

  // Invalidate time-sensitive actions when the decision window or policy expires.
  useEffect(() => {
    if (!view) return;
    const opensAt = view.expiresAt && Date.parse(view.expiresAt) - 7 * 86400000;
    const deadlines = [(view.status === "Active" || view.status === "Unconfigured") && view.expiresAt, view.pending?.decisionDeadline, view.portal?.pending?.decisionDeadline]
      .filter((date): date is string => !!date).map(Date.parse);
    if (opensAt && opensAt > checkedAt) deadlines.push(opensAt);
    if (!deadlines.length) return;
    const timer = window.setTimeout(() => {
      passive.current?.abort();
      setDecision(undefined);
      setView(undefined);
      setApproved(false);
      setMessage("Refresh to check the latest authorization and deadlines.");
    }, Math.min(86400000, Math.max(0, Math.min(...deadlines) - Date.now())));
    return () => window.clearTimeout(timer);
  }, [view, checkedAt]);

  async function load(action?: Decision) {
    if (active.current) return;
    passive.current?.abort();
    const controller = new AbortController();
    active.current = controller;
    const { signal } = controller;
    setBusy(true);
    setValidated(false);
    setUrl("");
    setApproved(false);
    setDecision(undefined);
    setMessage(action ? "Saving decision…" : "Checking authorization…");
    setView(undefined);
    try {
      if (action) {
        const body = { binding: view?.binding,
          ...(action === "portal-request" ? { url } : action.startsWith("portal-") ? { requestId: proposal?.id } :
            (action === "approve" || action === "withdraw") ? { requestId: view?.pending?.id } : {}) };
        await requestReference(path + "/" + action, signal, body);
        if (!signal.aborted) window.dispatchEvent(new Event("fedril:renewal-changed"));
      }
      const policy = parsePolicy(await requestReference(path, signal));
      if (signal.aborted) return;
      setCheckedAt(Date.now());
      setView(policy);
      setApproved(action === "approve");
      setMessage(action === "portal-request" ? "Portal requested. A different administrator must approve."
        : action === "portal-approve" ? "Portal approved. Verify the current destination below."
        : action === "portal-reject" ? "Portal request rejected."
        : action === "portal-withdraw" ? "Portal request withdrawn."
        : action === "approve" ? "Renewal approved. New expiration " + timestamp(view!.pending!.proposedExpiry)
        : action === "request" ? "Renewal requested. A different administrator must approve."
        : action === "withdraw" ? "Request withdrawn. The existing expiration is unchanged."
        : action === "suspend" ? "Integration suspended." : "");
    } catch (error) {
      if (!signal.aborted) setMessage(error instanceof ReferenceDenied
        ? "Evidence administration is unavailable for this account or policy."
        : "Could not verify the current state. Refresh before trying again.");
    } finally {
      active.current = null;
      if (!signal.aborted) setBusy(false);
    }
  }

  const setup = view?.mode === "PortalSetup";
  const valid = portal && validPortalPage(url, portal.host) && url.toLowerCase() !== portal.currentUrl?.toLowerCase();
  const opensAt = view?.expiresAt ? Date.parse(view.expiresAt) - 7 * 86400000 : 0;
  const tooEarly = opensAt > checkedAt;
  return <section className="route-panel customer-held evidence-admin" aria-label="Customer-held evidence administration">
    <div className="route-panel__intro">
      <h2>Customer-held evidence administration</h2>
      <p>No-CUI only. Keep documents, mapping details and approval records in your workspace.</p>
    </div>
    <div className="reference-actions">
      <button type="button" disabled={busy} onClick={() => void load()}>
        {view ? "Refresh authorization" : "Check authorization"}
      </button>
      <span className={approved ? "renewal-success" : undefined} role="status">{message}</span>
    </div>
    {view && <>
      <div className="policy-summary">
        <div>Authorization<strong>{view.status} · Revision {view.revision}</strong></div>
        {view.mode && <div>Method<strong>{view.mode === "ManualLookup" ? "Manual lookup" : setup ? "Portal setup" : "Approved portal configured"}</strong></div>}
        {view.expiresAt && <div>Expires<strong>{timestamp(view.expiresAt)}</strong></div>}
        {view.mode && <div>References needing reconfirmation<strong>{view.reconfirmationCount}</strong></div>}
      </div>
      {view.status === "Suspended" ? <p>Contact the authorized operator to review reactivation.</p> : <>
        {view.status === "Expired" ? <p role="status">{setup ? "Setup expired. Contact the operator for a new authorization." : "Expired. Evidence access is paused until renewal."}</p> :
          view.expiresAt && Date.parse(view.expiresAt) - checkedAt <= 7 * 86400000 &&
          <p role="status">Authorization expires within seven days.</p>}
        {portal && <fieldset className="portal-settings">
          <legend>Customer portal configuration</legend>
          <p>Authorized host <strong>{portal.host}</strong></p>
          {portal.currentUrl ? <p>Current portal <bdi>{portal.currentUrl}</bdi></p>
            : <p>No destination configured. Evidence access is unavailable until approval.</p>}
          {portal.canRequest && !decision && <>
            <label>Portal URL
              <input value={url} maxLength={256} autoComplete="off" spellCheck={false}
                onChange={event => { setUrl(event.target.value); setValidated(false); }} />
            </label>
            <p>Use a neutral landing page at https://{portal.host}/sites/Lookup/SitePages/Index.aspx or another site page on this host.
              Omit document names, identifiers, query strings and fragments.</p>
            <button type="button" disabled={!url} onClick={() => setValidated(true)}>Validate URL</button>
            {validated && <p role="status">{valid ? "Format and host match. Verify the page and permissions separately." :
              "Enter a different HTTPS site page on the verified host."}</p>}
            {validated && valid && <button type="button" onClick={() => setDecision("portal-request")}>{labels["portal-request"]}</button>}
          </>}
          {view.pending && <p>Resolve the renewal before changing the destination.</p>}
          {proposal && <>
            <strong>Portal approval pending</strong>
            <p>Proposed portal <bdi>{proposal.url}</bdi></p>
            <p>Requested by <bdi>{proposal.requesterName}</bdi> · Decision due {timestamp(proposal.decisionDeadline)}</p>
            {!decision && <div className="reference-actions">
              {proposal.canApprove && <button type="button" onClick={() => setDecision("portal-approve")}>Approve portal</button>}
              {proposal.canReject && <button type="button" onClick={() => setDecision("portal-reject")}>Reject portal</button>}
              {proposal.canWithdraw && <button type="button" onClick={() => setDecision("portal-withdraw")}>Withdraw portal request</button>}
            </div>}
          </>}
          {decision === "portal-request" && <p>Proposed portal <bdi>{url}</bdi></p>}
          <p>Approval preserves the expiration date. Existing references need reconfirmation and review.</p>
        </fieldset>}
        {!setup && <p>Renewal keeps the same method, scope and requirements. Existing references need reconfirmation and review.</p>}
        {!setup && tooEarly && <p>Renewal opens seven days before expiration, on {timestamp(new Date(opensAt).toISOString())}.
          {view.pending && " This early request cannot be approved. The requester can withdraw it."}</p>}
        {view.pending && <div>
          <strong>Renewal pending · Proposed expiry {timestamp(view.pending.proposedExpiry)}</strong>
          <p>Requested by <bdi>{view.pending.requesterName}</bdi></p>
          <p>Decision due {timestamp(view.pending.decisionDeadline)}. {tooEarly ? "" : view.pending.requestedByMe
            ? "Another Owner or Admin must approve your request."
            : !view.canApprove ? "Approval is unavailable. Check the requester’s current access." : ""}</p>
        </div>}
        <div className="reference-actions">
          {!decision && <>
            {view.canRequest && <button onClick={() => setDecision("request")} type="button">{labels.request}</button>}
            {view.canApprove && <button onClick={() => setDecision("approve")} type="button">{labels.approve}</button>}
            {view.pending?.canWithdraw && <button onClick={() => setDecision("withdraw")} type="button">Withdraw request</button>}
          </>}
          {decision && <>
            <p>{decision === "portal-request" ? "Submit this exact landing page for independent approval?"
              : decision === "portal-approve" ? "Confirm you independently verified the proposed page, ownership, access permissions and No-CUI boundary."
              : decision === "portal-reject" ? "Reject this proposal and keep the current configuration?"
              : decision === "portal-withdraw" ? "Withdraw this proposal without changing the configuration?"
              : decision === "suspend" ? "Suspension immediately stops this tenant’s evidence workflow and cancels pending requests. An operator must restore access."
              : decision === "withdraw" ? "Withdraw your pending request? Your current authorization and its expiration will stay unchanged."
              : decision === "request" ? "Add 30 days to the later of the current expiry or now. A different administrator must approve within 24 hours."
              : "Confirm that you independently verified the unchanged scope, transfer approval and proposed expiry."}</p>
            <button type="button" onClick={() => void load(decision)}>Confirm · {labels[decision]}</button>
            <button type="button" onClick={() => setDecision(undefined)}>Cancel</button>
          </>}
        </div>
        {view.canSuspend && decision !== "suspend" && <div className="reference-actions suspension-actions">
          <button type="button" onClick={() => setDecision("suspend")} disabled={!!decision}>Suspend integration</button>
          <span>{decision ? "Cancel the current confirmation to suspend." : "Stops evidence access immediately. Operator assistance is needed to restore it."}</span>
        </div>}
      </>}
      <details><summary>Administration history · Last 20 actions</summary>
        {!view.history.length && <p>No administration actions recorded.</p>}
        <ol>{view.history.map((event, index) => <li key={index}>
          {timestamp(event.occurredAt)} · {event.action.replace("Portal", "Portal ")} by <bdi>{event.actorName}</bdi>{event.expiresAt && " · Expiry " + timestamp(event.expiresAt)}
        </li>)}</ol>
      </details>
    </>}
  </section>;
}
