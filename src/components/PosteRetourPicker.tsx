import { useEffect, useId, useRef, useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import { useApi } from '../api/ApiContext';
import type { PositionHistoryDto } from '../api/types';
import { Field } from './FormField';
import { AlertTriangleIcon } from './icons';

export interface PosteRetourChoix {
  poste: string;
  codeEmploi: string;
  departement: string;
  /** True when the position is « Autre »: not one the employee has held (their job history, as in WebShowMe). */
  horsHistorique: boolean;
}

interface Props {
  employeeId: string;
  /** The position Workday shows today (the "no change" value). */
  posteWorkday: string;
  codeWorkday?: string | null;
  departementWorkday?: string | null;
  /** The position currently chosen — equal to posteWorkday when nothing is chosen yet. */
  poste: string;
  /** null = nothing (usable) chosen: the position goes back to Workday's. */
  onChange: (choix: PosteRetourChoix | null) => void;
  /** The manager's comment about an « Autre » position (why it is not in the employee's history); shown to RH. */
  commentaire: string;
  onCommentaire: (texte: string) => void;
}

const AUTRE = '__autre__';
const sameTitle = (a?: string | null, b?: string | null) => (a ?? '').trim().toLowerCase() === (b ?? '').trim().toLowerCase();

const formatPeriode = (h: PositionHistoryDto) => {
  const y = (d?: string | null) => (d ? d.slice(0, 4) : '');
  if (!h.debutPoste && !h.finPoste) return '';
  return ` (${y(h.debutPoste)}–${y(h.finPoste)})`;
};

/** « À quel poste l'employé va-t-il revenir? » for a Réactivation. The choices are the positions the employee has held
 * (Workday + the former system, the same list WebShowMe shows). « Autre » opens a second field for any other position:
 * that one is not among the employee's regular positions, so RH must approve the request before any account is created
 * (the server writes that on the RH - Général and TDX tickets). */
export function PosteRetourPicker({ employeeId, posteWorkday, codeWorkday, departementWorkday, poste, onChange, commentaire, onCommentaire }: Props) {
  const api = useApi();
  const listId = useId();

  const { data: historique, isLoading } = useQuery({
    queryKey: ['employees', employeeId, 'position-history'],
    queryFn: () => api.employees.positionHistory(employeeId),
    staleTime: 10 * 60 * 1000,
  });
  const regulieres = (historique ?? []).filter((h) => !sameTitle(h.poste, posteWorkday));

  const [valeur, setValeur] = useState<string>(() => (sameTitle(poste, posteWorkday) ? '' : AUTRE));
  const [texteAutre, setTexteAutre] = useState<string>(() => (sameTitle(poste, posteWorkday) ? '' : poste));
  const touched = useRef(false);

  // Coming back to this step with a position already chosen: show it as a history pick when it is one.
  useEffect(() => {
    if (touched.current || !historique || sameTitle(poste, posteWorkday)) return;
    if (historique.some((h) => sameTitle(h.poste, poste))) setValeur(`h:${poste}`);
  }, [historique, poste, posteWorkday]);

  const autre = valeur === AUTRE;
  const { data: tous = [] } = useQuery({
    queryKey: ['employees', 'positions'],
    queryFn: () => api.employees.positions(),
    enabled: autre,
    staleTime: 10 * 60 * 1000,
  });

  const choisir = (v: string) => {
    touched.current = true;
    setValeur(v);
    if (v !== AUTRE) onCommentaire(''); // the comment only goes with « Autre »
    if (v === '') {
      onChange(null);
    } else if (v === AUTRE) {
      setTexteAutre('');
      onChange(null); // nothing usable until a position is typed
    } else {
      const titre = v.slice(2);
      const h = (historique ?? []).find((x) => sameTitle(x.poste, titre));
      onChange({
        poste: h?.poste ?? titre,
        codeEmploi: h?.codeEmploi ?? codeWorkday ?? '',
        departement: h?.departement ?? departementWorkday ?? '',
        horsHistorique: false,
      });
    }
  };

  const saisir = (texte: string) => {
    setTexteAutre(texte);
    const t = texte.trim();
    if (!t || sameTitle(t, posteWorkday)) {
      onChange(null);
      return;
    }
    const connu = tous.find((p) => sameTitle(p.poste, t));
    const deLHistorique = (historique ?? []).some((h) => sameTitle(h.poste, t));
    onChange({
      poste: connu?.poste ?? t,
      // A position Workday does not know has no job code yet (the current one belongs to the old position).
      codeEmploi: connu?.codeEmploi ?? '',
      departement: connu?.departement ?? departementWorkday ?? '',
      horsHistorique: !deLHistorique,
    });
  };

  const choixHisto = valeur.startsWith('h:') && !sameTitle(poste, posteWorkday);
  const autreValide = autre && texteAutre.trim() !== '' && !sameTitle(texteAutre, posteWorkday);

  return (
    <>
      <Field label="À quel poste l'employé va-t-il revenir? (liste des postes déjà occupés à Tremblant)" required valid={choixHisto || autreValide}>
        <select value={valeur} onChange={(ev) => choisir(ev.target.value)} disabled={isLoading}>
          <option value="">{isLoading ? 'Chargement de l\'historique…' : 'Sélectionner…'}</option>
          {regulieres.map((h) => (
            <option key={h.poste} value={`h:${h.poste}`}>
              {h.poste}
              {formatPeriode(h)}
            </option>
          ))}
          <option value={AUTRE}>Autre (un poste que l'employé n'a jamais occupé)</option>
        </select>
        <div className="field-hint">
          {regulieres.length > 0
            ? "Les postes déjà occupés par l'employé (Workday et ancien système)."
            : !isLoading && "Aucun autre poste dans l'historique de l'employé : choisissez « Autre »."}
        </div>
      </Field>

      {autre && (
        <>
          <div className="big-notice" role="alert" style={{ marginTop: 10 }}>
            <AlertTriangleIcon className="big-notice__icon" />
            <div className="big-notice__text">
              Ce poste ne fait pas partie des postes réguliers de l'employé. Les RH devront approuver la demande avant toute
              création de compte. Cette mention sera ajoutée au billet Freshdesk RH - Général et au billet TDX.
            </div>
          </div>
          <Field label="Quel est cet autre poste?" required valid={autreValide}>
            <input
              type="text"
              list={`${listId}-postes`}
              value={texteAutre}
              onChange={(ev) => saisir(ev.target.value)}
              placeholder="Entrez le poste (quelques lettres pour obtenir les suggestions de Workday)"
              autoComplete="off"
            />
            <datalist id={`${listId}-postes`}>
              {tous.map((p) => (
                <option key={p.poste} value={p.poste} />
              ))}
            </datalist>
            <div className="field-hint">
              {texteAutre.trim() !== '' && sameTitle(texteAutre, posteWorkday)
                ? 'Indiquez un poste différent de celui de Workday.'
                : 'Les équipes TI et RH confirmeront le poste dans Workday.'}
            </div>
          </Field>
          <Field label="Commentaire sur ce poste (facultatif)">
            <textarea
              value={commentaire}
              onChange={(ev) => onCommentaire(ev.target.value)}
              maxLength={2000}
              rows={3}
              placeholder="Expliquez pourquoi ce poste ne figure pas dans la liste des postes déjà occupés. Ce commentaire sera transmis aux RH."
            />
          </Field>
        </>
      )}
    </>
  );
}
