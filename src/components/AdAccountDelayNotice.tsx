import { AlertTriangleIcon } from './icons';

/** Shown wherever an embauche / réactivation is entered (standard form and batch): IT may only create the AD account
 * 48 hours before the first day, based on Workday. */
export function AdAccountDelayNotice() {
  return (
    <div className="big-notice">
      <AlertTriangleIcon className="big-notice__icon" />
      <div className="big-notice__text">
        Veuillez noter que l'équipe informatique ne peut créer les comptes utilisateurs informatiques, incluant le
        compte AD, qu'à partir de 48 heures avant la première journée de travail de l'employé, selon la date de
        début du poste principal indiquée dans Workday. Il est donc essentiel que la date de la première journée
        de travail soit <strong>entrée dans Workday</strong> avant que l'équipe informatique puisse créer le
        compte.
      </div>
    </div>
  );
}
