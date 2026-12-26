import { useCallback, useEffect, useEffectEvent, useRef, useState } from "react";
import {
  type Candidate, type Reference, type ReferenceList, ReferenceDenied,
  parseCode, parseList, parsePortal, requestReference
} from "./lib/customerHeldEvidence";
import "./customerHeldEvidence.css";

type Command = "reveal-code" | "prepare-portal" | "confirm-mapping" | "review" | "retire";
type Disclosure = { id: string; until: number } & ({ code: string } | { url: URL });

function Assignee({ label, candidates, onSelect }: {
  label: string; candidates: Candidate[]; onSelect: (value: string) => void;
}) {
  return <label>{label}
    <select name={label} required defaultValue="" onChange={event => onSelect(event.target.value)}>
      <option value="" disabled>Choose a member</option>
      {candidates.map(person => <option key={person.membershipId} value={person.membershipId}>{person.displayName}</option>)}
    </select>
  </label>;
}

function CreateReferenceForm({ list, onCreate }: {
  list: ReferenceList;
  onCreate: (custodian: string, reviewer: string) => void;
}) {
  const [custodian, setCustodian] = useState("");
  const [reviewer, setReviewer] = useState("");
  const [confirmed, setConfirmed] = useState(false);
  const existing = list.items.filter(item => item.state !== "Retired" &&
    item.custodianMembershipId === custodian && item.reviewerMembershipId === reviewer);
  const ready = list.custodians.some(person => person.membershipId === custodian) &&
    list.reviewers.some(person => person.membershipId === reviewer) && (!existing.length || confirmed);
  return <form className="reference-actions" onSubmit={event => {
    event.preventDefault();
    if (ready) onCreate(custodian, reviewer);
  }}>
    <Assignee label="Custodian" candidates={list.custodians}
      onSelect={value => { setCustodian(value); setConfirmed(false); }} />
    <Assignee label="Reviewer" candidates={list.reviewers}
      onSelect={value => { setReviewer(value); setConfirmed(false); }} />
    {existing.length > 0 && <label>
      <input type="checkbox" required checked={confirmed} onChange={event => setConfirmed(event.target.checked)} />
      This pair already has {existing.length} active {existing.length === 1 ? "reference" : "references"}.
      I need a separate reference for another item or version.
    </label>}
    <button type="submit" disabled={!ready}>Add external reference</button>
  </form>;
}

function ReviewForm({ onRecord }: { onRecord: (body: object) => void }) {
  const [outcome, setOutcome] = useState("");
  return <form className="reference-actions" onSubmit={event => {
    event.preventDefault();
    const reviewDueAt = new FormData(event.currentTarget).get("due");
    onRecord({ outcome, reviewDueAt });
  }}>
    <label>Review outcome
      <select required value={outcome} onChange={event => setOutcome(event.target.value)}>
        <option value="" disabled>Select an outcome</option>
        <option value="Reviewed">Reviewed</option>
        <option value="NeedsAttention">Needs attention</option>
        <option value="UnableToReview">Unable to review</option>
      </select>
    </label>
    {outcome === "Reviewed" && <label>Next review date (future UTC date)<input type="date" name="due" required /></label>}
    <button type="submit">Record review</button>
  </form>;
}

export function CustomerHeldEvidence({ contractClauseId, obligationId }: { contractClauseId: string; obligationId: string }) {
  const path = `/api/contract-obligations/${contractClauseId}/${encodeURIComponent(obligationId)}/external-references`;
  const [list, setList] = useState<ReferenceList>();
  const [message, setMessage] = useState("");
  const [busy, setBusy] = useState(false);
  const [disclosure, setDisclosure] = useState<Disclosure>();
  const [retiring, setRetiring] = useState<string>();
  const request = useRef<AbortController | null>(null);
  const status = useRef<HTMLParagraphElement>(null);
  const transient = useRef<HTMLDivElement>(null);
  const lastTrigger = useRef<HTMLElement | null>(null);

  const reset = useCallback((reason: string) => {
    request.current?.abort();
    request.current = null;
    setBusy(false);
    setList(undefined);
    setDisclosure(undefined);
    setRetiring(undefined);
    setMessage(reason);
  }, []);

  useEffect(() => {
    const close = () => reset("");
    const hide = () => { if (document.hidden) close(); };
    const events = ["pagehide", "popstate", "hashchange", "storage", "fedril:identity-changing"];
    events.forEach(type => window.addEventListener(type, close));
    document.addEventListener("visibilitychange", hide);
    return () => {
      request.current?.abort();
      events.forEach(type => window.removeEventListener(type, close));
      document.removeEventListener("visibilitychange", hide);
    };
  }, [reset]);

  useEffect(() => {
    if (!list) return;
    const expires = Date.parse(list.policyExpiresAt);
    function schedule(): number {
      return window.setTimeout(() => {
        if (Date.now() < expires) timer = schedule();
        else reset("Policy expired. Reload to check access.");
      }, Math.min(2_000_000_000, expires - Date.now()));
    }
    let timer = schedule();
    return () => window.clearTimeout(timer);
  }, [list, reset]);

  useEffect(() => {
    if (!disclosure) return;
    transient.current?.focus();
    const timer = window.setTimeout(() => {
      setDisclosure(undefined);
      setMessage("Disclosure expired. Request a fresh one if needed.");
      lastTrigger.current?.focus();
    }, disclosure.until - Date.now());
    return () => window.clearTimeout(timer);
  }, [disclosure]);

  // A separate reviewer or custodian window may have changed the current revision.
  const refreshOnFocus = useEffectEvent(() => {
    if (list && !document.hidden && !request.current) void run({ background: true });
  });

  useEffect(() => {
    const refresh = () => refreshOnFocus();
    window.addEventListener("focus", refresh);
    return () => window.removeEventListener("focus", refresh);
  }, []);

  async function run({ item, command, fields, background = false }: {
    item?: Reference; command?: Command; fields?: object; background?: boolean;
  } = {}) {
    if (request.current) return;
    if (list && Date.parse(list.policyExpiresAt) <= Date.now()) return reset("Policy expired. Reload to check access.");
    const controller = new AbortController();
    const { signal } = controller;
    request.current = controller;
    lastTrigger.current = document.activeElement as HTMLElement;
    setDisclosure(undefined);
    setRetiring(undefined);
    setBusy(true);
    setMessage("Loading customer-held evidence…");
    const timer = window.setTimeout(() => reset("Request timed out. Reload to check the current state."), 15000);
    try {
      if (list && (fields || item)) {
        const result = await requestReference(item ? `/api/external-references/${item.id}/${command}` : path, signal, {
          policyBinding: list.policyBinding,
          ...(item ? { revision: item.revision } : { requestId: crypto.randomUUID() }),
          ...fields
        });
        if (signal.aborted) return;
        const until = Math.min(Date.parse(list.policyExpiresAt), Date.now() + 30000);
        if (until <= Date.now()) throw new Error();
        if (item && command === "reveal-code") {
          setDisclosure({ id: item.id, code: parseCode(result), until });
          setMessage("");
          return;
        }
        if (item && command === "prepare-portal" && list.mode === "ApprovedPortal") {
          const portal = parsePortal(result);
          setDisclosure({ id: item.id, url: portal.url, until: Math.min(until, portal.expiresAt) });
          setMessage("");
          return;
        }
        if (result !== undefined) throw new Error();
      }
      const next = parseList(await requestReference(path, signal));
      if (signal.aborted) return;
      setList(next);
      setMessage(item || fields ? "Reference updated." : "References loaded.");
      if (!background) status.current?.focus();
    } catch (error) {
      if (signal.aborted) return;
      reset(error instanceof ReferenceDenied
        ? "Access unavailable. Check your assignment and No-CUI acknowledgement."
        : "Could not verify the current state. Reload before retrying. If access failed, choose Unable to review when available.");
      if (!background) status.current?.focus();
    } finally {
      window.clearTimeout(timer);
      if (request.current === controller) {
        request.current = null;
        setBusy(false);
      }
    }
  }

  function closeDisclosure() {
    setDisclosure(undefined);
    lastTrigger.current?.focus();
  }

  // Invalidate duplicate acknowledgements when another session changes an assignment.
  const formKey = list?.items.map(item => item.id + ":" + item.revision).join(",");
  return <section className="obligation-detail-section customer-held" aria-label="Customer-held evidence">
    <h3>Customer-held evidence</h3>
    <p>No-CUI only. Keep documents, locations, version details and findings in the customer workspace.</p>
    <p aria-live="polite" tabIndex={-1} ref={status}>{message}</p>
    <div className="reference-actions">
      <button type="button" disabled={busy} onClick={() => void run()}>{list || message ? "Reload references" : "Load references"}</button>
      {(list || busy) && <button type="button" onClick={() => reset("")}>Close references</button>}
    </div>
    {list && <fieldset key={list.policyBinding} disabled={busy}>
      <legend>{list.mode === "ManualLookup" ? "Manual lookup" : "Approved customer portal"}</legend>
      {list.canCreate && <CreateReferenceForm key={formKey} list={list}
        onCreate={(custodianMembershipId, reviewerMembershipId) => {
          if (custodianMembershipId === reviewerMembershipId) {
            setMessage("Select different people for custody and review.");
            return;
          }
          void run({ fields: { custodianMembershipId, reviewerMembershipId } });
        }} />}
      {!list.items.length && <p>No external references for this obligation.</p>}
      {list.items.map((item, index) => <article key={item.id + ":" + item.revision}>
        <h4>Reference {index + 1} · {item.state.replace(/([a-z])([A-Z])/g, "$1 $2")}</h4>
        <p>Custodian · {list.custodians.find(c => c.membershipId === item.custodianMembershipId)?.displayName ?? item.custodianMembershipId}
          <br />Reviewer · {list.reviewers.find(c => c.membershipId === item.reviewerMembershipId)?.displayName ?? item.reviewerMembershipId}</p>
        {item.reviewDueAt && <p>Review due {item.reviewDueAt} UTC</p>}
        {item.state === "ReissueRequired" && <p>An assignment is no longer valid. Retire this reference and request a new one.</p>}
        {item.canReveal && <p>{list.mode === "ManualLookup"
          ? "Independently open the approved customer workspace and enter the reference ID there."
          : "Enter the reference ID inside the approved portal. Opening it does not record a review."}</p>}
        <div className="reference-actions">
          {item.canReveal && <button type="button" onClick={() => void run({ item, command: "reveal-code" })}>Show reference ID</button>}
          {list.mode === "ApprovedPortal" && item.canPreparePortal &&
            <button type="button" onClick={() => void run({ item, command: "prepare-portal" })}>Open customer portal</button>}
          {item.canRetire && <button type="button" onClick={() => {
            setDisclosure(undefined);
            setRetiring(item.id);
          }}>Retire</button>}
        </div>
        {disclosure?.id === item.id && <div className="reference-actions" ref={transient} tabIndex={-1}
          onKeyDown={event => { if (event.key === "Escape") closeDisclosure(); }}>
          {"code" in disclosure ? <code>{disclosure.code}</code> :
            <a href={disclosure.url.href} target="_blank" rel="noopener noreferrer" referrerPolicy="no-referrer"
              onClick={event => {
                if (Date.now() >= disclosure.until) event.preventDefault();
                closeDisclosure();
              }}>Continue to {disclosure.url.hostname} (new tab)</a>}
          <button type="button" onClick={closeDisclosure}>Dismiss</button>
        </div>}
        {retiring === item.id && <div className="reference-actions">
          Retirement is permanent. Issue a new reference for a new version.
          <button type="button" onClick={() => void run({ item, command: "retire" })}>Confirm retirement</button>
          <button type="button" onClick={() => setRetiring(undefined)}>Cancel</button>
        </div>}
        {item.canConfirmMapping && <form className="reference-actions" onSubmit={event => {
          event.preventDefault();
          void run({ item, command: "confirm-mapping" });
        }}>
          <label><input type="checkbox" required /> I confirmed exactly one matching retained version in the customer workspace.</label>
          <button type="submit">Confirm mapping</button>
        </form>}
        {item.canReview && <ReviewForm onRecord={fields => void run({ item, command: "review", fields })} />}
      </article>)}
    </fieldset>}
  </section>;
}
