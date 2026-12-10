/* Fichier généré depuis D:\Github\Signalements 2ef0301 — ne pas modifier ici (outils\Sync-Signalements.ps1). */
import type { Signalement, StatutSignalement, TypeSignalement } from './api';

// Les règles du processus commun (vm-trm-live-infra\SIGNALEMENTS.md) et les libellés français.

export const LIBELLE_TYPE: Record<TypeSignalement, string> = { BUG: 'Bogue', IMPROVEMENT: 'Amélioration', QUESTION: 'Question' };
export const LIBELLE_STATUT: Record<StatutSignalement, string> = {
  NEW: 'Nouveau', IN_PROGRESS: 'En cours', A_VALIDER: 'À valider', FIXED: 'Corrigé', REJECTED: 'Rejeté', DUPLICATE: 'Doublon',
};

/** Un signalement se modifie tant qu'il n'est pas fermé (Nouveau, En cours, À valider). */
export const estOuvert = (st: StatutSignalement) => st === 'NEW' || st === 'IN_PROGRESS' || st === 'A_VALIDER';

export const temps = (iso: string | null | undefined) => (iso ? Date.parse(/[zZ]|[+-]\d\d:\d\d$/.test(iso) ? iso : `${iso}Z`) : NaN);

/** La personne a écrit après le dernier changement d'état, et personne ne lui a répondu depuis. 5 s de marge, comme le
 * serveur : « C'est réglé » est inscrit avec le changement de statut, à la seconde près — ce n'est pas une réponse. */
export function repliedSince(s: Signalement): boolean {
  if ((s.messageCount ?? 0) === 0 || s.lastMessageFromTeam) return false;
  const traite = temps(s.handledUtc);
  const dernier = temps(s.lastMessageUtc);
  return Number.isNaN(traite) || Number.isNaN(dernier) || dernier > traite + 5000;
}

/**
 * À qui le tour. « vous » = la personne qui a signalé ; « equipe » = l'équipe ; null = fermé.
 * - Une réponse de la personne, écrite APRÈS le dernier changement d'état, remet la balle dans le camp de l'équipe :
 *   elle ne revoit plus le signalement « en attente de votre réponse ».
 * - « À valider » sans réponse depuis la livraison : à la personne de confirmer.
 * - Nouveau / En cours : à la personne seulement si le dernier message de l'équipe pose une question.
 * - Analyse d'impact (option) en attente de son approbation : à la personne, avant tout le reste.
 */
export function turnOf(s: Signalement): 'vous' | 'equipe' | null {
  if (s.status !== 'A_VALIDER' && s.status !== 'NEW' && s.status !== 'IN_PROGRESS') return null;
  if (analyseAApprouver(s)) return 'vous';
  if (s.status === 'A_VALIDER') return repliedSince(s) ? 'equipe' : 'vous';
  return s.lastMessageFromTeam && s.lastMessageAsks ? 'vous' : 'equipe';
}

/** Option AnalyseImpact : l'analyse d'impact attend l'approbation de la personne qui a signalé. */
export const analyseAApprouver = (s: Signalement) => s.approval === 'EN_ATTENTE' && estOuvert(s.status);

/** Les questions ne changent rien : pas d'analyse d'impact. */
export const exigeAnalyse = (s: Signalement) => s.type !== 'QUESTION';

export const LIBELLE_ANALYSE: Record<'EN_ATTENTE' | 'APPROUVE' | 'PRECISIONS', string> = {
  EN_ATTENTE: 'Analyse à approuver', APPROUVE: 'Analyse approuvée', PRECISIONS: 'Précisions demandées',
};

/** Ce que la personne qui a signalé a besoin de savoir, en quatre mots (PO Tool #150). Les codes détaillés restent à l'équipe. */
export function statutDemandeur(s: Signalement): 'À vous' | 'Chez l’équipe' | 'Réglé' | 'Fermé' {
  const tour = turnOf(s);
  if (tour) return tour === 'vous' ? 'À vous' : 'Chez l’équipe';
  return s.status === 'FIXED' ? 'Réglé' : 'Fermé';
}

/** La personne a signalé, ou est co-demandeur. */
export const estDemandeur = (s: Signalement, sam: string | undefined) =>
  !!sam && [s.createdBySam, ...(s.coRequesters ?? []).map((p) => p.sam)].some((x) => x.toLowerCase() === sam.toLowerCase());

export function waitingForMe(rows: Signalement[] | undefined): Signalement[] {
  return (rows ?? []).filter((s) => turnOf(s) === 'vous');
}

/** L'API envoie l'UTC ; sans « Z », le navigateur le lirait comme l'heure locale. */
export function dateHeure(iso: string | null | undefined): string {
  const t = temps(iso);
  if (Number.isNaN(t)) return '';
  return new Date(t).toLocaleString('fr-CA', { year: 'numeric', month: '2-digit', day: '2-digit', hour: '2-digit', minute: '2-digit' });
}

/** Limites de l'application ; les valeurs du module tant que le serveur n'a pas répondu. */
export const LIMITES = { document: 5 * 1024 * 1024, total: 15 * 1024 * 1024, fichierMessage: 10 * 1024 * 1024, message: 20 * 1024 * 1024 };
/** « 12 Mo » */
export const mo = (n: number) => `${Math.round((n / 1024 / 1024) * 10) / 10} Mo`;

export const taille = (n: number) => (n >= 1024 * 1024 ? `${(n / 1024 / 1024).toFixed(1)} Mo` : `${Math.max(1, Math.round(n / 1024))} Ko`);

export function lireDataUrl(f: Blob): Promise<string> {
  return new Promise<string>((ok, ko) => {
    const r = new FileReader();
    r.onload = () => ok(String(r.result));
    r.onerror = () => ko(r.error ?? new Error('lecture'));
    r.readAsDataURL(f);
  });
}

/** L'API Presse-papiers exige un contexte sécurisé ; les sites de production sont en HTTP : repli sur execCommand,
 * sinon false (l'écran affiche alors le texte à copier à la main). */
export async function copierTexte(texte: string): Promise<boolean> {
  try {
    if (window.isSecureContext && navigator.clipboard) { await navigator.clipboard.writeText(texte); return true; }
  } catch { /* repli */ }
  try {
    const ta = document.createElement('textarea');
    ta.value = texte;
    ta.style.position = 'fixed'; ta.style.opacity = '0';
    document.body.appendChild(ta);
    ta.focus(); ta.select();
    const ok = document.execCommand('copy');
    document.body.removeChild(ta);
    return ok;
  } catch {
    return false;
  }
}

/** Le numéro ?issue=N de l'adresse, lu au chargement (avant qu'un routeur ne normalise l'URL). */
export const issueDansUrl: number | null = typeof location !== 'undefined' ? Number(new URLSearchParams(location.search).get('issue')) || null : null;
