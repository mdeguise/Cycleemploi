/* Fichier généré depuis D:\Github\Signalements 2ef0301 — ne pas modifier ici (outils\Sync-Signalements.ps1). */
import { useEffect, useRef, useState, type RefObject } from 'react';
import { apiSignalements, messageErreur, type Signalement, type StatutSignalement } from './api';
import { config } from './config';
import { rafraichir, useDonnees, useEnvoi } from './donnees';
import { ConfirmerCorrectif, FenetreSignalement, PastilleStatut } from './FenetreSignalement';
import { FilEchange } from './FilEchange';
import { CoDemandeurs } from './CoDemandeurs';
import { LIBELLE_ANALYSE, LIBELLE_STATUT, LIBELLE_TYPE, analyseAApprouver, copierTexte, dateHeure, estDemandeur, estOuvert, exigeAnalyse, repliedSince, taille, turnOf } from './regles';
import { AnalyseDemandeur, AnalyseEquipe } from './AnalyseImpact';
import { useMoi } from './BoutonSignaler';
import './signalements.css';

// « À corriger » = nouveaux et en cours ; « À valider » = livrés, la personne qui a signalé confirme ;
// « Corrigés » = confirmés ; « Rejetés » = rejetés et doublons.
const FILTRES: { valeur: string; libelle: string }[] = [
  { valeur: 'open', libelle: 'À corriger' },
  { valeur: 'A_VALIDER', libelle: 'À valider' },
  { valeur: 'FIXED', libelle: 'Corrigés' },
  { valeur: 'rejected', libelle: 'Rejetés' },
  { valeur: '', libelle: 'Tous' },
];

/** Surligne dans l'écran les mots cherchés (API « CSS Custom Highlight » : le DOM de React n'est pas touché). */
function useSurlignage(racine: RefObject<HTMLElement | null>, terme: string) {
  useEffect(() => {
    const css = (window as unknown as { CSS?: { highlights?: Map<string, unknown> } }).CSS;
    const Surlignage = (window as unknown as { Highlight?: new (...r: Range[]) => unknown }).Highlight;
    if (!css?.highlights || !Surlignage || !racine.current) return;
    const mots = terme.split(/\s+/).map((w) => w.replace(/^#/, '').toLowerCase()).filter(Boolean);
    const el = racine.current;
    const peindre = () => {
      css.highlights!.delete('sig-recherche');
      if (mots.length === 0) return;
      const plages: Range[] = [];
      const parcours = document.createTreeWalker(el, NodeFilter.SHOW_TEXT);
      for (let n = parcours.nextNode(); n; n = parcours.nextNode()) {
        const t = (n.nodeValue ?? '').toLowerCase();
        for (const w of mots) for (let i = t.indexOf(w); i >= 0; i = t.indexOf(w, i + w.length)) {
          const r = document.createRange(); r.setStart(n, i); r.setEnd(n, i + w.length); plages.push(r);
        }
      }
      if (plages.length) css.highlights!.set('sig-recherche', new Surlignage(...plages));
    };
    peindre();
    let raf = 0;
    const mo = new MutationObserver(() => { cancelAnimationFrame(raf); raf = requestAnimationFrame(peindre); });
    mo.observe(el, { childList: true, subtree: true, characterData: true });
    return () => { mo.disconnect(); cancelAnimationFrame(raf); css.highlights!.delete('sig-recherche'); };
  }, [racine, terme]);
}

/**
 * L'écran de l'équipe (admin) : les signalements, leurs filtres, la recherche, les réponses des demandeurs à traiter, et
 * le détail avec le fil « Échange », le suivi (Statut, Résolution, Travaux, Commit) et « Copier pour Claude ».
 */
export function EcranSignalements({ idInitial, onSelection }: {
  /** Signalement ouvert au départ (lien ?issue=N). */
  idInitial?: number | null;
  /** Le signalement choisi change (pour garder ?issue=N dans l'adresse). */
  onSelection?: (id: number) => void;
}) {
  const [filtre, setFiltre] = useState(idInitial ? '' : 'open');
  const [choisi, setChoisi] = useState<number | null>(idInitial ?? null);
  const [recherche, setRecherche] = useState('');
  const [terme, setTerme] = useState('');
  const [tousEtats, setTousEtats] = useState(true);
  const [reponsesSeulement, setReponsesSeulement] = useState(false);
  const [modifier, setModifier] = useState<Signalement | null>(null);
  useEffect(() => { const t = setTimeout(() => setTerme(recherche.trim()), 250); return () => clearTimeout(t); }, [recherche]);
  const effectif = terme && tousEtats ? '' : filtre;
  const liste = useDonnees<Signalement[]>(`issues:list:${effectif}:${terme}`, () => apiSignalements.lister(effectif || undefined, terme || undefined));
  // Les réponses des demandeurs qui attendent l'équipe, quel que soit l'état (pour ne plus en échapper).
  const tous = useDonnees<Signalement[]>('issues:list::', () => apiSignalements.lister());
  const aTraiter = (tous.data ?? []).filter((s) => turnOf(s) === 'equipe' && repliedSince(s));
  // « À valider » = correctifs livrés qui attendent encore le demandeur : ceux auxquels il a répondu sont dans
  // « Réponses à traiter », pas ici (PO Tool #130, demande de Carol). Le nombre est affiché sur l'onglet.
  const dansOnglet = (valeur: string, s: Signalement) => valeur !== 'A_VALIDER' || !repliedSince(s);
  const aValider = (tous.data ?? []).filter((s) => s.status === 'A_VALIDER' && !repliedSince(s)).length;
  const lignes = reponsesSeulement ? aTraiter : (liste.data ?? []).filter((s) => dansOnglet(effectif, s));
  const racine = useRef<HTMLDivElement>(null);
  useSurlignage(racine, terme);
  const libellesApps = config().libellesApps ?? {};

  function choisir(id: number) { setChoisi(id); onSelection?.(id); }

  return (
    <div className="sig-admin" ref={racine}>
      <div className="sig-card">
        <div className="sig-card-h">
          <h2><span className="sig-flag" aria-hidden>⚑</span> Signalements</h2>
          <a className="sig-btn sec sm sig-right" href={apiSignalements.urlExcel(filtre || undefined)} title="Exporter vers Excel les signalements du filtre choisi">Excel</a>
        </div>
        <div className="sig-search">
          <input type="search" value={recherche} onChange={(e) => setRecherche(e.target.value)} aria-label="Rechercher dans les signalements"
            placeholder="Rechercher : #104, un mot du texte ou d’un échange…" />
          <label className="sig-check"><input type="checkbox" checked={tousEtats} onChange={(e) => setTousEtats(e.target.checked)} /> Tous les statuts</label>
        </div>
        <div className="sig-pills" role="tablist" aria-label="Filtre">
          {FILTRES.map((f) => (
            <button key={f.valeur} type="button" role="tab" aria-selected={filtre === f.valeur && !(terme && tousEtats) && !reponsesSeulement}
              className={filtre === f.valeur && !(terme && tousEtats) && !reponsesSeulement ? 'on' : ''}
              onClick={() => { setFiltre(f.valeur); setTousEtats(false); setReponsesSeulement(false); }}>
              {f.libelle}{f.valeur === 'A_VALIDER' && aValider > 0 ? ` (${aValider})` : ''}</button>
          ))}
          <button type="button" role="tab" aria-selected={reponsesSeulement} className={reponsesSeulement ? 'on' : ''} onClick={() => setReponsesSeulement(true)}>
            Réponses à traiter{aTraiter.length > 0 ? ` (${aTraiter.length})` : ''}
          </button>
        </div>
        <div className="sig-card-b">
          {liste.isLoading && !reponsesSeulement && <p className="sig-empty">Chargement…</p>}
          {liste.isError && <div className="sig-err" role="alert" style={{ margin: '.8rem' }}>{messageErreur(liste.error)}</div>}
          {!liste.isLoading && !liste.isError && lignes.length === 0 && (
            <p className="sig-empty">{reponsesSeulement ? 'Aucune réponse de demandeur en attente.'
              : terme ? `Aucun signalement ne contient « ${terme} ».` : `Aucun signalement dans « ${FILTRES.find((f) => f.valeur === filtre)?.libelle} ».`}</p>
          )}
          <ul className="sig-list">
            {lignes.map((s) => (
              <li key={s.issueId} className={s.issueId === choisi ? 'selected' : ''} onClick={() => choisir(s.issueId)}
                role="button" tabIndex={0} aria-current={s.issueId === choisi ? 'true' : undefined}
                onKeyDown={(e) => { if (e.key === 'Enter' || e.key === ' ') { e.preventDefault(); choisir(s.issueId); } }}>
                <span className="sig-no">#{s.issueId}</span>
                <span>
                  <span className="sig-item-title">{s.title}</span>
                  <span className="sig-muted">
                    {s.app ? `${libellesApps[s.app] ?? s.app} · ` : ''}{LIBELLE_TYPE[s.type]} · {s.createdByName ?? s.createdBySam} · {dateHeure(s.createdUtc)}
                    {s.images.length > 0 && ` · ${s.images.length} capture(s)`}
                    {s.files.length > 0 && ` · ${s.files.length} document(s)`}
                    {s.messageCount > 0 && ` · ${s.messageCount} message(s)`}
                  </span>
                </span>
                <span className="sig-badges">
                  {repliedSince(s) && turnOf(s) !== null && <span className="sig-badge sig-tour-vous" title={`Réponse du ${dateHeure(s.lastMessageUtc)}`}>Réponse reçue</span>}
                  {s.approval && s.approval !== 'APPROUVE' && estOuvert(s.status) && (
                    <span className={`sig-badge sig-an-${s.approval}`} title={s.approval === 'EN_ATTENTE' ? `Analyse soumise le ${dateHeure(s.analyseUtc)}` : `Précisions demandées le ${dateHeure(s.approvalUtc)}`}>
                      {LIBELLE_ANALYSE[s.approval]}</span>
                  )}
                  {s.editedSinceReview && <span className="sig-badge sig-tour-vous" title={`Modifié par son auteur le ${dateHeure(s.lastEditedUtc)} : à réviser`}>Modifié</span>}
                  <PastilleStatut statut={s.status} />
                </span>
              </li>
            ))}
          </ul>
        </div>
      </div>

      {choisi ? (
        <Detail key={choisi} id={choisi} onModifier={setModifier} />
      ) : (
        <div className="sig-card"><p className="sig-empty">Choisissez un signalement à gauche.</p></div>
      )}
      {modifier && <FenetreSignalement key={`edit-${modifier.issueId}`} modifier={modifier} onClose={() => { setModifier(null); rafraichir('issues'); }} />}
    </div>
  );
}

function Detail({ id, onModifier }: { id: number; onModifier: (s: Signalement) => void }) {
  const cfg = config();
  const q = useDonnees<Signalement>(`issues:detail:${id}`, () => apiSignalements.lire(id));
  const s = q.data;
  const moi = useMoi();
  // Un admin qui a lui-même signalé voit aussi « C'est réglé » et répond dans l'échange — pas dans « Résolution ».
  const estMien = !!s && estDemandeur(s, moi.data?.sam);
  const auteur = !!s && !!moi.data && s.createdBySam.toLowerCase() === moi.data.sam.toLowerCase();
  // Option AnalyseImpact de l'API (GET moi) : analyse d'impact approuvée avant de modifier ; les questions en sont exemptées.
  const analyse = !!moi.data?.analyseImpact && !!s && exigeAnalyse(s);
  const [statut, setStatut] = useState<StatutSignalement>('NEW');
  const [resolution, setResolution] = useState('');
  const [commit, setCommit] = useState('');
  const [travaux, setTravaux] = useState('');
  const [verification, setVerification] = useState('');
  const [msg, setMsg] = useState<{ ok: boolean; texte: string } | null>(null);
  const [voirContexte, setVoirContexte] = useState(false);
  const [markdown, setMarkdown] = useState<string | null>(null);

  useEffect(() => {
    if (!s) return;
    setStatut(s.status); setResolution(s.resolution ?? ''); setCommit(s.commitRef ?? ''); setVerification(s.verificationDone ?? '');
  }, [s]);

  const enregistrer = useEnvoi(
    () => apiSignalements.suivre(id, {
      status: statut, resolution: resolution || null, commitRef: commit || null, workLog: travaux || null,
      ...(analyse ? { verificationDone: verification.trim() || null } : {}),
    }),
    () => { setTravaux(''); setMsg({ ok: true, texte: 'Suivi enregistré.' }); rafraichir('issues'); },
  );
  useEffect(() => { if (enregistrer.erreur != null) setMsg({ ok: false, texte: messageErreur(enregistrer.erreur) }); }, [enregistrer.erreur]);

  async function copierPourClaude() {
    setMarkdown(null);
    try {
      const md = await apiSignalements.markdown(id);
      if (await copierTexte(md)) setMsg({ ok: true, texte: `Copié. Collez-le dans une session Claude ouverte sur le dépôt ${cfg.depot ?? 'de l’application'}.` });
      else {
        // Pas d'accès au presse-papiers (site HTTP) : le texte est affiché pour être copié à la main.
        setMarkdown(md);
        setMsg({ ok: false, texte: 'Le presse-papiers n’est pas accessible ici — le texte est affiché ci-dessous, sélectionnez-le et copiez-le.' });
      }
    } catch (e) {
      setMsg({ ok: false, texte: `Copie impossible : ${messageErreur(e)}` });
    }
  }

  if (q.isLoading) return <div className="sig-card"><p className="sig-empty">Chargement…</p></div>;
  if (!s) return <div className="sig-card"><div className="sig-err" role="alert" style={{ margin: '.8rem' }}>{q.error ? messageErreur(q.error) : 'Signalement introuvable.'}</div></div>;

  const manqueTravaux = (statut === 'A_VALIDER' || statut === 'FIXED') && !s.workLog;
  const libelleApp = s.app ? cfg.libellesApps?.[s.app] ?? s.app : null;
  return (
    <div className="sig-card">
      <div className="sig-card-h">
        <h2>#{s.issueId} · {s.title}</h2>
        <PastilleStatut statut={s.status} />
        <span className="sig-right" />
        {estOuvert(s.status) && (
          <button type="button" className="sig-btn sec sm" onClick={() => onModifier(s)}
            title="Pas encore fermé : compléter le texte, ajouter des images ou des documents (le statut ne change pas)">Modifier</button>
        )}
        <button type="button" className="sig-btn sec sm" onClick={() => void copierPourClaude()} title="Le signalement complet en Markdown, pour une session Claude">
          Copier pour Claude
        </button>
      </div>
      <div className="sig-detail">
        <section>
          {msg && <div className={msg.ok ? 'sig-ok' : 'sig-err'} role={msg.ok ? 'status' : 'alert'} style={{ marginBottom: '.6rem' }}>{msg.texte}</div>}
          {markdown && <textarea readOnly rows={10} value={markdown} aria-label="Signalement en Markdown (à copier)" onFocus={(e) => e.target.select()} className="sig-pre" style={{ width: '100%' }} />}
          <dl className="sig-pairs">
            {libelleApp && <><dt>Application</dt><dd>{libelleApp}</dd></>}
            <dt>Type</dt><dd>{LIBELLE_TYPE[s.type]}</dd>
            <dt>Signalé</dt><dd>{dateHeure(s.createdUtc)} par {s.createdByName ?? s.createdBySam} <span className="sig-muted">({s.createdBySam})</span></dd>
            <dt>Écran</dt><dd>{s.screen ?? '—'}{s.reference ? <span className="sig-muted"> · {s.reference}</span> : null}
              {(() => {
                const lien = s.reference ? config().lienReference?.(s.reference) : null;
                return lien ? <> · <a href={lien.href}>{lien.libelle ?? 'Ouvrir'}</a></> : null;
              })()}</dd>
            {moi.data?.coDemandeurs && <><dt>Co-demandeurs</dt><dd><CoDemandeurs key={s.issueId} s={s} modifiable={estOuvert(s.status)} sansLibelle /></dd></>}
            {s.lastEditedUtc && <><dt>Modifié</dt><dd>{dateHeure(s.lastEditedUtc)}{s.editedSinceReview ? ' — modifié depuis la dernière révision' : ''}</dd></>}
            {s.handledUtc && <><dt>Traité</dt><dd>{dateHeure(s.handledUtc)} par {s.handledBySam}</dd></>}
          </dl>

          <h3 className="sig-h3">Ce qui s’est passé</h3>
          <p className="sig-prewrap" style={{ margin: 0 }}>{s.description}</p>
          {s.expected && <><h3 className="sig-h3">Ce qui était attendu</h3><p className="sig-prewrap" style={{ margin: 0 }}>{s.expected}</p></>}

          {s.images.length > 0 && (
            <>
              <h3 className="sig-h3">Captures</h3>
              <div className="sig-shots">
                {s.images.map((img, i) => {
                  const u = apiSignalements.urlImage(s.issueId, img.imageId);
                  return <a key={img.imageId} href={u} target="_blank" rel="noreferrer" title="Ouvrir en taille réelle"><img src={u} alt={`Capture ${i + 1}`} /></a>;
                })}
              </div>
            </>
          )}
          {s.files.length > 0 && (
            <>
              <h3 className="sig-h3">Documents joints</h3>
              <div className="sig-doc-list">
                {s.files.map((f) => (
                  <a key={f.fileId} className="sig-chip" href={apiSignalements.urlDocument(s.issueId, f.fileId)} title="Télécharger">
                    <span aria-hidden>⭳</span><span className="sig-chip-name">{f.fileName}</span><span className="sig-muted">{taille(f.size)}</span>
                  </a>
                ))}
              </div>
            </>
          )}
          {s.context && (
            <div className="sig-context" style={{ marginTop: '.8rem' }}>
              <button type="button" className="sig-link" onClick={() => setVoirContexte((v) => !v)} aria-expanded={voirContexte}>
                ⓘ Contexte technique {voirContexte ? '— masquer' : '— afficher'}
              </button>
              {voirContexte && <pre>{s.context}</pre>}
            </div>
          )}
          {analyse && (estOuvert(s.status) || !!s.impactApport) && <AnalyseEquipe key={`${s.issueId}-${s.analyseUtc ?? ''}`} s={s} onMessage={setMsg} />}
        </section>

        <section>
          <h3 className="sig-h3">Échange <span className="sig-muted">(ce qui s’est dit et décidé, gardé avec le signalement)</span></h3>
          {estMien && (
            <div className="sig-confirm sig-note">
              <span><strong>{auteur ? 'Vous avez fait ce signalement.' : 'Vous êtes co-demandeur.'}</strong> Pour répondre à l’équipe, écrivez dans l’échange ci-dessous
                {s.status === 'A_VALIDER' ? ', puis confirmez avec les boutons' : ''} — pas dans « Résolution », qui est le texte de l’équipe.</span>
            </div>
          )}
          <FilEchange issueId={s.issueId} signalement={s} nomDemandeur={s.createdByName ?? s.createdBySam} compact
            actions={<>
              {auteur && analyseAApprouver(s) && <AnalyseDemandeur s={s} />}
              {estMien && s.status === 'A_VALIDER' && !analyseAApprouver(s) && <ConfirmerCorrectif issueId={s.issueId} />}
            </>} />

          <h3 className="sig-h3">Suivi</h3>
          <div className="sig-follow">
            <div>
              <label className="sig-label" htmlFor="sig-status">Statut</label>
              <select id="sig-status" value={statut} onChange={(e) => setStatut(e.target.value as StatutSignalement)}>
                {(Object.keys(LIBELLE_STATUT) as StatutSignalement[]).map((c) => {
                  // Option AnalyseImpact : En cours / À valider / Corrigé exigent l'analyse approuvée (le serveur refuse aussi).
                  const bloque = analyse && s.approval !== 'APPROUVE' && c !== s.status && (c === 'IN_PROGRESS' || c === 'A_VALIDER' || c === 'FIXED');
                  return <option key={c} value={c} disabled={bloque}>{LIBELLE_STATUT[c]}{bloque ? ' (analyse à approuver)' : ''}</option>;
                })}
              </select>
            </div>
            <div>
              <label className="sig-label" htmlFor="sig-commit">Commit du correctif</label>
              <input id="sig-commit" type="text" maxLength={40} placeholder="ex. 090aaaf" value={commit} onChange={(e) => setCommit(e.target.value)} />
            </div>
            <div className="full">
              <label className="sig-label" htmlFor="sig-resolution">Résolution <span className="sig-muted">(lue par la personne qui a signalé ; obligatoire pour « À valider » et « Corrigé »)</span></label>
              <textarea id="sig-resolution" rows={3} value={resolution} onChange={(e) => setResolution(e.target.value)} />
              {estMien && <div className="sig-muted">C’est le texte de l’équipe. Votre réponse de demandeur va dans l’échange ci-dessus.</div>}
            </div>
            <div className="full">
              <label className="sig-label" htmlFor="sig-work">
                Travaux <span className={manqueTravaux ? 'sig-req' : 'sig-muted'}>(ce qui a été modifié — fichiers, logique, raison ; obligatoire pour « À valider » et « Corrigé »)</span>
              </label>
              <textarea id="sig-work" rows={3} value={travaux} onChange={(e) => setTravaux(e.target.value)} placeholder="ex. src/pages/Page.tsx : le total est recalculé à chaque ligne…" />
              {s.workLog && <pre className="sig-pre">{s.workLog}</pre>}
            </div>
            {analyse && (
              <div className="full">
                <label className="sig-label" htmlFor="sig-verif">
                  Vérification faite <span className={(statut === 'A_VALIDER' || statut === 'FIXED') && !verification.trim() ? 'sig-req' : 'sig-muted'}>(résultat des contrôles avant / après prévus dans l’analyse ; obligatoire pour « À valider » et « Corrigé »)</span>
                </label>
                <textarea id="sig-verif" rows={2} value={verification} onChange={(e) => setVerification(e.target.value)}
                  placeholder="ex. Total des nuitées de la saison : 21 968 avant, 21 968 après ; seule la colonne J-14 est nouvelle…" />
              </div>
            )}
          </div>
          <div className="sig-row" style={{ marginTop: '.7rem' }}>
            <button type="button" className="sig-btn" onClick={() => { setMsg(null); void enregistrer.lancer(); }} disabled={enregistrer.enCours}>
              {enregistrer.enCours ? 'Enregistrement…' : 'Enregistrer le suivi'}
            </button>
          </div>
        </section>
      </div>
    </div>
  );
}
