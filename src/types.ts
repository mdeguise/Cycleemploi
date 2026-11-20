export const TYPE_DEMANDE_TERMINAISON = "Avis d'arrêt de travail";

export type TypeDemande = 'Nouvelle embauche' | 'Réactivation' | typeof TYPE_DEMANDE_TERMINAISON | '';

/** Denormalized snapshot captured at selection time — mirrors backend RequestEmployeeDto. Not a
 * live reference to WorkdayDemographic, which reloads on its own hourly schedule outside this
 * app's control (see backend/Api/Models/Entities/RequestEmployee.cs). */
export interface EmployeeSnapshot {
  workdayEmployeeId: string;
  nom: string;
  prenom: string;
  numeroEmploye: string;
  poste: string;
  departement: string;
  codeEmploi: string;
  typeEmploi: string;
  gestionnaire: string;
  /** Réactivation: what Workday showed when the employee was selected (UI only). `poste`, `codeEmploi` and
   * `departement` become the manager's "poste de retour" when they answer "Non" to "même poste que l'an
   * dernier" and pick another one — see Step2Position; these three let them go back to Workday's values. */
  posteWorkday?: string;
  codeEmploiWorkday?: string;
  departementWorkday?: string;
  /** UI only: the chosen poste de retour is « Autre » (not among the employee's regular positions) — RH must approve. */
  posteHorsHistorique?: boolean;
  /** UI + sent to the server: the manager's comment when the poste de retour is « Autre ». */
  commentairePosteAutre?: string;
}

export interface EmployeeSelectionInfo {
  employee: EmployeeSnapshot | null;
  dateEntreePrevue: string;
  regleDePaye: string;
  regleDePayeCommentaire: string;
  /** UI-only signal captured from the employee search result at selection time — not persisted
   * (RequestEmployee has no PayGroup column; the backend re-derives it live from Workday at
   * submit time for validation — see RequestsController.ValidateForSubmitAsync). Drives whether
   * "Règle de paye" is required/grayed-out for CAN Tremblant-Non Union employees. */
  employeePayGroup: string;
  /** Réactivation only, answered on the "Poste et département" step: does the employee change from the position
   * shown above (Workday's)? 'Oui' = yes, they come back to another one. UI-only — the chosen position travels
   * in `employee.poste`. */
  changePoste: '' | 'Oui' | 'Non';
}

export interface AccessInfo {
  systemes: string[];
  posHebergement: string[];
  badgeZones: string;
  codeAlarmeDetails: string;
  justification: string;
  stationnement: string;
}

export interface EquipmentInfo {
  equipements: string[];
  notes: string;
  /** Monthly allowance ($) paid in lieu of issuing a device (e.g. cellphone) — free text so the
   * field can be empty; validated/parsed as a number at submission. */
  allocationMensuelle: string;
  /** Required (server-enforced) once allocationMensuelle is filled in. */
  approuveParDirecteur: boolean;
}

export interface ApplicationsInfo {
  applications: string[];
  autreLogiciel: string;
}

/** The wizard's own "D365 et Dynaway" step — same fields the standalone D365AccessRequest app
 * collects, minus the employee picker (already known from Step1Employee) and NeedsDynaway (that
 * checkbox lives in ApplicationsInfo.applications, same as it always has — see StepD365Dynaway).
 * Only sent to the server (as D365Detail) when access.systemes includes ACCES_D365. */
export interface D365DetailInfo {
  accessType: string;
  jobTitleEnglish: string;
  approvalLimit: string;
  levyEmployee: boolean;
  apAccessDetails: string;
  additionalLegalEntities: string;
  defaultShippingAddress: string;
  comments: string;
  roles: string[];
  departmentNumber: string;
}

/** "Commentaires et suivis" for Onboarding/Réactivation — mirrors OffboardingInfo's per-department
 * comment fields (see Step3DepartmentComments.tsx / Step6DepartmentComments.tsx). commentairesRH is
 * confidentiality-gated the same way as offboarding's — see RequestAuthorizationService. */
export interface CommentsInfo {
  commentairesRH: string;
  commentairesIT: string;
  commentairesStationnement: string;
  commentairesPuceAcces: string;
  commentairesRedingote: string;
}

export interface OffboardingInfo {
  employees: EmployeeSnapshot[];
  derniereJournee: string;
  indemniteVacances: string;
  raisonArret: string;
  detailsRaison: string;
  reembaucheriez: string;
  attachments: File[];
  commentairesRH: string;
  commentairesIT: string;
  commentairesStationnement: string;
  commentairesPuceAcces: string;
  commentairesRedingote: string;
  dateRetourConnue: string;
  dateRetourTravail: string;
  preavisRecu: string;
  motifNonAdmissibilite: string;
}

/** Someone copied on the end-of-request confirmation e-mail (embauche / réactivation). */
export interface CcPerson {
  email: string;
  nom: string;
}

export interface OnboardingRequest {
  /** No partial-save state — everything is local/optimistic until the single submitRequest() call
   * at the very end (see WizardContext). requestId/demandeNumero are only ever populated from that
   * call's response, after the wizard is done. */
  requestId: number | null;
  demandeNumero: string;
  dateCreation: string;
  demandePar: string;
  typeDemande: TypeDemande;
  employee: EmployeeSelectionInfo;
  access: AccessInfo;
  equipment: EquipmentInfo;
  applications: ApplicationsInfo;
  d365: D365DetailInfo;
  comments: CommentsInfo;
  offboarding: OffboardingInfo;
  /** « Mettre en copie » (last step of an embauche / réactivation). */
  ccEmails: CcPerson[];
}

export function createEmptyRequest(demandePar: string): OnboardingRequest {
  return {
    requestId: null,
    demandeNumero: '',
    dateCreation: new Date().toISOString().slice(0, 10),
    demandePar,
    typeDemande: '',
    employee: {
      employee: null,
      dateEntreePrevue: '',
      regleDePaye: '',
      regleDePayeCommentaire: '',
      employeePayGroup: '',
      changePoste: '',
    },
    access: {
      systemes: [],
      posHebergement: [],
      badgeZones: '',
      codeAlarmeDetails: '',
      justification: '',
      stationnement: '',
    },
    equipment: {
      equipements: [],
      notes: '',
      allocationMensuelle: '',
      approuveParDirecteur: false,
    },
    applications: {
      applications: [],
      autreLogiciel: '',
    },
    d365: {
      accessType: '',
      jobTitleEnglish: '',
      approvalLimit: '500', // StepD365Dynaway resets it to the first choice when the person's catalog has no 500
      levyEmployee: false,
      apAccessDetails: '',
      additionalLegalEntities: '',
      defaultShippingAddress: '',
      comments: '',
      roles: [],
      departmentNumber: '',
    },
    comments: {
      commentairesRH: '',
      commentairesIT: '',
      commentairesStationnement: '',
      commentairesPuceAcces: '',
      commentairesRedingote: '',
    },
    ccEmails: [],
    offboarding: {
      employees: [],
      derniereJournee: '',
      indemniteVacances: '',
      raisonArret: '',
      detailsRaison: '',
      reembaucheriez: '',
      attachments: [],
      commentairesRH: '',
      commentairesIT: '',
      commentairesStationnement: '',
      commentairesPuceAcces: '',
      commentairesRedingote: '',
      dateRetourConnue: '',
      dateRetourTravail: '',
      preavisRecu: '',
      motifNonAdmissibilite: '',
    },
  };
}
