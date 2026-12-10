/* Fichier généré depuis D:\Github\Signalements 2ef0301 — ne pas modifier ici (outils\Sync-Signalements.ps1). */
import { useCallback, useEffect, useReducer, useRef, useState } from 'react';

/**
 * Un petit cache de lectures partagé par les composants du module, sans dépendance (toutes les applications n'ont pas
 * @tanstack/react-query). Une clé = une lecture ; rafraichir('issues') relit toutes les clés qui commencent ainsi.
 */
interface Entree { data?: unknown; error?: unknown; enCours: boolean; at: number; promesse?: Promise<void> }

const cache = new Map<string, Entree>();
const ecouteurs = new Map<string, Set<() => void>>();
const chargeurs = new Map<string, () => Promise<unknown>>();

function prevenir(cle: string) { ecouteurs.get(cle)?.forEach((f) => f()); }

function charger(cle: string): Promise<void> | undefined {
  const f = chargeurs.get(cle);
  if (!f) return undefined;
  const e = cache.get(cle) ?? { enCours: false, at: 0 };
  cache.set(cle, e);
  if (e.promesse) return e.promesse;
  e.enCours = true;
  prevenir(cle);
  e.promesse = f()
    .then((d) => { e.data = d; e.error = undefined; }, (err: unknown) => { e.error = err; })
    .finally(() => { e.enCours = false; e.promesse = undefined; e.at = Date.now(); prevenir(cle); });
  return e.promesse;
}

/** Relit (ou oublie, si plus personne ne l'affiche) toutes les lectures dont la clé commence par <prefixe>. */
export function rafraichir(prefixe: string): void {
  for (const cle of Array.from(chargeurs.keys())) {
    if (!cle.startsWith(prefixe)) continue;
    if (ecouteurs.get(cle)?.size) void charger(cle);
    else cache.delete(cle);
  }
}

export interface Lecture<T> {
  data: T | undefined;
  error: unknown;
  isLoading: boolean;
  isError: boolean;
  isSuccess: boolean;
  recharger: () => void;
}

export function useDonnees<T>(cle: string, lire: () => Promise<T>, options?: { actif?: boolean; intervalle?: number }): Lecture<T> {
  const actif = options?.actif ?? true;
  const intervalle = options?.intervalle;
  const [, forcer] = useReducer((n: number) => n + 1, 0);
  const lireRef = useRef(lire);
  lireRef.current = lire;
  useEffect(() => {
    if (!actif) return;
    chargeurs.set(cle, () => lireRef.current());
    const set = ecouteurs.get(cle) ?? new Set<() => void>();
    ecouteurs.set(cle, set);
    set.add(forcer);
    const e = cache.get(cle);
    if (!e || (!e.enCours && Date.now() - e.at > 1500)) void charger(cle);
    const t = intervalle ? window.setInterval(() => { void charger(cle); }, intervalle) : undefined;
    return () => { set.delete(forcer); if (t) window.clearInterval(t); };
  }, [cle, actif, intervalle]);
  const e = actif ? cache.get(cle) : undefined;
  const sansDonnee = e?.data === undefined;
  return {
    data: e?.data as T | undefined,
    error: e?.error,
    isLoading: actif && sansDonnee && !e?.error,
    isError: !!e?.error && !e.enCours,
    isSuccess: !sansDonnee,
    recharger: () => { void charger(cle); },
  };
}

/** Un envoi (création, réponse, suivi) : l'état « en cours » et l'erreur à afficher. */
export function useEnvoi<A extends unknown[], R>(envoyer: (...a: A) => Promise<R>, apres?: (r: R, ...a: A) => void) {
  const [enCours, setEnCours] = useState(false);
  const [erreur, setErreur] = useState<unknown>(null);
  const envoyerRef = useRef(envoyer);
  envoyerRef.current = envoyer;
  const apresRef = useRef(apres);
  apresRef.current = apres;
  const lancer = useCallback(async (...a: A): Promise<R | undefined> => {
    setEnCours(true); setErreur(null);
    try {
      const r = await envoyerRef.current(...a);
      apresRef.current?.(r, ...a);
      return r;
    } catch (e) {
      setErreur(e);
      return undefined;
    } finally {
      setEnCours(false);
    }
  }, []);
  return { lancer, enCours, erreur, effacer: () => setErreur(null) };
}
