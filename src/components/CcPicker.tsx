import { useEffect, useState } from 'react';
import { useApi } from '../api/ApiContext';
import type { CcPerson } from '../types';
import { usePicker, PickerField } from './AdPicker';
import { XIcon } from './icons';

const MAX_CC = 5;

interface Props {
  value: CcPerson[];
  onChange: (next: CcPerson[]) => void;
}

/** « Mettre en copie » — other people (typically a manager covering during the requester's absence) who also receive the
 * end-of-request confirmation e-mail. Searched in Active Directory by name; the server only accepts addresses it finds
 * in Workday. They get the confirmation (with the request number), not the replies on the tickets. */
export function CcPicker({ value, onChange }: Props) {
  const api = useApi();
  const picker = usePicker((q) => api.d365AdHoc.adSearch(q));
  const [message, setMessage] = useState<string | null>(null);

  // A person picked in the list is added to the copy list and the search starts over.
  useEffect(() => {
    const p = picker.picked;
    if (!p) return;
    const email = p.email?.trim();
    if (!email) {
      setMessage(`${p.displayName} n'a pas d'adresse courriel : elle ne peut pas être mise en copie.`);
    } else if (value.some((v) => v.email.toLowerCase() === email.toLowerCase())) {
      setMessage(`${p.displayName} est déjà en copie.`);
    } else if (value.length >= MAX_CC) {
      setMessage(`Vous pouvez mettre au plus ${MAX_CC} personnes en copie.`);
    } else {
      setMessage(null);
      onChange([...value, { email, nom: p.displayName }]);
    }
    picker.reset();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [picker.picked]);

  return (
    <div className="review-section" style={{ padding: 16 }}>
      <PickerField picker={picker} label="Mettre en copie (facultatif)" />
      <div className="field-hint">
        Ces personnes recevront aussi le courriel de confirmation de la demande, avec son numéro. Elles ne reçoivent pas les
        réponses des billets. Utile, par exemple, quand un autre gestionnaire doit être informé pendant votre absence.
      </div>
      {message && (
        <div className="required-note" role="status" style={{ marginTop: 8 }}>
          {message}
        </div>
      )}
      {value.length > 0 && (
        <ul style={{ listStyle: 'none', margin: '10px 0 0', padding: 0, display: 'flex', flexWrap: 'wrap', gap: 8 }}>
          {value.map((c) => (
            <li key={c.email} className="review-tag" style={{ display: 'inline-flex', alignItems: 'center', gap: 6 }}>
              {c.nom} <span style={{ opacity: 0.8 }}>({c.email})</span>
              <button
                type="button"
                className="employee-selected-card__change"
                aria-label={`Retirer ${c.nom} de la copie`}
                onClick={() => onChange(value.filter((v) => v.email !== c.email))}
              >
                <XIcon style={{ width: 12, height: 12 }} />
              </button>
            </li>
          ))}
        </ul>
      )}
    </div>
  );
}
