/* Fichier généré depuis D:\Github\Signalements bda7dc6 — ne pas modifier ici (outils\Sync-Signalements.ps1). */
import { config } from './config';
import { noterErreur } from './contexte';

// Client de /api/issues. Les noms des champs sont ceux de l'API (camelCase) : ne pas les traduire.

export type TypeSignalement = 'BUG' | 'IMPROVEMENT' | 'QUESTION';
export type StatutSignalement = 'NEW' | 'IN_PROGRESS' | 'A_VALIDER' | 'FIXED' | 'REJECTED' | 'DUPLICATE';

export interface ImageJointe { imageId: number; mimeType: string }
export interface FichierJoint { fileId: number; fileName: string; mimeType: string; size: number }

export interface Signalement {
  issueId: number;
  createdUtc: string;
  createdBySam: string;
  createdByName: string | null;
  /** Sous-application (SPA) d'où vient le signalement ; null si l'application n'en a qu'une. */
  app: string | null;
  type: TypeSignalement;
  title: string;
  description: string;
  expected: string | null;
  screen: string | null;
  /** L'objet ouvert au moment du signalement (« PoId 12 »). */
  reference: string | null;
  context: string | null;
  status: StatutSignalement;
  resolution: string | null;
  commitRef: string | null;
  handledUtc: string | null;
  handledBySam: string | null;
  /** « Travaux » : ce qui a été modifié (fichiers, logique, raison), ajouté à chaque suivi. */
  workLog: string | null;
  images: ImageJointe[];
  files: FichierJoint[];
  lastEditedUtc: string | null;
  editedSinceReview: boolean;
  messageCount: number;
  lastMessageUtc: string | null;
  lastMessageFromTeam: boolean;
  lastMessageAsks: boolean;
  // Analyse d'impact (option AnalyseImpact de l'API) : null ou absents quand l'option n'est pas active.
  impactApport?: string | null;
  impactChiffres?: string | null;
  impactEcrans?: string | null;
  impactVerification?: string | null;
  analyseUtc?: string | null;
  analyseBySam?: string | null;
  /** EN_ATTENTE (à approuver par la personne qui a signalé), APPROUVE, PRECISIONS (précisions demandées). */
  approval?: EtatAnalyse | null;
  approvalUtc?: string | null;
  approvalBySam?: string | null;
  approvalNote?: string | null;
  /** Résultat des contrôles avant / après prévus dans l'analyse. */
  verificationDone?: string | null;
  /** Option CoDemandeurs : null ou absent quand l'option n'est pas active. */
  coRequesters?: Personne[] | null;
}

export interface Personne { sam: string; nom: string }

export type EtatAnalyse = 'EN_ATTENTE' | 'APPROUVE' | 'PRECISIONS';
export interface AnalyseImpact { apport: string; chiffres: string; ecrans: string; verification: string }

export interface MessageEchange {
  messageId: number;
  createdUtc: string;
  fromTeam: boolean;
  channel: 'APP' | 'EMAIL';
  authorSam: string | null;
  authorName: string | null;
  body: string;
  emailSubject: string | null;
  emailTo: string | null;
  files: FichierJoint[] | null;
  /** Livraison de l'équipe gardée dans le fil : le statut posé (A_VALIDER, FIXED, REJECTED, DUPLICATE). */
  delivery?: StatutSignalement | null;
}

/** analyseImpact : l'application a activé l'analyse d'impact approuvée (blocs affichés seulement alors). */
export interface Moi { sam: string; nom: string | null; admin: boolean; peutSignaler: boolean; analyseImpact?: boolean; coDemandeurs?: boolean; limites?: Limites }

/** Tailles acceptées par le serveur, en octets. */
export interface Limites { document: number; total: number; fichierMessage: number; message: number }

export interface PieceEnvoyee { fileName: string; dataUrl: string }

export interface NouveauSignalement {
  type: TypeSignalement; title: string; description: string; expected: string | null;
  app: string | null; screen: string; reference: string | null; context: string;
  captures: { dataUrl: string }[]; files: PieceEnvoyee[];
  coRequesters?: string[];
}

export interface ModificationSignalement {
  type: TypeSignalement; title: string; description: string; expected: string | null;
  removeAttachmentIds: number[]; captures: { dataUrl: string }[]; files: PieceEnvoyee[];
}

export interface SuiviSignalement {
  status: StatutSignalement; resolution: string | null; commitRef: string | null; workLog: string | null;
  /** Option AnalyseImpact : vide = garder la vérification déjà enregistrée. */
  verificationDone?: string | null;
}

export class ErreurSignalements extends Error {
  status: number;
  constructor(status: number, message: string) {
    super(message);
    this.name = 'ErreurSignalements';
    this.status = status;
  }
}

const url = (chemin: string) => `${config().apiBase}${chemin}`;

/**
 * L'authentification Windows (NTLM) vaut PAR CONNEXION, et IIS ferme une connexion inactive après 2 minutes — moins
 * que le temps de remplir un signalement. Un envoi avec un corps sur une connexion neuve reçoit le défi 401 et le
 * navigateur ne rejoue pas le corps : « Failed to fetch ». Donc : une lecture légère d'abord (rejouée, elle,
 * à travers le défi), puis l'envoi ; sur une erreur réseau, on réveille de nouveau et on renvoie une seule fois.
 */
async function reveiller(): Promise<void> {
  try { await fetch(url('/api/issues/moi'), { credentials: 'include', cache: 'no-store' }); } catch { /* l'envoi dira l'erreur */ }
}

async function requete<T>(chemin: string, init?: RequestInit): Promise<T> {
  const methode = init?.method ?? 'GET';
  const ecrit = methode !== 'GET';
  const appel = () => fetch(url(chemin), {
    ...init,
    credentials: 'include',
    headers: { ...(typeof init?.body === 'string' ? { 'Content-Type': 'application/json' } : {}), ...init?.headers },
  });
  let r: Response;
  try {
    if (ecrit) await reveiller();
    try {
      r = await appel();
    } catch (e) {
      if (!ecrit || !(e instanceof TypeError)) throw e;
      await reveiller();
      r = await appel();
    }
  } catch (e) {
    noterErreur({ method: methode, url: chemin, message: `Échec réseau : ${(e as Error).message}` });
    throw new ErreurSignalements(0, 'La connexion au serveur a été interrompue. Réessayez dans un instant.');
  }
  if (!r.ok) {
    let message = r.status === 403 ? 'Accès refusé.' : `Erreur ${r.status}`;
    const texte = await r.text().catch(() => '');
    try {
      const j = JSON.parse(texte) as { error?: string; title?: string };
      if (j.error) message = j.error; else if (j.title && r.status !== 403) message = j.title;
    } catch { if (texte && texte.length < 300 && r.status !== 403) message = texte; }
    noterErreur({ method: methode, url: chemin, status: r.status, message });
    throw new ErreurSignalements(r.status, message);
  }
  if (r.status === 204) return undefined as T;
  const type = r.headers.get('content-type') ?? '';
  return (type.includes('json') ? await r.json() : await r.text()) as T;
}

const qs = (p: Record<string, string | undefined>) => {
  const s = new URLSearchParams();
  for (const [k, v] of Object.entries(p)) if (v) s.set(k, v);
  const t = s.toString();
  return t ? `?${t}` : '';
};

export const apiSignalements = {
  moi: () => requete<Moi>('/api/issues/moi'),
  creer: (s: NouveauSignalement) => requete<Signalement>('/api/issues', { method: 'POST', body: JSON.stringify(s) }),
  modifier: (id: number, s: ModificationSignalement) => requete<Signalement>(`/api/issues/${id}/edit`, { method: 'PUT', body: JSON.stringify(s) }),
  mes: () => requete<Signalement[]>('/api/issues/mine'),
  lister: (statut?: string, q?: string) => requete<Signalement[]>(`/api/issues${qs({ status: statut, q })}`),
  nombreOuverts: () => requete<{ count: number }>('/api/issues/open-count'),
  lire: (id: number) => requete<Signalement>(`/api/issues/${id}`),
  suivre: (id: number, s: SuiviSignalement) => requete<Signalement>(`/api/issues/${id}`, { method: 'PUT', body: JSON.stringify(s) }),
  confirmer: (id: number, regle: boolean, commentaire?: string, files?: PieceEnvoyee[]) =>
    requete<Signalement>(`/api/issues/${id}/confirmation`, { method: 'POST', body: JSON.stringify({ regle, commentaire: commentaire ?? null, files: files ?? [] }) }),
  analyser: (id: number, a: AnalyseImpact) => requete<Signalement>(`/api/issues/${id}/analyse`, { method: 'PUT', body: JSON.stringify(a) }),
  approuver: (id: number, decision: 'APPROUVE' | 'PRECISIONS', compris: boolean, note: string | null) =>
    requete<Signalement>(`/api/issues/${id}/approbation`, { method: 'POST', body: JSON.stringify({ decision, compris, note }) }),
  personnes: (q: string) => requete<Personne[]>(`/api/issues/personnes${qs({ q })}`),
  definirCoDemandeurs: (id: number, sams: string[]) =>
    requete<Signalement>(`/api/issues/${id}/codemandeurs`, { method: 'PUT', body: JSON.stringify({ sams }) }),
  markdown: (id: number) => requete<string>(`/api/issues/${id}/markdown`),
  messages: (id: number) => requete<MessageEchange[]>(`/api/issues/${id}/messages`),
  ecrire: (id: number, corps: { body: string; notify: boolean; files: PieceEnvoyee[] }) =>
    requete<MessageEchange>(`/api/issues/${id}/messages`, { method: 'POST', body: JSON.stringify(corps) }),
  urlImage: (id: number, imageId: number) => url(`/api/issues/${id}/images/${imageId}`),
  urlDocument: (id: number, fileId: number) => url(`/api/issues/${id}/files/${fileId}`),
  urlFichierMessage: (id: number, messageId: number, fileId: number) => url(`/api/issues/${id}/messages/${messageId}/files/${fileId}`),
  urlExcel: (statut?: string) => url(`/api/issues/export${qs({ status: statut })}`),
};

/** Le message à montrer : la phrase française de l'API, pas le JSON. */
export function messageErreur(e: unknown): string {
  return (e as Error)?.message ?? String(e);
}
