import { choisirApparence, useApparence, type Apparence } from '../utils/apparence';

const CHOIX: { valeur: Apparence; court: string }[] = [
  { valeur: 'actuelle', court: 'Actuelle' },
  { valeur: 'amelioree', court: 'Améliorée' },
];

export function ApparenceSwitch() {
  const apparence = useApparence();
  return (
    <div className="apparence-switch" role="group" aria-label="Version de l'écran">
      {CHOIX.map((c) => (
        <button
          key={c.valeur}
          type="button"
          aria-pressed={apparence === c.valeur}
          onClick={() => choisirApparence(c.valeur)}
        >
          <span className="apparence-switch__long">Version </span>
          {c.court.toLowerCase()}
        </button>
      ))}
    </div>
  );
}
