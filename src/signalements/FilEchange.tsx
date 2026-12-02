/* Fichier généré depuis D:\Github\Signalements 45061ee — ne pas modifier ici (outils\Sync-Signalements.ps1). */
import { useRef, useState, type ReactNode } from 'react';
import { apiSignalements, messageErreur, type MessageEchange, type PieceEnvoyee } from './api';
import { rafraichir, useDonnees, useEnvoi } from './donnees';
import { dateHeure, lireDataUrl, taille } from './regles';

/** Clavier à l'écran (postes POS sans clavier) : affiche les touches qui modifient `valeur`. */
export type RenduClavier = (valeur: string, changer: (v: string) => void) => ReactNode;

// 5 fichiers de 10 Mo par message, 20 Mo au total ; le serveur revérifie le type et le contenu.
const MAX_FICHIERS = 5;
const MAX_OCTETS = 10 * 1024 * 1024;
const MAX_TOTAL = 20 * 1024 * 1024;
const EXT_OK = /\.(png|jpe?g|gif|webp|pdf|docx?|xlsx?|csv|txt)$/i;
/** Un fichier sans extension (rapports d'Apropos) est accepté : le serveur reconnaît son contenu. */
const accepte = (nom: string) => EXT_OK.test(nom) || !nom.includes('.');
type EnAttente = { nom: string; taille: number; dataUrl: string };

/**
 * Fil « Échange » d'un signalement : ce qui s'est dit et décidé, gardé avec le signalement. Réponses du demandeur et de
 * l'équipe, courriels consignés, pièces jointes (bouton « Joindre », glisser-déposer, Ctrl+V d'une image). Écrire ici
 * avise l'autre côté par courriel (case décochable) ; la réponse reste dans le signalement, pas dans une boîte courriel.
 */
export function FilEchange({ issueId, nomDemandeur, compact, clavier }: {
  issueId: number;
  nomDemandeur?: string | null;
  compact?: boolean;
  clavier?: RenduClavier;
}) {
  const q = useDonnees<MessageEchange[]>(`issue-thread:${issueId}`, () => apiSignalements.messages(issueId));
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
      if (f.size > MAX_OCTETS) { msg = `« ${f.name} » dépasse 10 Mo.`; continue; }
      if (total + f.size > MAX_TOTAL) { msg = 'Les pièces jointes dépassent 20 Mo au total.'; continue; }
      try { ajoutes.push({ nom: f.name, taille: f.size, dataUrl: await lireDataUrl(f) }); total += f.size; } catch { msg = `« ${f.name} » est illisible.`; }
    }
    setProbleme(msg);
    if (ajoutes.length > 0) setFichiers((c) => [...c, ...ajoutes]);
  }

  const envoi = useEnvoi(
    (corps: string, pieces: PieceEnvoyee[]) => apiSignalements.ecrire(issueId, { body: corps, notify: aviser, files: pieces }),
    () => { setTexte(''); setFichiers([]); setProbleme(null); rafraichir(`issue-thread:${issueId}`); rafraichir('issues'); },
  );
  const lignes = q.data ?? [];
  const peutEnvoyer = texte.trim().length > 0 || fichiers.length > 0;
  return (
    <div className="sig-thread">
      {q.isLoading && <p className="sig-muted">Chargement…</p>}
      {q.isError && <div className="sig-err" role="alert">{messageErreur(q.error)}</div>}
      {!q.isLoading && !q.isError && lignes.length === 0 && (
        <p className="sig-muted">Aucun message pour l’instant. Écrivez ici : la réponse est gardée avec le signalement.</p>
      )}
      {lignes.map((m) => (
        <div key={m.messageId} className={`sig-msg ${m.fromTeam ? 'team' : 'req'}`}>
          <div className="sig-msg-h">
            <strong>{m.authorName ?? (m.fromTeam ? 'Équipe' : nomDemandeur ?? 'Demandeur')}</strong>
            <span className="sig-muted"> · {m.fromTeam ? 'équipe' : 'demandeur'}{m.channel === 'EMAIL' ? ' · courriel' : ''} · {dateHeure(m.createdUtc)}</span>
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
        </div>
      ))}
      <div className={`sig-msg-form${depot ? ' depot' : ''}`}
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
        {!clavier && <div className="sig-muted" style={{ marginTop: '.25rem' }}>Jusqu’à {MAX_FICHIERS} fichiers de 10 Mo (20 Mo au total) : images, PDF, Word, Excel, CSV, texte (.txt).</div>}
      </div>
    </div>
  );
}
