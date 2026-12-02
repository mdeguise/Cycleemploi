/* Fichier généré depuis D:\Github\Signalements 45061ee — ne pas modifier ici (outils\Sync-Signalements.ps1). */
import { Fragment, useEffect, useRef, useState } from 'react';
import { apiSignalements, messageErreur, type Signalement, type StatutSignalement, type TypeSignalement } from './api';
import { config } from './config';
import { decrireEcran, instantane, referenceCourante } from './contexte';
import { useDialogue } from './Dialogue';
import { rafraichir, useDonnees, useEnvoi } from './donnees';
import { FilEchange, type RenduClavier } from './FilEchange';
import { LIBELLE_STATUT, dateHeure, estOuvert, lireDataUrl, repliedSince, taille, turnOf, waitingForMe } from './regles';
import './signalements.css';

const MAX_CAPTURES = 4;
// Mêmes limites que le serveur : 3 documents de 5 Mo, 15 Mo de pièces jointes au total.
const MAX_DOCS = 3;
const MAX_OCTETS_DOC = 5 * 1024 * 1024;
const MAX_TOTAL = 15 * 1024 * 1024;
/** Un fichier sans point (rapport d'Apropos) est aussi accepté ; le serveur reconnaît son contenu. */
const EXT_DOC = /^[^.]+$|\.(pdf|docx?|xlsx?|txt)$/i;
/** Au-delà, une capture passe en JPEG : le texte reste lisible et l'envoi léger. */
const SEUIL_PNG = 1.5 * 1024 * 1024;
const LARGEUR_MAX = 1920;

type Doc = { nom: string; taille: number; dataUrl: string };
type Champ = 'title' | 'description' | 'expected';
const octets = (dataUrl: string) => Math.round((dataUrl.length - dataUrl.indexOf(',') - 1) * 0.75);

const TYPES: { code: TypeSignalement; libelle: string; aide: string }[] = [
  { code: 'BUG', libelle: 'Quelque chose ne fonctionne pas', aide: 'Une erreur, un écran vide, un résultat faux.' },
  { code: 'IMPROVEMENT', libelle: 'Une amélioration', aide: 'Il manque quelque chose, ou ce serait plus simple autrement.' },
  { code: 'QUESTION', libelle: 'Une question', aide: 'Je ne comprends pas un écran ou un comportement.' },
];

export function PastilleStatut({ statut }: { statut: StatutSignalement }) {
  return <span className={`sig-badge s-${statut}`}>{LIBELLE_STATUT[statut]}</span>;
}

/**
 * La fenêtre « Signaler un problème » : le formulaire (nouveau signalement, ou correction d'un signalement encore
 * ouvert), « Mes signalements » avec le fil « Échange » et « C'est réglé / Ce n'est pas réglé ».
 * La personne décrit ce qu'elle voit ; l'écran, la version, le navigateur et les dernières erreurs partent seuls.
 * Les captures se collent avec Ctrl+V ; un document copié dans l'explorateur aussi.
 */
export function FenetreSignalement({ onClose, modifier, ouvrirMesSignalements, routeLabel, roles, clavier }: {
  onClose: () => void;
  /** Un signalement encore ouvert à corriger au lieu d'en faire un nouveau. */
  modifier?: Signalement | null;
  /** Ouvrir « Mes signalements » déplié sur ce numéro (lien ?issue=N d'un courriel, ou bouton orange). */
  ouvrirMesSignalements?: number | null;
  /** Nom simple de l'écran ouvert (la route). */
  routeLabel?: string;
  /** Les rôles de la personne, gardés dans le contexte technique. */
  roles?: string[];
  /** Postes POS : clavier à l'écran lié au champ en cours. */
  clavier?: RenduClavier;
}) {
  const cfg = config();
  const [edition, setEdition] = useState<Signalement | null>(modifier ?? null);
  const [vue, setVue] = useState<'form' | 'mine' | 'sent'>(ouvrirMesSignalements != null ? 'mine' : 'form');
  const [gardeImages, setGardeImages] = useState<number[]>(modifier?.images.map((i) => i.imageId) ?? []);
  const [gardeDocs, setGardeDocs] = useState<number[]>(modifier?.files.map((f) => f.fileId) ?? []);
  const [type, setType] = useState<TypeSignalement>(modifier?.type ?? 'BUG');
  const [titre, setTitre] = useState(modifier?.title ?? '');
  const [description, setDescription] = useState(modifier?.description ?? '');
  const [attendu, setAttendu] = useState(modifier?.expected ?? '');
  const [captures, setCaptures] = useState<string[]>([]);
  const [docs, setDocs] = useState<Doc[]>([]);
  const [depot, setDepot] = useState(false);
  const [erreur, setErreur] = useState<string | null>(null);
  const [envoye, setEnvoye] = useState<Signalement | null>(null);
  const [voirContexte, setVoirContexte] = useState(false);
  const [champ, setChamp] = useState<Champ>('title');
  const entreeImage = useRef<HTMLInputElement>(null);
  const entreeDoc = useRef<HTMLInputElement>(null);
  const mes = useDonnees<Signalement[]>('issues:mine', apiSignalements.mes);
  const enAttente = waitingForMe(mes.data).length;

  // Figé à l'ouverture : c'est l'état de l'écran que la personne voulait signaler.
  const [contexte] = useState(() => instantane(cfg.app, roles));
  const [ecran] = useState(() => decrireEcran(cfg.appLabel, routeLabel));
  const [reference] = useState(() => referenceCourante());

  async function ajouterImages(fichiers: Iterable<File>) {
    setErreur(null);
    const ajoutees: string[] = [];
    for (const f of fichiers) {
      if (!f.type.startsWith('image/')) continue;
      try { ajoutees.push(await preparerCapture(f)); } catch { setErreur(`Image illisible : ${f.name || 'capture collée'}.`); }
    }
    setCaptures((c) => {
      const toutes = [...c, ...ajoutees];
      if (toutes.length + gardeImages.length > MAX_CAPTURES) setErreur(`Au plus ${MAX_CAPTURES} captures par signalement.`);
      return toutes.slice(0, Math.max(0, MAX_CAPTURES - gardeImages.length));
    });
  }

  async function ajouterDocs(fichiers: Iterable<File>) {
    setErreur(null);
    const ajoutes: Doc[] = [];
    let probleme: string | null = null;
    for (const f of fichiers) {
      if (!EXT_DOC.test(f.name)) { probleme = `« ${f.name} » : documents acceptés = PDF, Word (.doc, .docx), Excel (.xls, .xlsx) et texte (.txt).`; continue; }
      if (f.size > MAX_OCTETS_DOC) { probleme = `« ${f.name} » dépasse 5 Mo (${taille(f.size)}).`; continue; }
      if (f.size === 0) { probleme = `« ${f.name} » est vide.`; continue; }
      try { ajoutes.push({ nom: f.name, taille: f.size, dataUrl: await lireDataUrl(f) }); } catch { probleme = `« ${f.name} » est illisible.`; }
    }
    setDocs((d) => {
      const tous = [...d, ...ajoutes.filter((a) => !d.some((x) => x.nom === a.nom && x.taille === a.taille))];
      if (tous.length + gardeDocs.length > MAX_DOCS) probleme = `Au plus ${MAX_DOCS} documents par signalement.`;
      if (probleme) setErreur(probleme);
      return tous.slice(0, Math.max(0, MAX_DOCS - gardeDocs.length));
    });
  }

  // Ctrl+V n'importe où dans la fenêtre (hors fil « Échange », qui a le sien) : une capture collée devient une pièce
  // jointe — un document PDF, Word ou Excel copié dans l'explorateur aussi.
  const ajoutsRef = useRef({ ajouterImages, ajouterDocs });
  ajoutsRef.current = { ajouterImages, ajouterDocs };
  useEffect(() => {
    if (vue !== 'form' || clavier) return;
    function coller(ev: ClipboardEvent) {
      const tous = Array.from(ev.clipboardData?.files ?? []);
      const images = tous.filter((f) => f.type.startsWith('image/'));
      const documents = tous.filter((f) => !f.type.startsWith('image/') && EXT_DOC.test(f.name));
      if (images.length) { ev.preventDefault(); void ajoutsRef.current.ajouterImages(images); }
      if (documents.length) { ev.preventDefault(); void ajoutsRef.current.ajouterDocs(documents); }
    }
    window.addEventListener('paste', coller);
    return () => window.removeEventListener('paste', coller);
  }, [vue, clavier]);

  const dialogue = useDialogue(onClose);

  function commencerModification(s: Signalement) {
    setEdition(s); setType(s.type); setTitre(s.title); setDescription(s.description); setAttendu(s.expected ?? '');
    setGardeImages(s.images.map((i) => i.imageId)); setGardeDocs(s.files.map((f) => f.fileId));
    setCaptures([]); setDocs([]); setErreur(null); setVue('form');
  }

  const envoi = useEnvoi(async () => {
    if (edition) {
      const retirees = [...edition.images.map((i) => i.imageId).filter((i) => !gardeImages.includes(i)),
        ...edition.files.map((f) => f.fileId).filter((i) => !gardeDocs.includes(i))];
      return apiSignalements.modifier(edition.issueId, {
        type, title: titre.trim(), description: description.trim(), expected: attendu.trim() || null, removeAttachmentIds: retirees,
        captures: captures.map((dataUrl) => ({ dataUrl })), files: docs.map((d) => ({ fileName: d.nom, dataUrl: d.dataUrl })),
      });
    }
    return apiSignalements.creer({
      type, title: titre.trim(), description: description.trim(), expected: attendu.trim() || null,
      app: cfg.app ?? null, screen: ecran, reference, context: JSON.stringify(contexte, null, 2),
      captures: captures.map((dataUrl) => ({ dataUrl })), files: docs.map((d) => ({ fileName: d.nom, dataUrl: d.dataUrl })),
    });
  }, (s) => { setEnvoye(s); setVue('sent'); rafraichir('issues'); });

  function envoyer() {
    if (!titre.trim() || !description.trim()) { setErreur('Un titre et une description sont nécessaires.'); return; }
    const gardes = edition ? edition.files.filter((f) => gardeDocs.includes(f.fileId)).reduce((s, f) => s + f.size, 0) : 0;
    const total = gardes + captures.reduce((s, c) => s + octets(c), 0) + docs.reduce((s, d) => s + d.taille, 0);
    if (total > MAX_TOTAL) { setErreur(`Les pièces jointes font ${taille(total)} : le maximum est de 15 Mo au total. Retirez-en une.`); return; }
    setErreur(null);
    void envoi.lancer();
  }

  const valeurs: Record<Champ, [string, (v: string) => void]> = {
    title: [titre, setTitre], description: [description, setDescription], expected: [attendu, setAttendu],
  };
  const focus = (c: Champ) => ({ onFocus: () => setChamp(c), onClick: () => setChamp(c), className: clavier && champ === c ? 'sig-focus' : undefined });
  const titreFenetre = vue === 'sent' ? (edition ? 'Signalement modifié' : 'Signalement envoyé')
    : vue === 'mine' ? 'Mes signalements' : edition ? `Modifier le signalement #${edition.issueId}` : 'Signaler un problème';
  const erreurAffichee = erreur ?? (envoi.erreur != null ? messageErreur(envoi.erreur) : null);

  return (
    <div className="sig-overlay" onClick={onClose}>
      <div ref={dialogue} tabIndex={-1} className={`sig-modal${vue === 'mine' ? ' mine' : ''}${clavier ? ' touch' : ''}`}
        onClick={(e) => e.stopPropagation()} role="dialog" aria-modal="true" aria-labelledby="sig-modal-title">
        <div className="sig-modal-h">
          <span className="sig-flag" aria-hidden>⚑</span>
          <h2 id="sig-modal-title">{titreFenetre}</h2>
          <button type="button" className="sig-btn sec sig-right" onClick={onClose}>Fermer</button>
        </div>

        <div className="sig-modal-b">
          {vue === 'sent' && envoye && (
            <div className="sig-ok" role="status">
              {edition
                ? <>Le signalement <strong>#{envoye.issueId}</strong> est modifié ; l’équipe en est avisée.</>
                : <>Merci. Votre signalement porte le <strong>numéro {envoye.issueId}</strong>. L’équipe en est avisée. Vous pouvez suivre son statut et lire les réponses depuis ce même bouton, sous « Mes signalements ».</>}
            </div>
          )}
          {vue === 'mine' && (
            <>
              <div className="sig-mine-top">
                <button type="button" className="sig-btn" onClick={() => { setEdition(null); setVue('form'); }}>+ Nouveau signalement</button>
              </div>
              <MesSignalements ouvert={ouvrirMesSignalements ?? null} onModifier={commencerModification} clavier={clavier} />
            </>
          )}
          {vue === 'form' && (
            <div className="sig-form">
              {erreurAffichee && <div className="sig-err" role="alert">{erreurAffichee}</div>}
              {edition && (
                <div className="sig-muted">Vous modifiez le signalement #{edition.issueId} ({LIBELLE_STATUT[edition.status]}). Son statut ne change pas ; l’équipe est avisée.
                  Vous pouvez ajouter des images, des documents et des précisions. L’écran et le contexte captés au départ ne changent pas.</div>
              )}
              <div className="sig-types" role="radiogroup" aria-label="Type de signalement">
                {TYPES.map((t) => (
                  <label key={t.code} className={type === t.code ? 'active' : ''}>
                    <input type="radio" name="sig-type" checked={type === t.code} onChange={() => setType(t.code)} />
                    <span className="sig-type-label">{t.libelle}</span>
                    {!clavier && <span className="sig-muted">{t.aide}</span>}
                  </label>
                ))}
              </div>

              <div>
                <label className="sig-label" htmlFor="sig-titre">Titre court</label>
                <input id="sig-titre" type="text" autoFocus={!clavier} maxLength={200} value={titre} onChange={(e) => setTitre(e.target.value)}
                  placeholder="Ex. : le total ne se met pas à jour" {...focus('title')} />
              </div>

              <div className="sig-two">
                <div>
                  <label className="sig-label" htmlFor="sig-desc">Que s’est-il passé ?</label>
                  <textarea id="sig-desc" rows={clavier ? 2 : 5} value={description} onChange={(e) => setDescription(e.target.value)}
                    placeholder="Ce que vous faisiez, dans l’ordre, et ce que vous avez vu." {...focus('description')} />
                </div>
                <div>
                  <label className="sig-label" htmlFor="sig-attendu">À quoi vous attendiez-vous ? <span className="sig-muted">(facultatif)</span></label>
                  <textarea id="sig-attendu" rows={clavier ? 2 : 5} value={attendu} onChange={(e) => setAttendu(e.target.value)}
                    placeholder="Ce qui aurait dû se produire." {...focus('expected')} />
                </div>
              </div>

              {clavier ? (
                <div className="sig-kb">{clavier(valeurs[champ][0], valeurs[champ][1])}</div>
              ) : (
                <div className="sig-two">
                  <div>
                    <span className="sig-label">Captures d’écran <span className="sig-muted">(facultatif, {MAX_CAPTURES} au plus)</span></span>
                    <div className="sig-captures">
                      {edition && edition.images.filter((im) => gardeImages.includes(im.imageId)).map((im) => (
                        <figure key={`k${im.imageId}`}>
                          <img src={apiSignalements.urlImage(edition.issueId, im.imageId)} alt={`Capture ${im.imageId}`} />
                          <button type="button" className="sig-remove" title="Retirer cette capture" aria-label="Retirer cette capture"
                            onClick={() => setGardeImages((k) => k.filter((x) => x !== im.imageId))}>✕</button>
                        </figure>
                      ))}
                      {captures.map((c, i) => (
                        <figure key={i}>
                          <img src={c} alt={`Capture ${i + 1}`} />
                          <button type="button" className="sig-remove" title="Retirer cette capture" aria-label="Retirer cette capture"
                            onClick={() => setCaptures((cs) => cs.filter((_, j) => j !== i))}>✕</button>
                        </figure>
                      ))}
                      {gardeImages.length + captures.length < MAX_CAPTURES && (
                        <button type="button" className="sig-capture-add" onClick={() => entreeImage.current?.click()}>
                          <span>Coller avec <kbd>Ctrl</kbd>+<kbd>V</kbd></span>
                          <span className="sig-muted">ou cliquer pour choisir une image</span>
                        </button>
                      )}
                    </div>
                    <input ref={entreeImage} type="file" accept="image/png,image/jpeg,image/webp" multiple hidden
                      onChange={(e) => { if (e.target.files) void ajouterImages(Array.from(e.target.files)); e.target.value = ''; }} />
                  </div>
                  <div>
                    <span className="sig-label">Documents <span className="sig-muted">(facultatif : PDF, Word, Excel ou texte — {MAX_DOCS} au plus, 5 Mo chacun)</span></span>
                    <div className={`sig-docs${depot ? ' depot' : ''}`}
                      onDragOver={(e) => { e.preventDefault(); setDepot(true); }} onDragLeave={() => setDepot(false)}
                      onDrop={(e) => { e.preventDefault(); setDepot(false); void ajouterDocs(Array.from(e.dataTransfer.files)); }}>
                      {edition && edition.files.filter((f) => gardeDocs.includes(f.fileId)).map((f) => (
                        <span key={`kf${f.fileId}`} className="sig-chip" title={f.fileName}>
                          <span className="sig-chip-name">{f.fileName}</span><span className="sig-muted">{taille(f.size)}</span>
                          <button type="button" className="sig-chip-x" title="Retirer ce document" aria-label={`Retirer ${f.fileName}`}
                            onClick={() => setGardeDocs((k) => k.filter((x) => x !== f.fileId))}>✕</button>
                        </span>
                      ))}
                      {docs.map((d, i) => (
                        <span key={`${d.nom}-${i}`} className="sig-chip" title={d.nom}>
                          <span className="sig-chip-name">{d.nom}</span><span className="sig-muted">{taille(d.taille)}</span>
                          <button type="button" className="sig-chip-x" title="Retirer ce document" aria-label={`Retirer ${d.nom}`}
                            onClick={() => setDocs((ds) => ds.filter((_, j) => j !== i))}>✕</button>
                        </span>
                      ))}
                      {gardeDocs.length + docs.length < MAX_DOCS && (
                        <button type="button" className="sig-btn sec" onClick={() => entreeDoc.current?.click()}>Joindre un document</button>
                      )}
                      {gardeDocs.length + docs.length === 0 && <span className="sig-muted">ou glissez-le ici, ou collez-le avec <kbd>Ctrl</kbd>+<kbd>V</kbd></span>}
                    </div>
                    <input ref={entreeDoc} type="file" multiple hidden
                      onChange={(e) => { if (e.target.files) void ajouterDocs(Array.from(e.target.files)); e.target.value = ''; }} />
                  </div>
                </div>
              )}

              {!edition && (
                <div className="sig-context">
                  <button type="button" className="sig-link" onClick={() => setVoirContexte((v) => !v)} aria-expanded={voirContexte}>
                    ⓘ Joint automatiquement : {ecran}{reference ? ` · ${reference}` : ''}
                    {contexte.recentErrors.length > 0 && ` · ${contexte.recentErrors.length} erreur(s) récente(s)`}
                    {voirContexte ? ' — masquer' : ' — détails'}
                  </button>
                  {voirContexte && <pre>{JSON.stringify(contexte, null, 2)}</pre>}
                </div>
              )}
            </div>
          )}
        </div>

        <div className="sig-modal-f">
          {vue === 'sent' ? (
            <>
              <button type="button" className="sig-btn sec" onClick={() => setVue('mine')}>Mes signalements</button>
              <span className="sig-spacer" />
              <button type="button" className="sig-btn" onClick={onClose}>Fermer</button>
            </>
          ) : (
            <>
              <button type="button" className="sig-btn sec" onClick={() => setVue(vue === 'mine' ? 'form' : 'mine')}>
                {vue === 'mine' ? (edition ? 'Retour à la correction' : 'Nouveau signalement') : (
                  <>Mes signalements{enAttente > 0 && <span className="sig-count" title={`${enAttente} en attente de votre réponse`}>{enAttente}</span>}</>
                )}
              </button>
              <span className="sig-spacer" />
              {vue === 'form' && (
                <button type="button" className="sig-btn" onClick={envoyer} disabled={envoi.enCours}>
                  {envoi.enCours ? 'Envoi…' : edition ? 'Enregistrer les changements' : 'Envoyer'}
                </button>
              )}
            </>
          )}
        </div>
      </div>
    </div>
  );
}

/** Ce qui a été signalé au départ (texte, captures, documents), affiché avec l'échange — à hauteur limitée pour que la
 * zone de réponse reste à l'écran. */
export function Original({ s }: { s: Signalement }) {
  return (
    <div className="sig-original">
      <div className="sig-original-h">Votre signalement d’origine <span className="sig-muted">— {dateHeure(s.createdUtc)}{s.screen ? ` · écran : ${s.screen}` : ''}</span></div>
      <div className="sig-prewrap">{s.description}</div>
      {s.expected && <><div className="sig-original-sub">Ce qui était attendu</div><div className="sig-prewrap">{s.expected}</div></>}
      {s.images.length > 0 && (
        <div className="sig-msg-files">
          <div>{s.images.map((img, i) => {
            const u = apiSignalements.urlImage(s.issueId, img.imageId);
            return <a key={img.imageId} href={u} target="_blank" rel="noreferrer" title="Ouvrir en taille réelle"><img className="sig-msg-img" src={u} alt={`Capture ${i + 1}`} /></a>;
          })}</div>
        </div>
      )}
      {s.files.length > 0 && (
        <div className="sig-doc-list" style={{ marginTop: '.35rem' }}>
          {s.files.map((f) => (
            <a key={f.fileId} className="sig-chip" href={apiSignalements.urlDocument(s.issueId, f.fileId)} title="Télécharger">
              <span aria-hidden>⭳</span><span className="sig-chip-name">{f.fileName}</span><span className="sig-muted">{taille(f.size)}</span>
            </a>
          ))}
        </div>
      )}
    </div>
  );
}

/** Les signalements de la personne : à qui le tour (les siens en haut), statut, résolution, échange, correction. */
function MesSignalements({ ouvert, onModifier, clavier }: { ouvert: number | null; onModifier: (s: Signalement) => void; clavier?: RenduClavier }) {
  const q = useDonnees<Signalement[]>('issues:mine', apiSignalements.mes);
  const [fil, setFil] = useState<number | null>(ouvert);
  // Ouvert depuis un lien : le signalement visé est déplié et amené à l'écran.
  useEffect(() => {
    if (ouvert && q.data) document.getElementById(`sig-mine-${ouvert}`)?.scrollIntoView({ block: 'nearest' });
  }, [ouvert, q.data]);
  if (q.isLoading) return <p className="sig-muted">Chargement…</p>;
  if (q.isError) return <div className="sig-err" role="alert">{messageErreur(q.error)}</div>;
  if (ouvert && q.data && !q.data.some((s) => s.issueId === ouvert))
    return <p className="sig-muted">Le signalement #{ouvert} n’est pas parmi les vôtres : seule la personne qui l’a fait et les administrateurs peuvent l’ouvrir.</p>;
  const ordre = (s: Signalement) => (turnOf(s) === 'vous' ? 0 : turnOf(s) === 'equipe' ? 1 : 2);
  const lignes = [...(q.data ?? [])].sort((a, b) => ordre(a) - ordre(b));
  if (!lignes.length) return <p className="sig-muted">Vous n’avez encore rien signalé.</p>;
  const aMoi = lignes.filter((s) => turnOf(s) === 'vous').length;
  return (
    <div className="sig-table-wrap">
      <p className="sig-muted" style={{ margin: '0 0 .4rem' }}>
        {aMoi === 0 ? 'Rien n’attend votre réponse.' : `${aMoi} signalement(s) attendent votre réponse (en haut de la liste).`} Dès que vous répondez, le signalement passe « Chez l’équipe » : inutile de recommencer.
      </p>
      <table className="sig-table">
        <thead><tr><th>No</th><th>Date</th><th>Titre</th><th>Statut</th><th>À qui le tour</th><th>Suivi</th><th></th></tr></thead>
        <tbody>
          {lignes.map((s) => {
            const tour = turnOf(s);
            return (
              <Fragment key={s.issueId}>
                <tr id={`sig-mine-${s.issueId}`} className={fil === s.issueId ? 'open' : ''}>
                  <td>#{s.issueId}</td>
                  <td className="sig-nowrap">{dateHeure(s.createdUtc)}</td>
                  <td>{s.title}</td>
                  <td><PastilleStatut statut={s.status} /></td>
                  <td>{tour === 'vous'
                    ? <span className="sig-badge sig-tour-vous">{s.status === 'A_VALIDER' ? 'À vous : à confirmer' : 'À vous : question'}</span>
                    : tour === 'equipe' ? <span className="sig-badge sig-tour-equipe">{repliedSince(s) ? 'Chez l’équipe : réponse reçue' : 'Chez l’équipe'}</span> : ''}</td>
                  <td className="sig-prewrap sig-muted">{s.resolution}</td>
                  <td className="sig-nowrap">
                    <button type="button" className={`sig-btn sec sm${tour === 'vous' ? ' reply' : ''}`} aria-expanded={fil === s.issueId}
                      title="Ce qui s’est dit et décidé ; vous pouvez répondre ici" onClick={() => setFil(fil === s.issueId ? null : s.issueId)}>
                      Échange{s.messageCount > 0 ? ` (${s.messageCount})` : ''}
                    </button>
                    {estOuvert(s.status) && !clavier && (
                      <button type="button" className="sig-btn sec sm" style={{ marginLeft: '.35rem' }}
                        title="Pas encore fermé : vous pouvez ajouter des images ou compléter le texte" onClick={() => onModifier(s)}>Modifier</button>
                    )}
                  </td>
                </tr>
                {fil === s.issueId && (
                  <tr className="sig-thread-row"><td colSpan={7}>
                    <Original s={s} />
                    {s.status === 'A_VALIDER' && <ConfirmerCorrectif issueId={s.issueId} />}
                    {repliedSince(s) && <p className="sig-muted">Votre réponse est enregistrée : c’est à l’équipe de la traiter.</p>}
                    <FilEchange issueId={s.issueId} nomDemandeur={s.createdByName ?? s.createdBySam} compact clavier={clavier} />
                  </td></tr>
                )}
              </Fragment>
            );
          })}
        </tbody>
      </table>
    </div>
  );
}

/** « C'est réglé » / « Ce n'est pas réglé » sur un correctif livré. « C'est réglé » ferme le signalement (Corrigé) ;
 * « Ce n'est pas réglé » le renvoie à l'équipe, avec ce qui ne va pas écrit dans l'échange. */
export function ConfirmerCorrectif({ issueId }: { issueId: number }) {
  const [pasRegle, setPasRegle] = useState(false);
  const envoi = useEnvoi((regle: boolean) => apiSignalements.confirmer(issueId, regle), (_r, regle) => {
    if (!regle) setPasRegle(true);
    rafraichir('issues');
    rafraichir(`issue-thread:${issueId}`);
  });
  if (pasRegle)
    return <div className="sig-confirm" role="status">C’est noté : le signalement retourne à l’équipe. Expliquez ce qui ne va pas encore dans l’échange ci-dessous.</div>;
  return (
    <div className="sig-confirm">
      <span><strong>Le correctif est livré.</strong> Vérifiez, puis répondez :</span>
      <button type="button" className="sig-btn ok" disabled={envoi.enCours} onClick={() => void envoi.lancer(true)}>✓ C’est réglé</button>
      <button type="button" className="sig-btn sec" disabled={envoi.enCours} onClick={() => void envoi.lancer(false)}>Ce n’est pas réglé</button>
      {envoi.erreur != null && <span className="sig-err-text" role="alert">{messageErreur(envoi.erreur)}</span>}
    </div>
  );
}

/** Réduit une capture trop grande et la convertit en data URL — PNG si elle est assez légère, sinon JPEG. */
async function preparerCapture(f: File): Promise<string> {
  const image = await createImageBitmap(f);
  const ratio = Math.min(1, LARGEUR_MAX / image.width);
  const canvas = document.createElement('canvas');
  canvas.width = Math.round(image.width * ratio);
  canvas.height = Math.round(image.height * ratio);
  canvas.getContext('2d')!.drawImage(image, 0, 0, canvas.width, canvas.height);
  image.close();
  const enBlob = (mime: string, qualite?: number) =>
    new Promise<Blob>((ok, ko) => canvas.toBlob((b) => (b ? ok(b) : ko(new Error('conversion'))), mime, qualite));
  const png = await enBlob('image/png');
  return lireDataUrl(png.size <= SEUIL_PNG ? png : await enBlob('image/jpeg', 0.9));
}
