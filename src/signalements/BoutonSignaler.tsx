/* Fichier généré depuis D:\Github\Signalements 837cb4d — ne pas modifier ici (outils\Sync-Signalements.ps1). */
import { useEffect, useRef, useState } from 'react';
import { apiSignalements, type Moi, type Signalement } from './api';
import { useDonnees } from './donnees';
import { FenetreSignalement } from './FenetreSignalement';
import type { RenduClavier } from './FilEchange';
import { analyseAApprouver, issueDansUrl, waitingForMe } from './regles';
import './signalements.css';

/** Qui est connecté (admin des signalements ?). Lu une fois, gardé en cache. */
export function useMoi(actif = true) {
  return useDonnees<Moi>('issues:moi', apiSignalements.moi, { actif });
}

/** Le nombre de signalements à corriger (Nouveau + En cours), pour la pastille du menu de l'équipe ; relu chaque minute. */
export function useNombreOuverts(actif: boolean): number {
  const q = useDonnees<{ count: number }>('issues:open-count', apiSignalements.nombreOuverts, { actif, intervalle: 60_000 });
  return actif ? q.data?.count ?? 0 : 0;
}

/**
 * Les boutons de la barre du haut, sur tous les écrans : « Signaler un problème », et à côté (jamais à la place) le bouton
 * orange « N signalement(s) attend(ent) votre réponse » dès qu'un signalement attend la personne.
 *
 * Lien ?issue=N (courriels) : si c'est un signalement de la personne, « Mes signalements » s'ouvre déplié dessus — aussi
 * pour un administrateur ; sinon, pour un administrateur, <onLienEquipe> ouvre l'écran de l'équipe sur ce numéro.
 */
export function BoutonSignaler({ routeLabel, roles, clavier, lienProfond = true, onLienEquipe, className }: {
  /** Nom simple de l'écran ouvert (la route), envoyé avec le signalement. */
  routeLabel?: string;
  roles?: string[];
  /** Postes POS : clavier à l'écran. */
  clavier?: RenduClavier;
  /** Réagir au lien ?issue=N de l'adresse (une seule SPA par page doit le faire). */
  lienProfond?: boolean;
  /** Ouvrir l'écran de l'équipe sur ce signalement (admin, lien vers un signalement qui n'est pas le sien). */
  onLienEquipe?: (id: number) => void;
  className?: string;
}) {
  const [ouvert, setOuvert] = useState<false | 'nouveau' | Signalement>(false);
  const [mesSur, setMesSur] = useState<number | null>(null);
  // Dès la connexion, la personne voit en haut qu'un signalement attend SA réponse ; relu toutes les 5 minutes.
  const mes = useDonnees<Signalement[]>('issues:mine', apiSignalements.mes, { intervalle: 5 * 60_000 });
  const moi = useMoi(lienProfond && issueDansUrl !== null);
  const attente = waitingForMe(mes.data);
  const n = attente.length;
  // « (1 analyse à approuver, 3 à confirmer, 1 question) » : analyses d'impact à approuver (option), correctifs livrés à
  // confirmer, questions de l'équipe.
  const aApprouver = attente.filter(analyseAApprouver).length;
  const aConfirmer = attente.filter((s) => !analyseAApprouver(s) && s.status === 'A_VALIDER').length;
  const questions = n - aApprouver - aConfirmer;
  const detail = [aApprouver > 0 && `${aApprouver} analyse${aApprouver > 1 ? 's' : ''} à approuver`, aConfirmer > 0 && `${aConfirmer} à confirmer`,
    questions > 0 && `${questions} question${questions > 1 ? 's' : ''}`].filter(Boolean).join(', ');
  const raison = (s: Signalement) => (analyseAApprouver(s) ? ' : analyse d’impact à approuver' : s.status === 'A_VALIDER' ? ' : correctif à confirmer' : ' : question de l’équipe');

  const lienTraite = useRef(false);
  useEffect(() => {
    if (!lienProfond || issueDansUrl === null || lienTraite.current) return;
    if (!mes.isSuccess && !mes.isError) return;
    if (!moi.isSuccess && !moi.isError) return;
    lienTraite.current = true;
    const mien = mes.data?.some((s) => s.issueId === issueDansUrl);
    if (!mien && moi.data?.admin && onLienEquipe) onLienEquipe(issueDansUrl);
    else setMesSur(issueDansUrl);
  }, [lienProfond, mes.isSuccess, mes.isError, mes.data, moi.isSuccess, moi.isError, moi.data, onLienEquipe]);

  const fermer = () => { setOuvert(false); setMesSur(null); };
  return (
    <>
      {n > 0 && (
        <button type="button" className={`sig-report-btn attente${className ? ` ${className}` : ''}`}
          onClick={() => setMesSur(attente[0].issueId)}
          aria-label={`${n} signalement${n > 1 ? 's attendent' : ' attend'} votre réponse`}
          title={attente.map((s) => `#${s.issueId} « ${s.title} »${raison(s)}`).join('\n')}>
          <span aria-hidden>⚑</span><span className="sig-count" aria-hidden>{n}</span>
          <span className="sig-report-label">{n} signalement{n > 1 ? 's attendent' : ' attend'} votre réponse ({detail})</span>
        </button>
      )}
      <button type="button" className={`sig-report-btn${className ? ` ${className}` : ''}`} onClick={() => setOuvert('nouveau')}
        aria-label="Signaler un problème"
        title="Signaler un problème ou proposer une amélioration — et suivre vos signalements">
        <span aria-hidden>⚑</span><span className="sig-report-label">Signaler un problème</span>
      </button>
      {ouvert && (
        <FenetreSignalement key={typeof ouvert === 'object' ? ouvert.issueId : 'nouveau'} modifier={typeof ouvert === 'object' ? ouvert : null}
          routeLabel={routeLabel} roles={roles} clavier={clavier} onClose={fermer} />
      )}
      {!ouvert && mesSur !== null && (
        <FenetreSignalement key={`mine-${mesSur}`} ouvrirMesSignalements={mesSur} routeLabel={routeLabel} roles={roles} clavier={clavier} onClose={fermer} />
      )}
    </>
  );
}
