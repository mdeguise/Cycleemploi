import { useWizard } from '../context/WizardContext';
import type { EmployeeSelectionInfo, EmployeeSnapshot } from '../types';
import { Field, SectionTitle } from '../components/FormField';
import { PosteRetourPicker } from '../components/PosteRetourPicker';
import type { PosteRetourChoix } from '../components/PosteRetourPicker';
import { StepFooter } from '../components/StepFooter';
import { BriefcaseIcon, InfoIcon } from '../components/icons';

// Workday's raw worker-type string, translated for display — not an exhaustive catalog (Workday's
// own values aren't enumerated anywhere in this app), so an unrecognized value falls back to the
// raw text rather than showing a wrong translation. Extend this map if another raw value surfaces.
const TYPE_EMPLOI_LABELS: Record<string, string> = {
  'Full time — Employee': 'Employé à temps plein',
  'Full time - Employee': 'Employé à temps plein',
  'Part time — Employee': 'Employé à temps partiel',
  'Part time - Employee': 'Employé à temps partiel',
};
const translateTypeEmploi = (value: string) => TYPE_EMPLOI_LABELS[value] ?? value;

export function Step2Position() {
  const { request, setRequest } = useWizard();
  const sel = request.employee;
  const selected = sel.employee;
  const isReactivation = request.typeDemande === 'Réactivation';
  const demandePoste = isReactivation && sel.changePoste === 'Oui';

  // Réactivation: Workday often still shows the PREVIOUS primary position when the manager submits (RH corrects it
  // afterwards). So the manager says whether the person changes position; when so, they pick the new one among the
  // positions the employee has held (or « Autre », which needs RH approval — see PosteRetourPicker).
  const update = (patch: Partial<EmployeeSelectionInfo>) =>
    setRequest((prev) => ({ ...prev, employee: { ...prev.employee, ...patch } }));

  /** Back to the position Workday shows — the "same position" case, and an erased/unusable choice. */
  const withWorkdayPosition = (emp: EmployeeSnapshot): EmployeeSnapshot => ({
    ...emp,
    poste: emp.posteWorkday ?? emp.poste,
    codeEmploi: emp.codeEmploiWorkday ?? emp.codeEmploi,
    departement: emp.departementWorkday ?? emp.departement,
    posteHorsHistorique: false,
    commentairePosteAutre: '',
  });

  const repondre = (valeur: 'Oui' | 'Non') => {
    update({ changePoste: valeur, ...(selected ? { employee: withWorkdayPosition(selected) } : {}) });
  };

  const choisirPoste = (choix: PosteRetourChoix | null) => {
    if (!selected) return;
    update({
      employee: choix
        ? { ...selected, poste: choix.poste, codeEmploi: choix.codeEmploi, departement: choix.departement, posteHorsHistorique: choix.horsHistorique }
        : withWorkdayPosition(selected),
    });
  };

  const posteChoisi = !!selected && selected.poste !== selected.posteWorkday;
  // Section 1 always shows what Workday has today — the poste de retour chosen below is not mixed into it.
  const actuel = {
    poste: selected?.posteWorkday ?? selected?.poste ?? '',
    codeEmploi: selected?.codeEmploiWorkday ?? selected?.codeEmploi ?? '',
    departement: selected?.departementWorkday ?? selected?.departement ?? '',
  };

  return (
    <div className="step-panel">
      <div className="step-panel__header">
        <span className="step-panel__icon">
          <BriefcaseIcon style={{ width: 22, height: 22 }} />
        </span>
        <div>
          <div className="step-panel__title">Poste et département</div>
          <div className="step-panel__subtitle">Informations provenant du dossier Workday de l'employé sélectionné</div>
        </div>
      </div>

      {!selected ? (
        <div className="required-note">
          <InfoIcon style={{ width: 16, height: 16, flexShrink: 0 }} />
          Veuillez d'abord sélectionner un employé à l'étape 1.
        </div>
      ) : (
        <>
          <SectionTitle icon={<BriefcaseIcon style={{ width: 16, height: 16 }} />}>
            {isReactivation ? 'Poste actuel (Workday)' : 'Poste actuel'}
          </SectionTitle>

          <div className="field-grid field-grid--2">
            <Field label="Département">
              <input type="text" value={actuel.departement} disabled />
            </Field>
            <Field label="Poste">
              <input type="text" value={actuel.poste} disabled />
            </Field>
          </div>

          <div className="field-grid field-grid--2">
            <Field label="Code d'emploi">
              <input type="text" value={actuel.codeEmploi} disabled />
            </Field>
            <Field label="Type d'employé">
              <input type="text" value={translateTypeEmploi(selected.typeEmploi)} disabled />
            </Field>
          </div>

          <Field label="Gestionnaire immédiat">
            <input type="text" value={selected.gestionnaire} disabled />
          </Field>

          {isReactivation && (
            <div
              className={`type-demande-section${sel.changePoste === '' || (demandePoste && !posteChoisi) ? ' type-demande-section--unanswered' : ''}`}
              style={{ marginTop: 22 }}
            >
              <SectionTitle icon={<BriefcaseIcon style={{ width: 16, height: 16 }} />}>Poste de retour</SectionTitle>
              <Field
                label={<strong style={{ fontSize: 15 }}>Est-ce que l'employé change de poste par rapport à celui mentionné ci-haut?</strong>}
                required
              >
                <div className="type-demande-grid">
                  {(['Oui', 'Non'] as const).map((choix) => (
                    <button
                      key={choix}
                      type="button"
                      className={`type-demande-option${sel.changePoste === choix ? ' type-demande-option--selected' : ''}`}
                      onClick={() => repondre(choix)}
                    >
                      <span className="type-demande-option__radio">
                        {sel.changePoste === choix && <span className="type-demande-option__radio-dot" />}
                      </span>
                      <span className="type-demande-option__title">{choix}</span>
                    </button>
                  ))}
                </div>
              </Field>

              {demandePoste && selected && (
                <PosteRetourPicker
                  employeeId={selected.workdayEmployeeId}
                  posteWorkday={actuel.poste}
                  codeWorkday={actuel.codeEmploi}
                  departementWorkday={actuel.departement}
                  poste={selected.poste}
                  onChange={choisirPoste}
                  commentaire={selected.commentairePosteAutre ?? ''}
                  onCommentaire={(texte) => selected && update({ employee: { ...selected, commentairePosteAutre: texte } })}
                />
              )}
            </div>
          )}
        </>
      )}

      <StepFooter />
    </div>
  );
}
