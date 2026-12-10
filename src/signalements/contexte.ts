/* Fichier généré depuis D:\Github\Signalements 837cb4d — ne pas modifier ici (outils\Sync-Signalements.ps1). */
/**
 * Ce qu'un signalement porte sans que la personne ait à le dire : écran, version déployée, navigateur, dernières
 * erreurs d'API. La personne décrit ce qu'elle voit ; ces faits rendent souvent le problème reproductible du premier coup.
 */

export interface ErreurRecente {
  at: string;
  method?: string;
  url?: string;
  status?: number;
  message: string;
}

const MAX_ERREURS = 10;
const erreurs: ErreurRecente[] = [];
let ecran: Record<string, string> = {};

/** Retient un échec (appel d'API, exception non gérée) parmi les dix derniers. Le client d'API de l'application
 * peut l'appeler aussi. */
export function noterErreur(e: Omit<ErreurRecente, 'at'>): void {
  erreurs.push({ at: new Date().toISOString(), ...e, message: String(e.message ?? '').slice(0, 500) });
  if (erreurs.length > MAX_ERREURS) erreurs.shift();
}

/** Décrit l'écran au-delà de l'URL (une application sans routeur : son étape, le poste, le bon de commande ouvert…).
 * La clé « view » est le nom de l'écran ; une valeur vide, null ou undefined retire la clé. */
export function definirEcran(valeurs: Record<string, string | null | undefined>): void {
  const suivant = { ...ecran };
  for (const [k, v] of Object.entries(valeurs)) {
    if (v === undefined || v === null || v === '') delete suivant[k];
    else suivant[k] = v;
  }
  ecran = suivant;
}

export function ecranCourant(): Readonly<Record<string, string>> {
  return ecran;
}

/** Le paquet JS chargé : ce qui tourne vraiment chez la personne (dev = serveur Vite). */
export function versionChargee(): string {
  const s = Array.from(document.scripts).find((x) => /\/assets\/index-.*\.js/.test(x.src));
  return s ? (s.src.split('/').pop() ?? 'inconnu') : `dev (${import.meta.env.MODE})`;
}

/** Le premier titre visible de la page : ce que la personne voit comme nom de l'écran. */
function titreVisible(): string | undefined {
  const h = Array.from(document.querySelectorAll('main h1, main h2, main h3'))
    .find((el) => (el as HTMLElement).offsetParent !== null && !el.closest('.sig-overlay'));
  return h?.textContent?.trim().slice(0, 120) || undefined;
}

/** Les onglets choisis (« À réviser », « Vérifications »…), sans leurs compteurs. */
function ongletsActifs(): string[] {
  return Array.from(document.querySelectorAll('main .tab.active, main [role="tab"][aria-selected="true"]'))
    .filter((el) => !el.closest('.sig-overlay'))
    .map((el) => {
      const c = el.cloneNode(true) as HTMLElement;
      c.querySelectorAll('.tab-count, .count, .badge').forEach((n) => n.remove());
      return (c.textContent ?? '').replace(/\s+/g, ' ').trim();
    })
    .filter((t) => t.length > 0 && t.length <= 60);
}

/** « Back-office › Superviseur › À réviser » plutôt qu'une URL. */
export function decrireEcran(appLabel: string, routeLabel?: string): string {
  const parts = [appLabel];
  const vue = ecran.view ?? routeLabel;
  if (vue) parts.push(vue);
  parts.push(...ongletsActifs());
  for (const [k, v] of Object.entries(ecran)) if (k !== 'view' && k !== 'reference') parts.push(`${k} ${v}`);
  return parts.join(' › ');
}

/** L'objet ouvert (« PoId 12 ») : definirEcran({ reference: 'PoId 12' }). */
export function referenceCourante(): string | null {
  return ecran.reference ?? null;
}

export function instantane(app: string | undefined, roles?: string[]) {
  return {
    app: app ?? null,
    roles: roles ?? [],
    version: versionChargee(),
    url: location.origin + location.pathname + location.search,
    screen: ecran,
    heading: titreVisible(),
    browser: navigator.userAgent,
    window: `${innerWidth}x${innerHeight}`,
    display: `${window.screen.width}x${window.screen.height} @${devicePixelRatio}`,
    language: navigator.language,
    reportedAt: new Date().toISOString(),
    recentErrors: [...erreurs],
  };
}

export type Instantane = ReturnType<typeof instantane>;

// Les exceptions non gérées, qui ne passent par aucun appel d'API.
if (typeof window !== 'undefined') {
  window.addEventListener('error', (ev) => noterErreur({ message: `${ev.message} (${ev.filename}:${ev.lineno})` }));
  window.addEventListener('unhandledrejection', (ev) =>
    noterErreur({ message: `Promesse rejetée : ${String((ev.reason as Error)?.message ?? ev.reason)}` }));
}
