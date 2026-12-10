/** Version améliorée: what happens after sending, drawn from the first day entered. Replaces the long 48-hour notice:
 * IT creates the AD account 48 hours before the first day (see AdAccountWindow on the server). */
export function TrajetDemande({ premierJour, reactivation }: { premierJour: string; reactivation: boolean }) {
  const [a, m, j] = premierJour.split('-').map(Number);
  const jour = premierJour ? new Date(a, m - 1, j) : null;
  const compte = jour ? new Date(a, m - 1, j - 2) : null;
  const aujourdhui = new Date();
  aujourdhui.setHours(0, 0, 0, 0);
  const court = (d: Date) => d.toLocaleDateString('fr-CA', { day: 'numeric', month: 'long' });

  return (
    <div className="trajet" aria-live="polite">
      <h3>Ce qui se passera</h3>
      <ol>
        <li>
          <b>À l'envoi</b>
          Billets créés pour les services concernés
        </li>
        <li className="trajet__compte">
          <b>{!compte ? '48 h avant' : compte <= aujourdhui ? 'Dès maintenant' : court(compte)}</b>
          Les TI peuvent {reactivation ? 'créer ou réactiver' : 'créer'} le compte AD et le courriel
        </li>
        <li>
          <b>{jour ? court(jour) : 'Date à choisir'}</b>
          Premier jour de travail
        </li>
      </ol>
      <p>Inscrivez aussi cette date dans Workday : sans elle, les TI ne peuvent pas créer le compte.</p>
    </div>
  );
}
