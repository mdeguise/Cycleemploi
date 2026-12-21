/* Fichier généré depuis D:\Github\Signalements bda7dc6 — ne pas modifier ici (outils\Sync-Signalements.ps1). */
import { useEffect, useRef, useState, type ReactNode } from 'react';
import { apiSignalements, messageErreur, type MessageEchange, type Moi, type PieceEnvoyee, type Signalement, type StatutSignalement } from './api';
import { rafraichir, useDonnees, useEnvoi } from './donnees';
import { LIMITES, dateHeure, mo, taille, temps } from './regles';
import { ListePieces, MAX_FICHIERS, useColler, usePieces } from './pieces';

/** Clavier à l'écran (postes POS sans clavier) : affiche les touches qui modifient `valeur`. */
export type RenduClavier = (valeur: string, changer: (v: string) => void) => ReactNode;

const TITRE_LIVRAISON: Partial<Record<StatutSignalement, string>> = {
  A_VALIDER: 'Correctif livré', FIXED: 'Réglé par l’équipe', REJECTED: 'Fermé par l’équipe', DUPLICATE: 'Fermé par l’équipe',
};

/** Un signalement livré avant que les livraisons soient gardées dans le fil : sa résolution est placée à sa date, ou juste
 * avant la réponse « réglé / pas réglé » qui l'a suivie (sa propre date n'est alors plus connue). */
function resolutionAncienne(s: Signalement | undefined, lignes: MessageEchange[]): { position: number; date: string | null; texte: string } | null {
  if (!s?.resolution || s.status === 'NEW' || lignes.some((m) => m.delivery)) return null;
  // De retour « En cours » après « Ce n'est pas réglé » : la résolution a précédé cette réponse, même si le signalement a
  // été retraité depuis.
  const refus = s.status === 'IN_PROGRESS' ? lignes.reduce((n, m, i) => (!m.fromTeam && /^Ce n'est pas réglé\./.test(m.body) ? i : n), -1) : -1;
  if (refus >= 0) return { position: refus, date: null, texte: s.resolution };
  const traite = temps(s.handledUtc);
  const reponse = lignes.findIndex((m) => !m.fromTeam && /^(C'est réglé|Ce n'est pas réglé)\./.test(m.body) && temps(m.createdUtc) >= traite);
  if (reponse >= 0) return { position: reponse, date: null, texte: s.resolution };
  const apres = lignes.findIndex((m) => temps(m.createdUtc) > traite);
  return { position: apres < 0 ? lignes.length : apres, date: s.handledUtc, texte: s.resolution };
}

/**
 * Fil « Échange » d'un signalement, du plus ancien au plus récent : réponses du demandeur et de l'équipe, livraisons,
 * courriels consignés ; puis les actions attendues (<actions>) et la zone de réponse. Pièces jointes (bouton « Joindre », glisser-déposer, Ctrl+V d'une image). Écrire ici
 * avise l'autre côté par courriel (case décochable) ; la réponse reste dans le signalement, pas dans une boîte courriel.
 */
export function FilEchange({ issueId, nomDemandeur, compact, clavier, signalement, actions, onEnvoye, montrerDernier, sansReponse }: {
  issueId: number;
  /** Pas de zone de réponse libre : la personne doit choisir dans <actions> (correctif « À valider » : réglé ou pas). */
  sansReponse?: boolean;
  /** Pour placer la résolution des signalements livrés avant la chronologie. */
  signalement?: Signalement;
  /** Ce que la personne a à faire, après le dernier événement. */
  actions?: ReactNode;
  /** Un message vient d'être envoyé. */
  onEnvoye?: () => void;
  /** À l'ouverture, amener à l'écran le dernier message de l'équipe. */
  montrerDernier?: boolean;
  nomDemandeur?: string | null;
  compact?: boolean;
  clavier?: RenduClavier;
}) {
  const q = useDonnees<MessageEchange[]>(`issue-thread:${issueId}`, () => apiSignalements.messages(issueId));
  const limites = useDonnees<Moi>('issues:moi', apiSignalements.moi).data?.limites ?? LIMITES;
  const [texte, setTexte] = useState('');
  const [aviser, setAviser] = useState(true);
  const pieces = usePieces(limites);
  const { fichiers } = pieces;
  const [depot, setDepot] = useState(false);
  const entree = useRef<HTMLInputElement>(null);
  const zone = useRef<HTMLDivElement>(null);
  useColler(zone, !sansReponse, pieces.ajouter);

  const envoi = useEnvoi(
    (corps: string, pieces: PieceEnvoyee[]) => apiSignalements.ecrire(issueId, { body: corps, notify: aviser, files: pieces }),
    () => { setTexte(''); pieces.vider(); rafraichir(`issue-thread:${issueId}`); rafraichir('issues'); onEnvoye?.(); },
  );
  const lignes = q.data ?? [];
  const ancienne = q.data ? resolutionAncienne(signalement, lignes) : null;
  const dernierEquipe = useRef<HTMLDivElement>(null);
  const montre = useRef(false);
  useEffect(() => {
    if (!montrerDernier || montre.current || !q.data) return;
    montre.current = true;
    const el = dernierEquipe.current;
    const zone = el?.closest('.sig-mine-detail');
    if (el && zone) zone.scrollTop += el.getBoundingClientRect().top - zone.getBoundingClientRect().top - 8;
  }, [montrerDernier, q.data]);
  const iDernierEquipe = lignes.reduce((n, m, i) => (m.fromTeam ? i : n), -1);
  const blocAncienne = ancienne && (
    <div key="resolution" className="sig-msg team livraison">
      <div className="sig-msg-h"><strong>Résolution de l’équipe</strong>{ancienne.date && <span className="sig-muted"> · {dateHeure(ancienne.date)}</span>}</div>
      <div className="sig-prewrap">{ancienne.texte}</div>
    </div>
  );
  const peutEnvoyer = texte.trim().length > 0 || fichiers.length > 0;
  return (
    <div className="sig-thread">
      {q.isLoading && <p className="sig-muted">Chargement…</p>}
      {q.isError && <div className="sig-err" role="alert">{messageErreur(q.error)}</div>}
      {!q.isLoading && !q.isError && lignes.length === 0 && !ancienne && (
        <p className="sig-muted">Aucun message pour l’instant. Écrivez ici : la réponse est gardée avec le signalement.</p>
      )}
      {lignes.flatMap((m, i) => [ancienne?.position === i ? blocAncienne : null,
        <div key={m.messageId} ref={i === iDernierEquipe ? dernierEquipe : undefined}
          className={`sig-msg ${m.fromTeam ? 'team' : 'req'}${m.delivery ? ' livraison' : ''}`}>
          <div className="sig-msg-h">
            <strong>{m.delivery ? TITRE_LIVRAISON[m.delivery] ?? 'Livraison' : m.authorName ?? (m.fromTeam ? 'Équipe' : nomDemandeur ?? 'Demandeur')}</strong>
            <span className="sig-muted"> · {m.delivery ? m.authorName ?? 'équipe' : m.fromTeam ? 'équipe' : 'demandeur'}{m.channel === 'EMAIL' ? ' · courriel' : ''} · {dateHeure(m.createdUtc)}</span>
          </div>
          {m.emailSubject && <div className="sig-muted">Objet : {m.emailSubject}</div>}
          {m.body && <div className="sig-prewrap">{m.body}</div>}
          {(m.files ?? []).length > 0 && (
            <div className="sig-msg-files">
              <div>
                {(m.files ?? []).filter((f) => f.mimeType.startsWith('image/')).map((f) => {
                  const u = apiSignalements.urlFichierMessage(issueId, m.messageId, f.fileId);
                  return <a key={f.fileId} href={u} target="_blank" rel="noreferrer" title={`${f.fileName} — ouvrir en taille réelle`}><img className="sig-msg-img" src={u} alt={f.fileName} /></a>;
                })}
              </div>
              <div className="sig-doc-list">
                {(m.files ?? []).filter((f) => !f.mimeType.startsWith('image/')).map((f) => (
                  <a key={f.fileId} className="sig-chip" href={apiSignalements.urlFichierMessage(issueId, m.messageId, f.fileId)} title="Télécharger">
                    <span aria-hidden>⭳</span><span className="sig-chip-name">{f.fileName}</span><span className="sig-muted">{taille(f.size)}</span>
                  </a>
                ))}
              </div>
            </div>
          )}
        </div>,
      ])}
      {ancienne && ancienne.position === lignes.length && blocAncienne}
      {actions}
      {!sansReponse && (<div ref={zone} className={`sig-msg-form${depot ? ' depot' : ''}`}
        onDragOver={(e) => { e.preventDefault(); setDepot(true); }} onDragLeave={() => setDepot(false)}
        onDrop={(e) => { e.preventDefault(); setDepot(false); void pieces.ajouter(Array.from(e.dataTransfer.files)); }}>
        <textarea rows={compact ? 2 : 3} value={texte} maxLength={8000} onChange={(e) => setTexte(e.target.value)} aria-label="Votre réponse"
          placeholder={clavier ? 'Votre réponse…' : 'Votre réponse ou votre précision… (Ctrl+V colle une capture ; vous pouvez aussi déposer un fichier ici)'} />
        {clavier?.(texte, setTexte)}
        <ListePieces pieces={pieces} />
        <div className="sig-row">
          <button type="button" className="sig-btn" disabled={envoi.enCours || !peutEnvoyer}
            onClick={() => void envoi.lancer(texte, pieces.aEnvoyer())}>
            {envoi.enCours ? 'Envoi…' : 'Envoyer'}
          </button>
          {!clavier && (
            <button type="button" className="sig-btn sec" disabled={envoi.enCours || fichiers.length >= MAX_FICHIERS} onClick={() => entree.current?.click()}>
              Joindre
            </button>
          )}
          <input ref={entree} type="file" multiple hidden onChange={(e) => { void pieces.ajouter(Array.from(e.target.files ?? [])); e.target.value = ''; }} />
          <label className="sig-check">
            <input type="checkbox" checked={aviser} onChange={(e) => setAviser(e.target.checked)} />
            Aviser l’autre personne par courriel
          </label>
          {envoi.erreur != null && <span className="sig-err-text" role="alert">{messageErreur(envoi.erreur)}</span>}
        </div>
        {!clavier && <div className="sig-muted" style={{ marginTop: '.25rem' }}>Ctrl+V colle une capture n’importe où dans ce signalement. Jusqu’à {MAX_FICHIERS} fichiers de {mo(limites.fichierMessage)} ({mo(limites.message)} au total) : images, PDF, Word, Excel, CSV, texte (.txt).</div>}
      </div>)}
    </div>
  );
}
