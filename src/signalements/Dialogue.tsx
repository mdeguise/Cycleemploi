/* Fichier généré depuis D:\Github\Signalements 45061ee — ne pas modifier ici (outils\Sync-Signalements.ps1). */
import { useEffect, useRef } from 'react';

const FOCUSABLE = 'a[href], button:not([disabled]), input:not([disabled]), select:not([disabled]), textarea:not([disabled]), [tabindex]:not([tabindex="-1"])';
const pile: HTMLElement[] = [];

/** Clavier d'une fenêtre (WCAG 2.1.1, 2.1.2, 2.4.3) : à l'ouverture, le focus entre ; Tab et Maj+Tab restent dedans ;
 * Échap ferme ; à la fermeture, le focus revient à ce qui l'a ouverte. */
export function useDialogue<T extends HTMLElement = HTMLDivElement>(fermer: () => void) {
  const ref = useRef<T>(null);
  const f = useRef(fermer);
  f.current = fermer;
  const ouvreur = useRef<HTMLElement | null | undefined>(undefined);
  if (ouvreur.current === undefined) ouvreur.current = document.activeElement instanceof HTMLElement ? document.activeElement : null;

  useEffect(() => {
    const el = ref.current;
    if (!el) return;
    const retour = ouvreur.current;
    pile.push(el);
    if (!el.contains(document.activeElement)) (el.querySelector<HTMLElement>('[autofocus]') ?? el).focus();
    const touche = (e: KeyboardEvent) => {
      if (pile[pile.length - 1] !== el) return;
      if (e.key === 'Escape') { e.preventDefault(); f.current(); return; }
      if (e.key !== 'Tab') return;
      const items = Array.from(el.querySelectorAll<HTMLElement>(FOCUSABLE)).filter((x) => x.offsetParent !== null);
      if (items.length === 0) { e.preventDefault(); return; }
      const premier = items[0], dernier = items[items.length - 1];
      if (e.shiftKey && (document.activeElement === premier || !el.contains(document.activeElement))) { e.preventDefault(); dernier.focus(); }
      else if (!e.shiftKey && (document.activeElement === dernier || !el.contains(document.activeElement))) { e.preventDefault(); premier.focus(); }
    };
    document.addEventListener('keydown', touche);
    return () => {
      document.removeEventListener('keydown', touche);
      pile.splice(pile.indexOf(el), 1);
      if (retour?.isConnected) retour.focus();
    };
  }, []);
  return ref;
}
