import { lazy, Suspense } from "react";
import { AuthGate } from "./auth";
import {
  shouldRenderInvitationAcceptancePage,
  shouldRenderPortalReviewPage,
  shouldRenderPlatformAdminPage,
  shouldRenderPlatformCustomerDetailPage,
  shouldRenderPlatformCustomersPage,
  shouldRenderPlatformDemoRequestsPage,
  shouldRenderPlatformTenantAdminPage
} from "./routing";

const OwnerRecovery = lazy(() => import("./OwnerRecovery").then(module => ({ default: module.OwnerRecovery })));
const App = lazy(() => import("./App").then((module) => ({ default: module.App })));
const InvitationAcceptancePage = lazy(() => import("./InvitationAcceptancePage").then((module) => ({ default: module.InvitationAcceptancePage })));
const PlatformAdminHomePage = lazy(() => import("./PlatformAdminHomePage").then((module) => ({ default: module.PlatformAdminHomePage })));
const PlatformDemoRequestsPage = lazy(() => import("./PlatformDemoRequestsPage").then((module) => ({ default: module.PlatformDemoRequestsPage })));
const PlatformTenantAdminPage = lazy(() => import("./PlatformTenantAdminPage").then((module) => ({ default: module.PlatformTenantAdminPage })));
const PlatformCustomersPage = lazy(() => import("./PlatformCustomersPage").then((module) => ({ default: module.PlatformCustomersPage })));
const PlatformCustomerDetailPage = lazy(() => import("./PlatformCustomerDetailPage").then((module) => ({ default: module.PlatformCustomerDetailPage })));
const PortalReviewPage = lazy(() => import("./PortalReviewPage").then((module) => ({ default: module.PortalReviewPage })));

export function AuthenticatedWorkspace() {
  const recovery = ["/app", "/platform"].includes(window.location.pathname) &&
    new URLSearchParams(window.location.search).get("recovery") === "owner";
  const page = recovery ? <OwnerRecovery /> : shouldRenderInvitationAcceptancePage() ? (
    <InvitationAcceptancePage />
  ) : shouldRenderPortalReviewPage() ? (
    <PortalReviewPage />
  ) : shouldRenderPlatformAdminPage() ? (
    <PlatformAdminHomePage />
  ) : shouldRenderPlatformDemoRequestsPage() ? (
    <PlatformDemoRequestsPage />
  ) : shouldRenderPlatformCustomersPage() ? (
    <PlatformCustomersPage />
  ) : shouldRenderPlatformCustomerDetailPage() ? (
    <PlatformCustomerDetailPage />
  ) : shouldRenderPlatformTenantAdminPage() ? (
    <PlatformTenantAdminPage />
  ) : (
    <App />
  );

  return <AuthGate><Suspense fallback={<main className="platform-console-state">Loading FeDril…</main>}>{page}</Suspense></AuthGate>;
}
