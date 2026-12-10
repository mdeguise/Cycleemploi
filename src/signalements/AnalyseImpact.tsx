/* Fichier généré depuis D:\Github\Signalements 837cb4d — ne pas modifier ici (outils\Sync-Signalements.ps1). */
import { useEffect, useState } from 'react';
import { apiSignalements, messageErreur, type AnalyseImpact, type Signalement } from './api';
import { rafraichir, useEnvoi } from './donnees';
import { dateHeure, estOuvert } from './regles';

// Option AnalyseImpact (SIGNALEMENTS.md §5.2) : avant de modifier, l'équipe explique ce que le changement apporte, ses
// conséquences sur les chiffres et les écrans, et la vérification prévue ; la personne qui a signalé l'approuve (« j'ai lu et
// je comprends les conséquences ») ou demande des précisions. Les questions en sont exemptées.

const PARTIES: { cle: keyof AnalyseImpact; champ: keyof Signalement; titre: string; aide: string }[] = [
  { cle: 'apport', champ: 'impactApport', titre: 'Ce que le changement va apporter', aide: 'Concrètement, pour la personne qui a signalé.' },
  { cle: 'chiffres', champ: 'impactChiffres', titre: 'Conséquences sur les chiffres', aide: 'Lesquels, dans quel sens, historique compris ; ou « aucun chiffre touché » et pourquoi.' },
  { cle: 'ecrans', champ: 'impactEcrans', titre: 'Écrans, rapports et courriels touchés', aide: 'Et ce qui y change visiblement.' },
  { cle: 'verification', champ: 'impactVerification', titre: 'Vérification prévue, avant et après', aide: 'Contrôles (totaux, requêtes, écrans) qui prouveront que seuls les effets annoncés se produisent.' },
];

const recharger = (id: number) => { rafraichir('issues'); rafraichir(`issue-thread:${id}`); };

/** Les quatre parties de l'analyse, en lecture, et la vérification faite s'il y en a une. */
function Parties({ s }: { s: Signalement }) {
  return (
    <div className="sig-analyse-parties">
      {PARTIES.map((p) => (
        <section key={p.cle}><h4>{p.titre}</h4><p className="sig-prewrap">{(s[p.champ] as string | null | undefined) ?? '—'}</p></section>
      ))}
      {s.verificationDone && <section className="sig-analyse-verif"><h4>Vérification faite</h4><p className="sig-prewrap">{s.verificationDone}</p></section>}
    </div>
  );
}

/**
 * L'analyse d'impact telle que la lit la personne qui a signalé (« Mes signalements », ou l'écran de l'équipe quand un
 * administrateur a lui-même signalé) : en attente, case « J'ai lu et je comprends les conséquences », « J'approuve » ou
 * « Demander des précisions » (commentaire obligatoire, inscrit dans l'échange).
 */
export function AnalyseDemandeur({ s }: { s: Signalement }) {
  const [compris, setCompris] = useState(false);
  const [note, setNote] = useState('');
  const [fait, setFait] = useState<string | null>(null);
  const envoi = useEnvoi(
    (decision: 'APPROUVE' | 'PRECISIONS') => apiSignalements.approuver(s.issueId, decision, compris, note.trim() || null),
    (_r, decision) => {
      setFait(decision === 'APPROUVE'
        ? 'Merci : votre approbation est enregistrée. Le changement peut maintenant être fait, dans les limites de cette analyse.'
        : 'Merci : vos questions sont transmises (elles sont aussi dans l’échange). Vous recevrez une analyse complétée à approuver.');
      recharger(s.issueId);
    },
  );
  if (!s.impactApport) return null;
  const enAttente = s.approval === 'EN_ATTENTE' && estOuvert(s.status);
  return (
    <div className={`sig-analyse${enAttente ? ' attente' : ''}`}>
      <div className="sig-analyse-h">
        <strong>Analyse d’impact</strong>
        <span className="sig-muted"> — {dateHeure(s.analyseUtc)}{enAttente ? ' · rien ne sera commencé avant votre approbation' : ''}</span>
      </div>
      {enAttente && <p className="sig-muted" style={{ margin: '0 0 .4rem' }}>Avant de faire ce changement, voici ce qu’il va apporter et ce qu’il va toucher.</p>}
      <Parties s={s} />
      {fait ? <div className="sig-ok" role="status">{fait}</div> : enAttente ? (
        <div className="sig-analyse-decision">
          <label className="sig-check sig-compris">
            <input type="checkbox" checked={compris} onChange={(e) => setCompris(e.target.checked)} />
            J’ai lu l’analyse et je comprends les conséquences de ce changement sur les chiffres et les écrans.
          </label>
          <label className="sig-label" htmlFor={`sig-note-${s.issueId}`}>Commentaire <span className="sig-muted">(obligatoire pour demander des précisions)</span></label>
          <textarea id={`sig-note-${s.issueId}`} rows={2} value={note} maxLength={8000} onChange={(e) => setNote(e.target.value)}
            placeholder="Ce qui n’est pas clair, ce qui vous inquiète, un chiffre à vérifier…" />
          <div className="sig-row">
            <button type="button" className="sig-btn ok" disabled={envoi.enCours || !compris} onClick={() => void envoi.lancer('APPROUVE')}>✓ J’approuve</button>
            <button type="button" className="sig-btn sec" disabled={envoi.enCours || !note.trim()} onClick={() => void envoi.lancer('PRECISIONS')}>Demander des précisions</button>
            {envoi.erreur != null && <span className="sig-err-text" role="alert">{messageErreur(envoi.erreur)}</span>}
          </div>
        </div>
      ) : s.approval === 'APPROUVE' ? (
        <div className="sig-muted">Vous l’avez approuvée le {dateHeure(s.approvalUtc)}.</div>
      ) : s.approval === 'PRECISIONS' ? (
        <div className="sig-muted">Vous avez demandé des précisions le {dateHeure(s.approvalUtc)} : l’équipe complète l’analyse.</div>
      ) : null}
    </div>
  );
}

/** L'écran de l'équipe : l'état de l'analyse et son formulaire (quatre parties obligatoires). Une nouvelle version annule
 * l'approbation précédente ; un signalement « En cours » ou « À valider » revient alors à « Nouveau ». */
export function AnalyseEquipe({ s, onMessage }: { s: Signalement; onMessage: (m: { ok: boolean; texte: string }) => void }) {
  const vide = { apport: '', chiffres: '', ecrans: '', verification: '' };
  const [a, setA] = useState<AnalyseImpact>(vide);
  useEffect(() => {
    setA({ apport: s.impactApport ?? '', chiffres: s.impactChiffres ?? '', ecrans: s.impactEcrans ?? '', verification: s.impactVerification ?? '' });
  }, [s.impactApport, s.impactChiffres, s.impactEcrans, s.impactVerification]);
  const envoi = useEnvoi(() => apiSignalements.analyser(s.issueId, a), () => {
    onMessage({ ok: true, texte: 'Analyse soumise : elle attend l’approbation de la personne qui a signalé (avisée par courriel).' });
    recharger(s.issueId);
  });
  const qui = s.createdByName ?? s.createdBySam;
  const ferme = !estOuvert(s.status);
  const change = a.apport !== (s.impactApport ?? '') || a.chiffres !== (s.impactChiffres ?? '') || a.ecrans !== (s.impactEcrans ?? '') || a.verification !== (s.impactVerification ?? '');
  return (
    <>
      <h3 className="sig-h3">Analyse d’impact {s.approval ? <span className={`sig-badge sig-an-${s.approval}`}>{s.approval === 'APPROUVE' ? 'Approuvée' : s.approval === 'EN_ATTENTE' ? 'En attente d’approbation' : 'Précisions demandées'}</span> : null}</h3>
      <div className={`sig-analyse-etat sig-an-${s.approval ?? 'AUCUNE'}`}>
        {s.approval === 'APPROUVE' && <>Approuvée le {dateHeure(s.approvalUtc)} par {s.approvalBySam}{s.approvalNote ? ` (« ${s.approvalNote} »)` : ''}. Le changement peut être fait, dans les limites de cette analyse ; une nouvelle version devra être approuvée de nouveau.</>}
        {s.approval === 'EN_ATTENTE' && <>Soumise le {dateHeure(s.analyseUtc)} ; {qui} doit la lire et l’approuver. Rien ne peut être commencé ni livré avant.</>}
        {s.approval === 'PRECISIONS' && <>{qui} demande des précisions ({dateHeure(s.approvalUtc)}) : « {s.approvalNote} ». Complétez l’analyse et soumettez-la de nouveau.</>}
        {!s.approval && <>À rédiger : « En cours », « À valider » et « Corrigé » sont refusés tant que {qui} ne l’a pas approuvée.</>}
      </div>
      <div className="sig-follow">
        {PARTIES.map((p) => (
          <div className="full" key={p.cle}>
            <label className="sig-label" htmlFor={`sig-an-${p.cle}`}>{p.titre} <span className="sig-muted">— {p.aide}</span></label>
            <textarea id={`sig-an-${p.cle}`} rows={2} maxLength={8000} value={a[p.cle]} disabled={ferme}
              onChange={(e) => setA({ ...a, [p.cle]: e.target.value })} />
          </div>
        ))}
      </div>
      <div className="sig-row" style={{ marginTop: '.5rem' }}>
        <button type="button" className="sig-btn" disabled={envoi.enCours || ferme || !change || !a.apport.trim() || !a.chiffres.trim() || !a.ecrans.trim() || !a.verification.trim()}
          onClick={() => void envoi.lancer()}>
          {envoi.enCours ? 'Envoi…' : s.approval ? 'Soumettre la nouvelle version pour approbation' : 'Soumettre l’analyse pour approbation'}
        </button>
        {s.approval === 'APPROUVE' && <span className="sig-muted">Une nouvelle version annule l’approbation actuelle.</span>}
        {ferme && <span className="sig-muted">Signalement fermé : remettez-le à « Nouveau » pour refaire l’analyse.</span>}
        {envoi.erreur != null && <span className="sig-err-text" role="alert">{messageErreur(envoi.erreur)}</span>}
      </div>
    </>
  );
}
