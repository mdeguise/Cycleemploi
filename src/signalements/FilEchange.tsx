/* Fichier généré depuis D:\Github\Signalements 2ef0301 — ne pas modifier ici (outils\Sync-Signalements.ps1). */
import { useEffect, useRef, useState, type ReactNode } from 'react';
import { apiSignalements, messageErreur, type MessageEchange, type Moi, type PieceEnvoyee, type Signalement, type StatutSignalement } from './api';
import { rafraichir, useDonnees, useEnvoi } from './donnees';
import { LIMITES, dateHeure, lireDataUrl, mo, taille, temps } from './regles';

/** Clavier à l'écran (postes POS sans clavier) : affiche les touches qui modifient `valeur`. */
export type RenduClavier = (valeur: string, changer: (v: string) => void) => ReactNode;

// 5 fichiers au plus par message (tailles : moi.limites) ; le serveur revérifie le type et le contenu.
const MAX_FICHIERS = 5;
const EXT_OK = /\.(png|jpe?g|gif|webp|pdf|docx?|xlsx?|csv|txt)$/i;
/** Un fichier sans extension (rapports d'Apropos) est accepté : le serveur reconnaît son contenu. */
const accepte = (nom: string) => EXT_OK.test(nom) || !nom.includes('.');
type EnAttente = { nom: string; taille: number; dataUrl: string };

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
  const [fichiers, setFichiers] = useState<EnAttente[]>([]);
  const [probleme, setProbleme] = useState<string | null>(null);
  const [depot, setDepot] = useState(false);
  const entree = useRef<HTMLInputElement>(null);

  async function ajouter(liste: File[]) {
    const ajoutes: EnAttente[] = [];
    let msg: string | null = null;
    let total = fichiers.reduce((s, f) => s + f.taille, 0);
    for (const f of liste) {
      if (fichiers.length + ajoutes.length >= MAX_FICHIERS) { msg = `${MAX_FICHIERS} fichiers au plus par message.`; break; }
      if (!accepte(f.name)) { msg = `« ${f.name} » : types acceptés = images, PDF, Word, Excel, CSV et texte (.txt).`; continue; }
      if (f.size > limites.fichierMessage) { msg = `« ${f.name} » dépasse ${mo(limites.fichierMessage)}.`; continue; }
      if (total + f.size > limites.message) { msg = `Les pièces jointes dépassent ${mo(limites.message)} au total.`; continue; }
      try { ajoutes.push({ nom: f.name, taille: f.size, dataUrl: await lireDataUrl(f) }); total += f.size; } catch { msg = `« ${f.name} » est illisible.`; }
    }
    setProbleme(msg);
    if (ajoutes.length > 0) setFichiers((c) => [...c, ...ajoutes]);
  }

  const envoi = useEnvoi(
    (corps: string, pieces: PieceEnvoyee[]) => apiSignalements.ecrire(issueId, { body: corps, notify: aviser, files: pieces }),
    () => { setTexte(''); setFichiers([]); setProbleme(null); rafraichir(`issue-thread:${issueId}`); rafraichir('issues'); onEnvoye?.(); },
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
      {!sansReponse && (<div className={`sig-msg-form${depot ? ' depot' : ''}`}
        onDragOver={(e) => { e.preventDefault(); setDepot(true); }} onDragLeave={() => setDepot(false)}
        onDrop={(e) => { e.preventDefault(); setDepot(false); void ajouter(Array.from(e.dataTransfer.files)); }}>
        <textarea rows={compact ? 2 : 3} value={texte} maxLength={8000} onChange={(e) => setTexte(e.target.value)} aria-label="Votre réponse"
          onPaste={(e) => {
            const imgs = Array.from(e.clipboardData?.files ?? []).filter((f) => f.type.startsWith('image/'));
            if (imgs.length === 0) return;
            e.preventDefault();
            const h = new Date().toISOString().slice(11, 19).replace(/:/g, '');
            void ajouter(imgs.map((f, i) => new File([f], f.name && EXT_OK.test(f.name) ? f.name
              : `capture-${h}-${i + 1}.${f.type.split('/')[1] === 'jpeg' ? 'jpg' : f.type.split('/')[1] || 'png'}`, { type: f.type })));
          }}
          placeholder={clavier ? 'Votre réponse…' : 'Votre réponse ou votre précision… (vous pouvez coller une image avec Ctrl+V ou déposer un fichier ici)'} />
        {clavier?.(texte, setTexte)}
        {fichiers.length > 0 && (
          <div className="sig-doc-list" style={{ marginTop: '.4rem' }}>
            {fichiers.map((f, i) => (
              <span key={i} className="sig-chip">
                <span className="sig-chip-name">{f.nom}</span><span className="sig-muted">{taille(f.taille)}</span>
                <button type="button" className="sig-chip-x" aria-label={`Retirer ${f.nom}`} title="Retirer" onClick={() => setFichiers((c) => c.filter((_, j) => j !== i))}>✕</button>
              </span>
            ))}
          </div>
        )}
        {probleme && <div className="sig-err" role="alert" style={{ marginTop: '.4rem' }}>{probleme}</div>}
        <div className="sig-row">
          <button type="button" className="sig-btn" disabled={envoi.enCours || !peutEnvoyer}
            onClick={() => void envoi.lancer(texte, fichiers.map((f) => ({ fileName: f.nom, dataUrl: f.dataUrl })))}>
            {envoi.enCours ? 'Envoi…' : 'Envoyer'}
          </button>
          {!clavier && (
            <button type="button" className="sig-btn sec" disabled={envoi.enCours || fichiers.length >= MAX_FICHIERS} onClick={() => entree.current?.click()}>
              Joindre
            </button>
          )}
          <input ref={entree} type="file" multiple hidden onChange={(e) => { void ajouter(Array.from(e.target.files ?? [])); e.target.value = ''; }} />
          <label className="sig-check">
            <input type="checkbox" checked={aviser} onChange={(e) => setAviser(e.target.checked)} />
            Aviser l’autre personne par courriel
          </label>
          {envoi.erreur != null && <span className="sig-err-text" role="alert">{messageErreur(envoi.erreur)}</span>}
        </div>
        {!clavier && <div className="sig-muted" style={{ marginTop: '.25rem' }}>Jusqu’à {MAX_FICHIERS} fichiers de {mo(limites.fichierMessage)} ({mo(limites.message)} au total) : images, PDF, Word, Excel, CSV, texte (.txt).</div>}
      </div>)}
    </div>
  );
}
