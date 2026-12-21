/* Fichier généré depuis D:\Github\Signalements bda7dc6 — ne pas modifier ici (outils\Sync-Signalements.ps1). */
import { Fragment, useEffect, useRef, useState } from 'react';
import { apiSignalements, messageErreur, type Moi, type Personne, type Signalement, type StatutSignalement, type TypeSignalement } from './api';
import { ChoixPersonnes, CoDemandeurs } from './CoDemandeurs';
import { config } from './config';
import { decrireEcran, instantane, referenceCourante } from './contexte';
import { useDialogue } from './Dialogue';
import { rafraichir, useDonnees, useEnvoi } from './donnees';
import { FilEchange, type RenduClavier } from './FilEchange';
import { ListePieces, MAX_FICHIERS, useColler, usePieces } from './pieces';
import { AnalyseDemandeur } from './AnalyseImpact';
import { LIBELLE_STATUT, LIBELLE_TYPE, LIMITES, mo, analyseAApprouver, dateHeure, estOuvert, lireDataUrl, repliedSince, statutDemandeur, taille, turnOf, waitingForMe } from './regles';
import './signalements.css';

const MAX_CAPTURES = 4;
// 3 documents au plus ; leurs tailles viennent du serveur (moi.limites).
const MAX_DOCS = 3;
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

const CLASSE_DEMANDEUR = { 'À vous': 'sig-tour-vous', 'Chez l’équipe': 'sig-tour-equipe', 'Réglé': 's-FIXED', 'Fermé': 's-REJECTED' } as const;

/** Le statut tel que le lit la personne qui a signalé : À vous, Chez l'équipe, Réglé ou Fermé. */
export function PastilleDemandeur({ s }: { s: Signalement }) {
  const libelle = statutDemandeur(s);
  return <span className={`sig-badge ${CLASSE_DEMANDEUR[libelle]}`}>{libelle}</span>;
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
  const [coDemandeurs, setCoDemandeurs] = useState<Personne[]>([]);
  const moi = useDonnees<Moi>('issues:moi', apiSignalements.moi);
  const limites = moi.data?.limites ?? LIMITES;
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
      if (f.size > limites.document) { probleme = `« ${f.name} » dépasse ${mo(limites.document)} (${taille(f.size)}).`; continue; }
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
      coRequesters: coDemandeurs.map((p) => p.sam),
    });
  }, (s) => { setEnvoye(s); setVue('sent'); rafraichir('issues'); });

  function envoyer() {
    if (!titre.trim() || !description.trim()) { setErreur('Un titre et une description sont nécessaires.'); return; }
    const gardes = edition ? edition.files.filter((f) => gardeDocs.includes(f.fileId)).reduce((s, f) => s + f.size, 0) : 0;
    const total = gardes + captures.reduce((s, c) => s + octets(c), 0) + docs.reduce((s, d) => s + d.taille, 0);
    if (total > limites.total) { setErreur(`Les pièces jointes font ${taille(total)} : le maximum est de ${mo(limites.total)} au total. Retirez-en une.`); return; }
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

        <div className={`sig-modal-b${vue === 'mine' ? ' deux' : ''}`}>
          {vue === 'sent' && envoye && (
            <div className="sig-ok" role="status">
              {edition
                ? <>Le signalement <strong>#{envoye.issueId}</strong> est modifié ; l’équipe en est avisée.</>
                : <>Merci. Votre signalement porte le <strong>numéro {envoye.issueId}</strong>. L’équipe en est avisée. Vous pouvez suivre son statut et lire les réponses depuis ce même bouton, sous « Mes signalements ».</>}
            </div>
          )}
          {vue === 'mine' && <MesSignalements ouvert={ouvrirMesSignalements ?? null} onModifier={commencerModification} clavier={clavier} />}
          {vue === 'form' && (
            <div className="sig-form">
              {erreurAffichee && <div className="sig-err" role="alert">{erreurAffichee}</div>}
              {edition && (
                <div className="sig-muted">Vous modifiez le signalement #{edition.issueId} ({moi.data?.admin ? LIBELLE_STATUT[edition.status] : statutDemandeur(edition)}). Son statut ne change pas ; l’équipe est avisée.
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
                    <span className="sig-label">Documents <span className="sig-muted">(facultatif : PDF, Word, Excel ou texte — {MAX_DOCS} au plus, {mo(limites.document)} chacun)</span></span>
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

              {!edition && moi.data?.coDemandeurs && !clavier && (
                <div>
                  <span className="sig-label">Co-demandeur(s) <span className="sig-muted">(facultatif : mêmes courriels, voient l’échange et peuvent répondre)</span></span>
                  <ChoixPersonnes choisies={coDemandeurs} onChange={setCoDemandeurs} />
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
                {vue === 'mine' ? (edition ? 'Retour à la correction' : '+ Nouveau signalement') : (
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
export function Original({ s, mien = true }: { s: Signalement; mien?: boolean }) {
  return (
    <div className="sig-original">
      <div className="sig-original-h">{mien ? 'Votre signalement d’origine' : `Signalement d’origine de ${s.createdByName ?? s.createdBySam}`} <span className="sig-muted">— {dateHeure(s.createdUtc)}{s.screen ? ` · écran : ${s.screen}` : ''}</span></div>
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

/** Les signalements de la personne (et ceux où elle est co-demandeur) : la liste à gauche, les siens à traiter en haut ;
 * à droite le dossier dans l'ordre des événements, les actions après le dernier. Après une réponse, le suivant qui
 * attend la personne s'ouvre de lui-même. */
const GROUPES = ['À confirmer : réglé ou pas', 'À répondre', 'Chez l’équipe', 'Réglés et fermés'];

function MesSignalements({ ouvert, onModifier, clavier }: { ouvert: number | null; onModifier: (s: Signalement) => void; clavier?: RenduClavier }) {
  const q = useDonnees<Signalement[]>('issues:mine', apiSignalements.mes);
  const moi = useDonnees<Moi>('issues:moi', apiSignalements.moi);
  const [choisi, setChoisi] = useState<number | null>(ouvert);
  const [avis, setAvis] = useState<string | null>(null);
  // Les correctifs à confirmer d'abord : ce sont eux qui portent « C'est réglé / Ce n'est pas réglé » (Carol, 2026-12-10 : sous
  // les questions, ils étaient hors de vue et la personne cherchait les boutons sur une question).
  const ordre = (s: Signalement) => (turnOf(s) === 'vous' ? (s.status === 'A_VALIDER' ? 0 : 1) : turnOf(s) === 'equipe' ? 2 : 3);
  const lignes = [...(q.data ?? [])].sort((a, b) => ordre(a) - ordre(b));
  const premier = lignes[0]?.issueId ?? null;
  useEffect(() => { if (choisi === null && premier !== null) setChoisi(premier); }, [choisi, premier]);
  useEffect(() => {
    if (choisi !== null) document.getElementById(`sig-mine-${choisi}`)?.scrollIntoView({ block: 'nearest' });
  }, [choisi, q.isSuccess]);
  if (q.isLoading) return <p className="sig-empty">Chargement…</p>;
  if (q.isError) return <div className="sig-err" role="alert">{messageErreur(q.error)}</div>;
  if (ouvert && q.data && !q.data.some((s) => s.issueId === ouvert))
    return <p className="sig-empty">Le signalement #{ouvert} n’est pas parmi les vôtres : seules les personnes qui le suivent et les administrateurs peuvent l’ouvrir.</p>;
  if (!lignes.length) return <p className="sig-empty">Vous n’avez encore rien signalé.</p>;
  const aMoi = lignes.filter((s) => turnOf(s) === 'vous');
  const s = lignes.find((x) => x.issueId === choisi) ?? lignes[0];
  const sam = moi.data?.sam.toLowerCase();
  const auteur = !!sam && s.createdBySam.toLowerCase() === sam;

  function choisir(id: number) { setChoisi(id); setAvis(null); }
  // « Suivant » : le prochain qui attend la personne, dans l'ordre de la liste, en revenant au début après le dernier
  // (« à répondre » puis « à confirmer »). Rien n'est enregistré : celui qu'on quitte reste en attente.
  const rang = aMoi.findIndex((x) => x.issueId === s.issueId);
  const apres = config().boutonSuivant ? (aMoi[rang + 1] ?? aMoi.find((x) => x.issueId !== s.issueId)) : undefined;
  // La personne vient de répondre au signalement <id> qui l'attendait : ouvrir le suivant, dans l'ordre de la liste.
  function suivant(id: number) {
    const i = aMoi.findIndex((x) => x.issueId === id);
    if (i < 0) return;
    const prochain = aMoi[i + 1] ?? aMoi.find((x) => x.issueId !== id);
    if (prochain) {
      setChoisi(prochain.issueId);
      setAvis(`Réponse au #${id} enregistrée. Voici le suivant (${aMoi.length - 1} à traiter).`);
    } else setAvis(`Réponse au #${id} enregistrée. Plus rien n’attend votre réponse.`);
  }

  return (
    <div className="sig-mine">
      <div className="sig-mine-list">
        <p className="sig-muted sig-mine-note">
          {aMoi.length === 0 ? 'Rien n’attend votre réponse.' : `${aMoi.length} signalement(s) attendent votre réponse (en haut).`} Dès que vous répondez, le signalement passe « Chez l’équipe ».
        </p>
        <ul className="sig-list">
          {lignes.map((x, i) => (<Fragment key={x.issueId}>
            {(i === 0 || ordre(lignes[i - 1]) !== ordre(x)) && (
              <li className="sig-groupe" role="presentation">{GROUPES[ordre(x)]} ({lignes.filter((y) => ordre(y) === ordre(x)).length})</li>
            )}
            <li id={`sig-mine-${x.issueId}`} className={x.issueId === s.issueId ? 'selected' : ''} onClick={() => choisir(x.issueId)}
              role="button" tabIndex={0} aria-current={x.issueId === s.issueId ? 'true' : undefined}
              onKeyDown={(e) => { if (e.key === 'Enter' || e.key === ' ') { e.preventDefault(); choisir(x.issueId); } }}>
              <span className="sig-no">#{x.issueId}</span>
              <span>
                <span className="sig-item-title">{x.title}</span>
                <span className="sig-muted">{dateHeure(x.createdUtc)} · {LIBELLE_TYPE[x.type]}</span>
              </span>
              <PastilleDemandeur s={x} />
            </li>
          </Fragment>))}
        </ul>
      </div>
      <div className="sig-mine-detail" key={s.issueId}>
        {avis && <div className="sig-ok" role="status">{avis}</div>}
        <div className="sig-mine-h">
          <h3>#{s.issueId} · {s.title}</h3>
          <PastilleDemandeur s={s} />
          {auteur && estOuvert(s.status) && !clavier && (
            <button type="button" className="sig-btn sec sm sig-right" title="Pas encore fermé : vous pouvez ajouter des images ou compléter le texte"
              onClick={() => onModifier(s)}>Modifier</button>
          )}
        </div>
        {moi.data?.coDemandeurs && <CoDemandeurs key={s.issueId} s={s} modifiable={auteur && estOuvert(s.status) && !clavier} />}
        <Original s={s} mien={auteur} />
        <FilEchange issueId={s.issueId} signalement={s} nomDemandeur={s.createdByName ?? s.createdBySam} compact clavier={clavier}
          montrerDernier={turnOf(s) === 'vous'} onEnvoye={() => suivant(s.issueId)}
          sansReponse={s.status === 'A_VALIDER' && !analyseAApprouver(s) && !repliedSince(s)}
          actions={<>
            {auteur && <AnalyseDemandeur s={s} />}
            {s.status !== 'A_VALIDER' && !analyseAApprouver(s) && turnOf(s) === 'vous' && (
              <p className="sig-muted">L’équipe attend votre réponse : écrivez-la ci-dessous. « C’est réglé » et « Ce n’est pas réglé » paraissent seulement sur un correctif livré.</p>
            )}
            {s.status === 'A_VALIDER' && !analyseAApprouver(s) && <ConfirmerCorrectif issueId={s.issueId} clavier={clavier} onFait={() => suivant(s.issueId)} />}
            {repliedSince(s) && turnOf(s) === 'equipe' && <p className="sig-muted">La réponse est enregistrée : c’est à l’équipe de la traiter.</p>}
          </>} />
        {apres && (
          <div className="sig-suivant">
            <button type="button" className="sig-btn sec" title="Passer au prochain sans répondre : celui-ci reste en attente"
              onClick={() => choisir(apres.issueId)}>Suivant →</button>
          </div>
        )}
      </div>
    </div>
  );
}

/** « C'est réglé » / « Ce n'est pas réglé » sur un correctif livré : le choix est obligatoire, avec un commentaire
 * (facultatif si c'est réglé, obligatoire sinon — PO Tool #137). Sur « À valider », c'est le seul moyen de répondre : la zone
 * de réponse libre est masquée (Carol, 2026-12-10 : une réponse sans décision restait en plan). « C'est réglé » ferme le
 * signalement ; « Ce n'est pas réglé » le renvoie à l'équipe avec le commentaire. */
export function ConfirmerCorrectif({ issueId, onFait, clavier }: { issueId: number; onFait?: () => void; clavier?: RenduClavier }) {
  const [choix, setChoix] = useState<null | 'regle' | 'pasRegle'>(null);
  const [texte, setTexte] = useState('');
  const pieces = usePieces(useDonnees<Moi>('issues:moi', apiSignalements.moi).data?.limites ?? LIMITES);
  const entree = useRef<HTMLInputElement>(null);
  const zone = useRef<HTMLDivElement>(null);
  useColler(zone, choix !== null, pieces.ajouter, true);
  const envoi = useEnvoi((regle: boolean, commentaire?: string) => apiSignalements.confirmer(issueId, regle, commentaire, pieces.aEnvoyer()), () => {
    setChoix(null); setTexte(''); pieces.vider();
    rafraichir('issues');
    rafraichir(`issue-thread:${issueId}`);
    onFait?.();
  });
  const erreur = envoi.erreur != null && <span className="sig-err-text" role="alert">{messageErreur(envoi.erreur)}</span>;
  if (choix) {
    const regle = choix === 'regle';
    return (
      <div ref={zone} className="sig-confirm sig-precision" onDragOver={(e) => e.preventDefault()}
        onDrop={(e) => { e.preventDefault(); void pieces.ajouter(Array.from(e.dataTransfer.files)); }}>
        <label className="sig-label" htmlFor={`sig-precision-${issueId}`}>
          {regle ? <>C’est réglé. Un commentaire ? <span className="sig-muted">(facultatif)</span></> : 'Ce n’est pas réglé : qu’est-ce qui ne va pas encore ?'}
        </label>
        <textarea id={`sig-precision-${issueId}`} rows={3} autoFocus={!clavier} maxLength={8000} value={texte} onChange={(e) => setTexte(e.target.value)} />
        {clavier?.(texte, setTexte)}
        <div className="sig-joint"><ListePieces pieces={pieces} /></div>
        <button type="button" className={`sig-btn${regle ? ' ok' : ''}`} disabled={envoi.enCours || (!regle && !texte.trim())}
          onClick={() => void envoi.lancer(regle, texte.trim() || undefined)}>
          {envoi.enCours ? 'Envoi…' : regle ? '✓ Confirmer : c’est réglé' : 'Envoyer à l’équipe'}
        </button>
        {!clavier && (
          <button type="button" className="sig-btn sec" disabled={envoi.enCours || pieces.fichiers.length >= MAX_FICHIERS} onClick={() => entree.current?.click()}>Joindre</button>
        )}
        <input ref={entree} type="file" multiple hidden onChange={(e) => { void pieces.ajouter(Array.from(e.target.files ?? [])); e.target.value = ''; }} />
        <button type="button" className="sig-btn sec" disabled={envoi.enCours} onClick={() => { setChoix(null); pieces.vider(); }}>Annuler</button>
        {!clavier && <span className="sig-muted">Ctrl+V colle une capture.</span>}
        {erreur}
      </div>
    );
  }
  return (
    <div className="sig-confirm">
      <span><strong>Le correctif est livré.</strong> Vérifiez, puis choisissez :</span>
      <button type="button" className="sig-btn ok" disabled={envoi.enCours}
        onClick={() => { if (config().regleEnUnClic) void envoi.lancer(true, undefined); else setChoix('regle'); }}>✓ C’est réglé</button>
      <button type="button" className="sig-btn sec" disabled={envoi.enCours} onClick={() => setChoix('pasRegle')}>Ce n’est pas réglé</button>
      {erreur}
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
