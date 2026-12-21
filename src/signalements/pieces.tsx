/* Fichier généré depuis D:\Github\Signalements bda7dc6 — ne pas modifier ici (outils\Sync-Signalements.ps1). */
import { useEffect, useRef, useState, type RefObject } from 'react';
import { lireDataUrl, mo, taille } from './regles';

// Pièces jointes d'une réponse (fil « Échange » et « C'est réglé / Ce n'est pas réglé ») : mêmes limites, mêmes vignettes,
// même collage. 5 fichiers au plus par message (tailles : moi.limites) ; le serveur revérifie le type et le contenu.
export const MAX_FICHIERS = 5;
const EXT_OK = /\.(png|jpe?g|gif|webp|pdf|docx?|xlsx?|csv|txt)$/i;
/** Un fichier sans extension (rapports d'Apropos) est accepté : le serveur reconnaît son contenu. */
const accepte = (nom: string) => EXT_OK.test(nom) || !nom.includes('.');
export type EnAttente = { nom: string; taille: number; dataUrl: string };

export function usePieces(limites: { fichierMessage: number; message: number }) {
  const [fichiers, setFichiers] = useState<EnAttente[]>([]);
  const [probleme, setProbleme] = useState<string | null>(null);
  const courant = useRef(fichiers);
  courant.current = fichiers;

  async function ajouter(liste: File[]) {
    const ajoutes: EnAttente[] = [];
    let msg: string | null = null;
    let total = courant.current.reduce((s, f) => s + f.taille, 0);
    for (const f of liste) {
      if (courant.current.length + ajoutes.length >= MAX_FICHIERS) { msg = `${MAX_FICHIERS} fichiers au plus par message.`; break; }
      if (!accepte(f.name)) { msg = `« ${f.name} » : types acceptés = images, PDF, Word, Excel, CSV et texte (.txt).`; continue; }
      if (f.size > limites.fichierMessage) { msg = `« ${f.name} » dépasse ${mo(limites.fichierMessage)}.`; continue; }
      if (total + f.size > limites.message) { msg = `Les pièces jointes dépassent ${mo(limites.message)} au total.`; continue; }
      try { ajoutes.push({ nom: f.name, taille: f.size, dataUrl: await lireDataUrl(f) }); total += f.size; } catch { msg = `« ${f.name} » est illisible.`; }
    }
    setProbleme(msg);
    if (ajoutes.length > 0) setFichiers((c) => [...c, ...ajoutes].slice(0, MAX_FICHIERS));
  }

  return {
    fichiers, probleme, ajouter,
    retirer: (i: number) => setFichiers((c) => c.filter((_, j) => j !== i)),
    vider: () => { setFichiers([]); setProbleme(null); },
    aEnvoyer: () => fichiers.map((f) => ({ fileName: f.nom, dataUrl: f.dataUrl })),
  };
}

/** Ce qui est en attente d'envoi : une vignette par image, une pastille par document. */
export function ListePieces({ pieces }: { pieces: ReturnType<typeof usePieces> }) {
  const image = (f: EnAttente) => f.dataUrl.startsWith('data:image/');
  const liste = pieces.fichiers.map((f, i) => ({ f, i }));
  return (
    <>
      {liste.some((x) => image(x.f)) && (
        <div className="sig-captures sig-attente">
          {liste.filter((x) => image(x.f)).map(({ f, i }) => (
            <figure key={i} title={`${f.nom} (${taille(f.taille)})`}>
              <img src={f.dataUrl} alt={f.nom} />
              <button type="button" className="sig-remove" title={`Retirer ${f.nom}`} aria-label={`Retirer ${f.nom}`} onClick={() => pieces.retirer(i)}>✕</button>
            </figure>
          ))}
        </div>
      )}
      {liste.some((x) => !image(x.f)) && (
        <div className="sig-doc-list sig-attente">
          {liste.filter((x) => !image(x.f)).map(({ f, i }) => (
            <span key={i} className="sig-chip">
              <span className="sig-chip-name">{f.nom}</span><span className="sig-muted">{taille(f.taille)}</span>
              <button type="button" className="sig-chip-x" aria-label={`Retirer ${f.nom}`} title="Retirer" onClick={() => pieces.retirer(i)}>✕</button>
            </span>
          ))}
        </div>
      )}
      {pieces.probleme && <div className="sig-err" role="alert" style={{ marginTop: '.4rem' }}>{pieces.probleme}</div>}
    </>
  );
}

/** Les presse-papiers donnent « image.png » à toute capture : un nom distinct par collage. */
function nommer(f: File, i: number): File {
  if (f.name && f.name !== 'image.png' && accepte(f.name)) return f;
  if (!f.type.startsWith('image/')) return f;
  const h = new Date().toISOString().slice(11, 19).replace(/:/g, '');
  const ext = f.type.split('/')[1] === 'jpeg' ? 'jpg' : f.type.split('/')[1] || 'png';
  return new File([f], `capture-${h}-${i + 1}.${ext}`, { type: f.type });
}

/**
 * Ctrl+V n'importe où dans le signalement ouvert (PO Tool #189), pas seulement dans la zone de texte. Le texte copié se
 * colle toujours normalement. `prioritaire` : la case « Ce n'est pas réglé » ouverte passe avant la zone de réponse.
 * `racine` : un élément de la zone, pour ne rien prendre quand une autre fenêtre est ouverte par-dessus.
 */
export function useColler(racine: RefObject<HTMLElement | null>, actif: boolean, ajouter: (f: File[]) => unknown, prioritaire = false) {
  const fn = useRef(ajouter);
  fn.current = ajouter;
  useEffect(() => {
    if (!actif) return;
    function coller(ev: ClipboardEvent) {
      const el = racine.current;
      if (ev.defaultPrevented || !el) return;
      const dialogue = document.querySelector('[role="dialog"]');
      if (dialogue && !dialogue.contains(el)) return;
      const fichiers = Array.from(ev.clipboardData?.files ?? []);
      if (fichiers.length === 0) return;
      const cible = ev.target instanceof Element ? ev.target : null;
      // Cellules Excel, texte de Word… arrivent avec une image : dans un champ, c'est le texte qu'on veut coller.
      if (ev.clipboardData?.types.includes('text/plain') && cible?.closest('input, textarea, [contenteditable="true"]')) return;
      // La case « Ce n'est pas réglé » ne prend pas ce qui est collé dans la zone de réponse.
      if (prioritaire && cible?.closest('.sig-msg-form')) return;
      ev.preventDefault();
      void fn.current(fichiers.map(nommer));
    }
    window.addEventListener('paste', coller, prioritaire);
    return () => window.removeEventListener('paste', coller, prioritaire);
  }, [actif, prioritaire, racine]);
}
