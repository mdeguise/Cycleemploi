/* Fichier généré depuis D:\Github\Signalements 837cb4d — ne pas modifier ici (outils\Sync-Signalements.ps1). */
import { useEffect, useRef, useState } from 'react';
import { apiSignalements, messageErreur, type Personne, type Signalement } from './api';
import { rafraichir, useEnvoi } from './donnees';

// Option CoDemandeurs (PO Tool #161) : des personnes qui reçoivent les mêmes courriels que celle qui a signalé, voient
// l'échange, répondent et peuvent cliquer « C'est réglé ».

/** Les personnes choisies (retirables) et une recherche parmi celles qui ont accès à l'application. */
export function ChoixPersonnes({ choisies, onChange }: { choisies: Personne[]; onChange: (p: Personne[]) => void }) {
  const [texte, setTexte] = useState('');
  const [trouvees, setTrouvees] = useState<Personne[] | null>(null);
  const [ouvert, setOuvert] = useState(false);
  useEffect(() => {
    if (!ouvert) return;
    let actif = true;
    const t = setTimeout(() => {
      apiSignalements.personnes(texte.trim()).then((l) => { if (actif) setTrouvees(l); }, () => { if (actif) setTrouvees([]); });
    }, 200);
    return () => { actif = false; clearTimeout(t); };
  }, [texte, ouvert]);
  const libres = (trouvees ?? []).filter((p) => !choisies.some((c) => c.sam.toLowerCase() === p.sam.toLowerCase()));
  const liste = useRef<HTMLUListElement>(null);
  const affichee = ouvert && trouvees !== null;
  useEffect(() => { if (affichee) liste.current?.scrollIntoView({ block: 'nearest' }); }, [affichee]);
  return (
    <div className="sig-personnes" onBlur={(e) => { if (!e.currentTarget.contains(e.relatedTarget as Node)) setOuvert(false); }}>
      <div className="sig-personnes-ligne">
        {choisies.map((p) => (
          <span key={p.sam} className="sig-chip">
            <span className="sig-chip-name">{p.nom}</span>
            <button type="button" className="sig-chip-x" aria-label={`Retirer ${p.nom}`} title="Retirer" onClick={() => onChange(choisies.filter((c) => c.sam !== p.sam))}>✕</button>
          </span>
        ))}
        <input type="text" value={texte} placeholder="Ajouter une personne…" aria-label="Chercher un co-demandeur"
          onFocus={() => setOuvert(true)} onChange={(e) => { setTexte(e.target.value); setOuvert(true); }} />
      </div>
      {affichee && (
        <ul className="sig-personnes-liste" ref={liste}>
          {libres.map((p) => (
            <li key={p.sam}><button type="button" onClick={() => { onChange([...choisies, p]); setTexte(''); setOuvert(false); }}>{p.nom}</button></li>
          ))}
          {libres.length === 0 && <li className="sig-muted">Aucun résultat.</li>}
        </ul>
      )}
    </div>
  );
}

/** Les co-demandeurs d'un signalement : lus, et modifiables par la personne qui a signalé ou par l'équipe. */
export function CoDemandeurs({ s, modifiable, sansLibelle }: { s: Signalement; modifiable: boolean; sansLibelle?: boolean }) {
  const [choix, setChoix] = useState<Personne[] | null>(null);
  const envoi = useEnvoi(
    (p: Personne[]) => apiSignalements.definirCoDemandeurs(s.issueId, p.map((x) => x.sam)),
    () => { setChoix(null); rafraichir('issues'); },
  );
  const actuels = s.coRequesters ?? [];
  if (choix === null) {
    if (!modifiable && actuels.length === 0) return null;
    return (
      <div className="sig-co">
        <span className="sig-muted">{sansLibelle ? '' : 'Co-demandeur(s) : '}{actuels.length ? actuels.map((p) => p.nom).join(', ') : 'aucun'}</span>
        {modifiable && <button type="button" className="sig-link" onClick={() => setChoix(actuels)}>{actuels.length ? 'Modifier' : 'Ajouter'}</button>}
      </div>
    );
  }
  return (
    <div className="sig-co edition">
      <ChoixPersonnes choisies={choix} onChange={setChoix} />
      <button type="button" className="sig-btn sm" disabled={envoi.enCours} onClick={() => void envoi.lancer(choix)}>Enregistrer</button>
      <button type="button" className="sig-btn sec sm" onClick={() => { setChoix(null); envoi.effacer(); }}>Annuler</button>
      {envoi.erreur != null && <span className="sig-err-text" role="alert">{messageErreur(envoi.erreur)}</span>}
    </div>
  );
}
