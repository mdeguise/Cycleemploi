import './App.css';
import '@fontsource/barlow-semi-condensed/latin-600.css';
import './apparence.css';
import { useApparence } from './utils/apparence';
import { useEffect, type ReactNode } from 'react';
import { QueryClient, QueryClientProvider, useQuery } from '@tanstack/react-query';
import { BrowserRouter, Routes, Route, useLocation, useSearchParams } from 'react-router-dom';
import { Link } from 'react-router-dom';
import { WizardProvider, useWizard } from './context/WizardContext';
import { Header } from './components/Header';
import tremblantLogo from './assets/logo-tremblant.png';
import { StepNav } from './components/StepNav';
import { SummarySidebar } from './components/SummarySidebar';
import { Step1Employee } from './steps/Step1Employee';
import { Step2Position } from './steps/Step2Position';
import { Step3Access } from './steps/Step3Access';
import { StepD365Dynaway } from './steps/StepD365Dynaway';
import { Step4Equipment } from './steps/Step4Equipment';
import { StepCommentsOnboarding } from './steps/StepCommentsOnboarding';
import { Step6Review } from './steps/Step6Review';
import { Step2Cessation } from './steps/Step2Cessation';
import { Step3DepartmentComments } from './steps/Step3DepartmentComments';
import { StepReviewOffboarding } from './steps/StepReviewOffboarding';
import { TYPE_DEMANDE_TERMINAISON } from './types';
import { ApiProvider } from './api/ApiContext';
import { useApi } from './api/ApiContext';
import { D365RolesAdminPage } from './admin/D365RolesAdminPage';
import { D365UserRolesCorrectionPage } from './admin/D365UserRolesCorrectionPage';
import { TicketTemplatesAdminPage } from './admin/TicketTemplatesAdminPage';
import { AppUsersAdminPage } from './admin/AppUsersAdminPage';
import { RequestsAdminPage } from './admin/RequestsAdminPage';
import { D365ApproversAdminPage } from './admin/D365ApproversAdminPage';
import { D365ApprovalsListPage } from './admin/D365ApprovalsListPage';
import { D365ApprovalFormPage } from './admin/D365ApprovalFormPage';
import { BatchOnboardingPage } from './pages/BatchOnboardingPage';
import { ReportIssueButton } from './components/ReportIssueButton';
import { EcranSignalements, definirEcran, useNombreOuverts } from './signalements';
import type { MeDto } from './api/types';

const ONBOARDING_STEP_COMPONENTS = [
  Step1Employee,
  Step2Position,
  Step3Access,
  StepD365Dynaway,
  Step4Equipment,
  StepCommentsOnboarding,
  Step6Review,
];

const OFFBOARDING_STEP_COMPONENTS = [Step1Employee, Step2Cessation, Step3DepartmentComments, StepReviewOffboarding];

const queryClient = new QueryClient();

function AdminLayout({ title, me, children }: { title: string; me: MeDto; children: ReactNode }) {
  // Signalements à corriger (nouveaux + en cours) : la pastille du lien « Signalements » (module, relu chaque minute).
  const openIssues = useNombreOuverts(me.isAppAdmin);
  return (
    <div className="app-shell">
      <header className="app-header">
        <div className="app-header__brand">
          <img src={tremblantLogo} alt="Tremblant" className="app-header__logo" />
          <h1 className="app-header__title">{title}</h1>
        </div>
        <div style={{ display: 'flex', gap: 16, flexWrap: 'wrap' }}>
          <a
            href="https://m365.cloud.microsoft/m365apps/1c4340de-2a85-40e5-8eb0-4f295368978b?auth=2&home=1&origindomain=microsoft365&client-request-id=6e63936f-b713-4fb2-b714-8212400690b3"
            target="_blank"
            rel="noreferrer"
          >
            POWERBI
          </a>
          {me.adminRole && <Link to="/admin/requests">Demandes</Link>}
          <Link to="/admin/d365-roles">Rôles D365 par code d'emploi</Link>
          <Link to="/admin/d365-user-roles">Correction des rôles D365</Link>
          {(me.isD365Approver || me.isD365Viewer || me.adminRole) && <Link to="/admin/d365-approvals">Approbations D365</Link>}
          {me.isTicketTemplateAdmin && (
            <>
              <Link to="/admin/d365-approvers">Approbateurs D365</Link>
              <Link to="/admin/ticket-templates">Gabarits des billets</Link>
              <Link to="/admin/app-users">Administrateurs</Link>
            </>
          )}
          {me.isAppAdmin && (
            <Link to="/admin/issues">
              Signalements
              {openIssues > 0 && <span className="sig-nav-count">{openIssues}</span>}
            </Link>
          )}
          <ReportIssueButton compact />
          <Link to="/">Retour à l'application</Link>
        </div>
      </header>
      <main className="app-body">{children}</main>
    </div>
  );
}

/// Any Administration access at all — Lecteur or Admin. Acting (retrying a ticket) is gated
/// separately, server-side, so a Lecteur seeing this page cannot change anything.
function AdminSectionGuard({ me, children }: { me: MeDto; children: ReactNode }) {
  if (!me.adminRole) {
    return (
      <div className="step-panel">
        <div className="big-notice">Vous n'avez pas accès à cette section.</div>
      </div>
    );
  }
  return <>{children}</>;
}

function TicketTemplateAdminGuard({ me, children }: { me: MeDto; children: ReactNode }) {
  if (!me.isTicketTemplateAdmin) {
    return (
      <div className="step-panel">
        <div className="big-notice">Vous n'avez pas accès à cette section.</div>
      </div>
    );
  }
  return <>{children}</>;
}

/// D365Approver access (global or scoped), D365Viewer access (view-only "IT Personnel"), OR any
/// Administration access, for oversight — completing a SPECIFIC approval is gated separately,
/// server-side, on being a matching approver.
function D365ApprovalsSectionGuard({ me, children }: { me: MeDto; children: ReactNode }) {
  if (!me.isD365Approver && !me.isD365Viewer && !me.adminRole) {
    return (
      <div className="step-panel">
        <div className="big-notice">Vous n'avez pas accès à cette section.</div>
      </div>
    );
  }
  return <>{children}</>;
}

/** L'écran de l'équipe (module Signalements). « /admin/issues?issue=12 » l'ouvre sur ce signalement ; le numéro choisi
 *  reste dans l'adresse. */
function IssuesAdminRoute() {
  const [params, setParams] = useSearchParams();
  const id = Number(params.get('issue')) || null;
  return (
    <div className="sig-page">
      <EcranSignalements idInitial={id} onSelection={(n) => setParams({ issue: String(n) }, { replace: true })} />
    </div>
  );
}

/** Ce que « Signaler un problème » envoie comme écran : le formulaire se décrit lui-même (WizardBody) ; les autres
 *  routes sont nommées ici. */
function EcranCourant() {
  const { pathname } = useLocation();
  useEffect(() => {
    if (pathname.startsWith('/admin/')) definirEcran({ view: `Administration › ${pathname.replace('/admin/', '')}` });
    else if (pathname.startsWith('/lot')) definirEcran({ view: 'Embauche / Réactivation en lot' });
  }, [pathname]);
  return null;
}

function WizardBody() {
  const apparence = useApparence();
  const { currentStep, request, steps } = useWizard();

  // The "Signaler un problème" report records which screen the user was on.
  useEffect(() => {
    const version = apparence === 'amelioree' ? ' [version améliorée]' : ''; // a report says which screen was seen
    definirEcran({ view: `Formulaire › ${steps[currentStep]?.titre ?? ''} (${request.typeDemande || 'type de demande non choisi'})${version}` });
  }, [steps, currentStep, request.typeDemande, apparence]);

  const components =
    request.typeDemande === TYPE_DEMANDE_TERMINAISON ? OFFBOARDING_STEP_COMPONENTS : ONBOARDING_STEP_COMPONENTS;
  const StepComponent = components[currentStep] ?? components[0];

  return (
    <div className="app-shell" data-look={apparence}>
      <Header />
      <main className="app-body">
        <StepNav />
        <StepComponent />
        <SummarySidebar />
      </main>
    </div>
  );
}

/** Fetches the signed-in user's profile before the wizard mounts — WizardProvider needs a display
 * name up front for the "Demandé par" field, and this doubles as the first real proof the backend
 * connection + Windows Auth actually works end to end. A failure here most likely means the site
 * isn't in the browser's trusted/intranet zone (so it never sent Windows credentials) rather than
 * a real "not signed in" state — there's no login screen to fall back to. */
function AuthenticatedApp() {
  const api = useApi();
  const { data: me, isLoading, isError, error } = useQuery({
    queryKey: ['me'],
    queryFn: () => api.auth.me(),
  });

  if (isLoading) {
    return (
      <div style={{ display: 'flex', height: '100vh', alignItems: 'center', justifyContent: 'center' }}>
        Chargement…
      </div>
    );
  }

  if (isError || !me) {
    return (
      <div style={{ display: 'flex', height: '100vh', alignItems: 'center', justifyContent: 'center' }}>
        Impossible de charger le profil : {error instanceof Error ? error.message : 'erreur inconnue'}
      </div>
    );
  }

  return (
    <BrowserRouter>
      <EcranCourant />
      <Routes>
        <Route
          path="/admin/d365-roles"
          element={
            <AdminLayout title="Administration — Rôles de sécurité D365" me={me}>
              <D365RolesAdminPage />
            </AdminLayout>
          }
        />
        <Route
          path="/admin/d365-user-roles"
          element={
            <AdminLayout title="Administration — Correction des rôles D365" me={me}>
              <D365UserRolesCorrectionPage />
            </AdminLayout>
          }
        />
        <Route
          path="/admin/ticket-templates"
          element={
            <AdminLayout title="Administration — Gabarits des billets" me={me}>
              <TicketTemplateAdminGuard me={me}>
                <TicketTemplatesAdminPage />
              </TicketTemplateAdminGuard>
            </AdminLayout>
          }
        />
        <Route
          path="/admin/app-users"
          element={
            <AdminLayout title="Administration — Administrateurs" me={me}>
              <TicketTemplateAdminGuard me={me}>
                <AppUsersAdminPage />
              </TicketTemplateAdminGuard>
            </AdminLayout>
          }
        />
        <Route
          path="/admin/requests"
          element={
            <AdminLayout title="Administration — Demandes" me={me}>
              <AdminSectionGuard me={me}>
                <RequestsAdminPage />
              </AdminSectionGuard>
            </AdminLayout>
          }
        />
        <Route
          path="/admin/d365-approvers"
          element={
            <AdminLayout title="Administration — Approbateurs D365" me={me}>
              <TicketTemplateAdminGuard me={me}>
                <D365ApproversAdminPage />
              </TicketTemplateAdminGuard>
            </AdminLayout>
          }
        />
        <Route
          path="/admin/d365-approvals"
          element={
            <AdminLayout title="Administration — Approbations D365" me={me}>
              <D365ApprovalsSectionGuard me={me}>
                <D365ApprovalsListPage me={me} />
              </D365ApprovalsSectionGuard>
            </AdminLayout>
          }
        />
        <Route
          path="/admin/d365-approvals/:requestId"
          element={
            <AdminLayout title="Administration — Approbations D365" me={me}>
              <D365ApprovalsSectionGuard me={me}>
                <D365ApprovalFormPage me={me} />
              </D365ApprovalsSectionGuard>
            </AdminLayout>
          }
        />
        <Route
          path="/admin/issues"
          element={
            <AdminLayout title="Administration — Signalements" me={me}>
              <TicketTemplateAdminGuard me={me}>
                <IssuesAdminRoute />
              </TicketTemplateAdminGuard>
            </AdminLayout>
          }
        />
        <Route path="/lot" element={<BatchOnboardingPage />} />
        <Route
          path="/*"
          element={
            <WizardProvider demandePar={me.displayName} meEmail={me.email ?? null}>
              <WizardBody />
            </WizardProvider>
          }
        />
      </Routes>
    </BrowserRouter>
  );
}

function App() {
  return (
    <QueryClientProvider client={queryClient}>
      <ApiProvider>
        <AuthenticatedApp />
      </ApiProvider>
    </QueryClientProvider>
  );
}

export default App;
