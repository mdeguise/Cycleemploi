import { useSyncExternalStore } from 'react';

/** The look of the request screens: the one in service, or the improved one people can try (and leave). Temporary: once
 * the choice is made, the other version is removed. Remembered on the workstation only. */
export type Apparence = 'actuelle' | 'amelioree';

const KEY = 'cycleemploi.apparence';
const listeners = new Set<() => void>();

function lire(): Apparence {
  try {
    return window.localStorage.getItem(KEY) === 'amelioree' ? 'amelioree' : 'actuelle';
  } catch {
    return 'actuelle'; // storage blocked or unavailable
  }
}

let courante: Apparence = lire();

export function choisirApparence(apparence: Apparence) {
  courante = apparence;
  try {
    window.localStorage.setItem(KEY, apparence);
  } catch {
    // not remembered, still applied
  }
  listeners.forEach((l) => l());
}

export function useApparence(): Apparence {
  return useSyncExternalStore(
    (onChange) => {
      listeners.add(onChange);
      return () => listeners.delete(onChange);
    },
    () => courante,
  );
}
