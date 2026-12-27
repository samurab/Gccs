import { getApiHeaders } from "./api";
import { getApiBaseUrl } from "../runtimeConfig";

const states = [
  "PendingMapping", "MappingConfirmed", "Reviewed", "Overdue", "NeedsAttention",
  "UnableToReview", "Retired", "ReconfirmationRequired", "ReissueRequired"
] as const;

export const requirementLabels = {
  Inspection: "Inspection records",
  Training: "Training records",
  CorrectiveAction: "Corrective action records",
  Assessment: "Assessment records",
  ManagementApproval: "Management approval records"
} as const;

export type RequirementCode = keyof typeof requirementLabels;
type Coverage = { requirementCode: RequirementCode; minimumReviews: number; currentReviews: number; covered: boolean };

export type Candidate = { membershipId: string; displayName: string };
export type Reference = {
  id: string;
  revision: number;
  state: typeof states[number];
  custodianMembershipId: string;
  reviewerMembershipId: string;
  reviewDueAt: string | null;
  canReveal: boolean;
  canPreparePortal: boolean;
  canConfirmMapping: boolean;
  canReview: boolean;
  canRetire: boolean;
  requirementCodes: RequirementCode[];
  acceptedRequirementCodes: RequirementCode[];
};
export type ReferenceList = {
  mode: "ManualLookup" | "ApprovedPortal";
  policyBinding: string;
  policyExpiresAt: string;
  canCreate: boolean;
  custodians: Candidate[];
  reviewers: Candidate[];
  items: Reference[];
  coverage: Coverage[];
};

function record(value: unknown): value is Record<string, unknown> {
  return !!value && typeof value === "object" && !Array.isArray(value);
}

function uuid(value: unknown): value is string {
  return typeof value === "string" && /^[\da-f]{8}-[\da-f]{4}-[\da-f]{4}-[\da-f]{4}-[\da-f]{12}$/i.test(value);
}

function candidates(value: unknown) {
  return Array.isArray(value) && value.every(entry => record(entry) && uuid(entry.membershipId) &&
    typeof entry.displayName === "string" && entry.displayName.trim());
}

function validItem(item: unknown, mode: string): boolean {
  if (!record(item) || !uuid(item.id) || !uuid(item.custodianMembershipId) ||
    !uuid(item.reviewerMembershipId) || item.custodianMembershipId === item.reviewerMembershipId ||
    typeof item.revision !== "number" || !Number.isSafeInteger(item.revision) || item.revision < 1 ||
    !states.some(state => state === item.state) ||
    (item.reviewDueAt !== null && (typeof item.reviewDueAt !== "string" || !/^\d{4}-\d{2}-\d{2}$/.test(item.reviewDueAt) ||
      !Number.isFinite(Date.parse(item.reviewDueAt))))) return false;

  const actions = [item.canReveal, item.canPreparePortal, item.canConfirmMapping, item.canReview, item.canRetire];
  return actions.every(value => typeof value === "boolean") &&
    !(item.canConfirmMapping && item.canReview) && !(item.state === "Retired" && actions.some(Boolean)) &&
    (!item.canConfirmMapping || ["PendingMapping", "NeedsAttention", "ReconfirmationRequired"].includes(String(item.state))) &&
    (!item.canReview || ["MappingConfirmed", "UnableToReview", "Overdue"].includes(String(item.state))) &&
    item.canReveal === (item.canConfirmMapping || item.canReview) &&
    !(item.state === "ReissueRequired" && actions.slice(0, 4).some(Boolean)) &&
    (!item.canPreparePortal || (mode === "ApprovedPortal" && item.canReveal === true));
}

function validCodes(codes: unknown, allowed: string[]): codes is RequirementCode[] {
  return Array.isArray(codes) && codes.every(code => allowed.includes(code)) &&
    new Set(codes).size === codes.length;
}

function validCoverage(coverage: unknown, items: Reference[]) {
  if (!Array.isArray(coverage) || !coverage.every(row => record(row) &&
    typeof row.requirementCode === "string" && Object.hasOwn(requirementLabels, row.requirementCode) &&
    typeof row.minimumReviews === "number" && Number.isInteger(row.minimumReviews) &&
    row.minimumReviews >= 1 && row.minimumReviews <= 10)) return false;

  const codes = coverage.map(row => row.requirementCode);
  if (!validCodes(codes, Object.keys(requirementLabels))) return false;
  for (const item of items) {
    if (!validCodes(item.requirementCodes, codes) ||
      !validCodes(item.acceptedRequirementCodes, item.requirementCodes)) return false;
    if (item.acceptedRequirementCodes.length && (item.state !== "Reviewed" ||
      !item.reviewDueAt || Date.parse(item.reviewDueAt) <= Date.now())) return false;
  }
  return coverage.every(row => {
    const count = items.filter(item => item.acceptedRequirementCodes.includes(row.requirementCode)).length;
    return row.currentReviews === count && row.covered === (count >= row.minimumReviews);
  });
}

export function parseList(data: unknown): ReferenceList {
  if (!record(data) || (data.mode !== "ManualLookup" && data.mode !== "ApprovedPortal") ||
    typeof data.policyBinding !== "string" || !/^[0-9A-F]{64}$/.test(data.policyBinding) ||
    typeof data.policyExpiresAt !== "string" || !(Date.parse(data.policyExpiresAt) > Date.now()) ||
    typeof data.canCreate !== "boolean" || !candidates(data.custodians) || !candidates(data.reviewers) ||
    !Array.isArray(data.items) || !data.items.every(item => validItem(item, String(data.mode))) ||
    new Set(data.items.map(item => item.id)).size !== data.items.length ||
    !validCoverage(data.coverage, data.items)) throw new Error();
  return data as ReferenceList;
}

export function parseCode(data: unknown) {
  if (!record(data) || Object.keys(data).length !== 1 || !uuid(data.code) ||
    data.code[14] !== "4" || !/[89ab]/i.test(data.code[19])) throw new Error();
  return data.code;
}

export function parsePortal(data: unknown) {
  if (!record(data) || Object.keys(data).length !== 2 || typeof data.url !== "string" ||
    typeof data.expiresAt !== "string" || !(Date.parse(data.expiresAt) > Date.now()) ||
    !/^https:\/\/[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?\.sharepoint\.us\/sites\/[A-Za-z0-9][A-Za-z0-9_-]{0,63}\/SitePages\/[A-Za-z0-9][A-Za-z0-9_-]{0,63}\.aspx$/.test(data.url)) throw new Error();
  const url = new URL(data.url);
  if (url.href !== data.url || url.hostname.startsWith("xn--")) throw new Error();
  return { url, expiresAt: Date.parse(data.expiresAt) };
}

export class ReferenceDenied extends Error {}

export async function requestReference(path: string, signal: AbortSignal, body?: object): Promise<unknown> {
  const headers = await getApiHeaders();
  if (!headers || signal.aborted) throw new ReferenceDenied();
  const response = await fetch(getApiBaseUrl() + path, {
    method: body ? "POST" : "GET",
    headers: body ? { ...headers, "Content-Type": "application/json" } : headers,
    body: body ? JSON.stringify(body) : undefined,
    cache: "no-store",
    redirect: "error",
    referrerPolicy: "no-referrer",
    signal
  });
  if ([401, 403, 404, 428].includes(response.status)) throw new ReferenceDenied();
  if (!response.ok) throw new Error();
  return response.status === 204 ? undefined : response.json();
}
