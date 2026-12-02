import { useQuery } from '@tanstack/react-query';
import { useLocation, useNavigate } from 'react-router-dom';
import { useApi } from '../api/ApiContext';
import { BoutonSignaler } from '../signalements';

/**
 * « Signaler un problème » (module Signalements, src/signalements) dans la barre du haut de chaque écran (formulaire,
 * lot, Administration) : le bouton, et à côté le bouton orange « … attend votre réponse » dès qu'un signalement attend la
 * personne.
 *
 * Lien ?issue=N des courriels : son propre signalement → « Mes signalements » déplié dessus (aussi pour un admin) ; sinon,
 * pour un administrateur, l'écran Signalements (/admin/issues?issue=N, l'adresse des anciens courriels à l'équipe).
 * Chaque écran a sa barre, donc son bouton : seul celui dont l'adresse porte encore ?issue= réagit au lien, pour que
 * « Mes signalements » ne se rouvre pas à chaque changement d'écran.
 */
export function ReportIssueButton({ compact }: { compact?: boolean }) {
  const api = useApi();
  const location = useLocation();
  const navigate = useNavigate();
  // Même clé que AuthenticatedApp : lu dans le cache de React Query.
  const { data: me } = useQuery({ queryKey: ['me'], queryFn: () => api.auth.me() });
  const lien = new URLSearchParams(location.search).has('issue');
  return (
    <BoutonSignaler
      className={compact ? 'sig-compact' : undefined}
      lienProfond={lien}
      onLienEquipe={me?.isAppAdmin ? (id) => navigate(`/admin/issues?issue=${id}`) : undefined}
    />
  );
}
