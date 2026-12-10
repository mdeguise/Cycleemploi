import { useState } from 'react';
import { useNavigate } from 'react-router-dom';
import { useWizard } from '../context/WizardContext';
import { Field } from '../components/FormField';
import { StepFooter } from '../components/StepFooter';
import { UserIcon, SearchIcon, InfoIcon, ChevronRightIcon } from '../components/icons';
import { AdAccountDelayNotice } from '../components/AdAccountDelayNotice';
import { REGLE_DE_PAYE_AUTRE, PAY_GROUP_NON_UNION } from '../data/catalogs';
import { RegleDePayeSelect } from '../components/RegleDePayeSelect';
import { DateInput } from '../components/DateInput';
import { TYPE_DEMANDE_TERMINAISON, type EmployeeSelectionInfo, type EmployeeSnapshot, type TypeDemande } from '../types';
import { useEmployeeSearch } from '../hooks/useEmployeeSearch';
import type { EmployeeDto } from '../api/types';
import { pressable } from '../utils/a11y';
import { useApparence } from '../utils/apparence';
import { TrajetDemande } from '../components/TrajetDemande';

function initials(prenom: string, nom: string) {
  return `${prenom[0] ?? ''}${nom[0] ?? ''}`.toUpperCase();
}

function toSnapshot(e: EmployeeDto): EmployeeSnapshot {
  return {
    workdayEmployeeId: e.employeeId,
    prenom: e.prenom,
    nom: e.nom,
    numeroEmploye: e.employeeId,
    poste: e.poste ?? '',
    departement: e.departement ?? '',
    codeEmploi: e.codeEmploi ?? '',
    typeEmploi: e.typeEmploi ?? '',
    gestionnaire: e.gestionnaire ?? '',
    posteWorkday: e.poste ?? '',
    codeEmploiWorkday: e.codeEmploi ?? '',
    departementWorkday: e.departement ?? '',
  };
}

export function Step1Employee() {
  const { request, setRequest, setTypeDemande } = useWizard();
  const navigate = useNavigate();
  const e = request.employee;
  const isTermination = request.typeDemande === TYPE_DEMANDE_TERMINAISON;
  const isReactivation = request.typeDemande === 'Réactivation';
  const [query, setQuery] = useState('');
  const amelioree = useApparence() === 'amelioree';

  const { data: results = [], isFetching } = useEmployeeSearch(query, isReactivation);

  const selectedIds = new Set(request.offboarding.employees.map((emp) => emp.workdayEmployeeId));
  const filteredResults = isTermination ? results.filter((r) => !selectedIds.has(r.employeeId)) : results;

  const update = (patch: Partial<EmployeeSelectionInfo>) => {
    setRequest((prev) => ({ ...prev, employee: { ...prev.employee, ...patch } }));
  };

  const selectEmployee = (dto: EmployeeDto) => {
    update({ employee: toSnapshot(dto), employeePayGroup: dto.payGroup ?? '', changePoste: '' });
    setQuery('');
  };

  const clearSelection = () => update({ employee: null, employeePayGroup: '', changePoste: '' });

  const regleDePayeNonRequise = e.employeePayGroup === PAY_GROUP_NON_UNION;

  const addTerminationEmployee = (dto: EmployeeDto) => {
    setRequest((prev) => {
      if (prev.offboarding.employees.some((emp) => emp.workdayEmployeeId === dto.employeeId)) return prev;
      return {
        ...prev,
        offboarding: { ...prev.offboarding, employees: [...prev.offboarding.employees, toSnapshot(dto)] },
      };
    });
    setQuery('');
  };

  const removeTerminationEmployee = (workdayEmployeeId: string) => {
    setRequest((prev) => ({
      ...prev,
      offboarding: {
        ...prev.offboarding,
        employees: prev.offboarding.employees.filter((emp) => emp.workdayEmployeeId !== workdayEmployeeId),
      },
    }));
  };

  const handleTypeChange = (typeDemande: TypeDemande) => setTypeDemande(typeDemande);

  return (
    <div className="step-panel">
      {!amelioree && (
      <div className="step-panel__header">
        <span className="step-panel__icon">
          <UserIcon style={{ width: 22, height: 22 }} />
        </span>
        <div>
          <div className="step-panel__title">{isTermination ? 'Sélection des employés' : "Sélection de l'employé"}</div>
          <div className="step-panel__subtitle">
            {isTermination
              ? "Recherchez et sélectionnez un ou plusieurs employés visés par cet avis"
              : "Recherchez l'employé à embaucher par numéro d'employé, nom ou prénom"}
          </div>
        </div>
      </div>
      )}

      <div className={`type-demande-section${request.typeDemande ? '' : ' type-demande-section--unanswered'}`}>
        <Field
          label={
            <span className="type-demande-section__label">
              {!amelioree && <span className="type-demande-section__badge">1</span>}
              {amelioree ? 'Quelle demande voulez-vous faire?' : 'Commencez ici — Type de demande'}
            </span>
          }
          required
        >
          <div className="type-demande-grid">
          <button
            type="button"
            className={`type-demande-option${request.typeDemande === 'Nouvelle embauche' ? ' type-demande-option--selected' : ''}`}
            onClick={() => handleTypeChange('Nouvelle embauche')}
          >
            <span className="type-demande-option__radio">
              {request.typeDemande === 'Nouvelle embauche' && <span className="type-demande-option__radio-dot" />}
            </span>
            <span>
              <div className="type-demande-option__title">Nouvelle embauche</div>
              <div className="type-demande-option__desc">
                {amelioree
                  ? 'Première fois à Tremblant, ou aucun dossier actif'
                  : "Cette personne n'a jamais occupé un emploi ou est terminée ou n'a aucun dossier actif à Tremblant"}
              </div>
            </span>
          </button>
          <button
            type="button"
            className={`type-demande-option${request.typeDemande === 'Réactivation' ? ' type-demande-option--selected' : ''}`}
            onClick={() => handleTypeChange('Réactivation')}
          >
            <span className="type-demande-option__radio">
              {request.typeDemande === 'Réactivation' && <span className="type-demande-option__radio-dot" />}
            </span>
            <span>
              <div className="type-demande-option__title">Réactivation / Changement de poste</div>
              <div className="type-demande-option__desc">
                {amelioree
                  ? 'Retour après une mise à pied ou une absence'
                  : 'Cette personne revient après une mise à pied ou une absence prolongée'}
              </div>
            </span>
          </button>
          <button
            type="button"
            className={`type-demande-option${isTermination ? ' type-demande-option--selected' : ''}`}
            onClick={() => handleTypeChange(TYPE_DEMANDE_TERMINAISON)}
          >
            <span className="type-demande-option__radio">{isTermination && <span className="type-demande-option__radio-dot" />}</span>
            <span>
              <div className="type-demande-option__title">Avis d'arrêt de travail</div>
              <div className="type-demande-option__desc">
                {amelioree
                  ? 'Départ, arrêt prolongé ou fin de saison'
                  : "Cette personne quitte l'entreprise, débute en arrêt de travail prolongé ou elle est mise à pied pour fin de saison"}
              </div>
            </span>
          </button>
          {!amelioree && (
          <button type="button" className="type-demande-option" onClick={() => navigate('/lot')}>
            <span className="type-demande-option__radio">
              <ChevronRightIcon style={{ width: 11, height: 11, color: 'var(--muted)' }} />
            </span>
            <span>
              <div className="type-demande-option__title">Embauche / Réactivation en lot</div>
              <div className="type-demande-option__desc">Soumettre plusieurs embauches / réactivations, chacune avec ses propres valeurs</div>
            </span>
          </button>
          )}
          </div>
        </Field>
      </div>

      {amelioree && (
        <>
          <p className="lot-lien">
            Plusieurs personnes à la fois?{' '}
            <button type="button" onClick={() => navigate('/lot')}>Faire une embauche en lot</button>
          </p>
          <h2 className="question">Pour qui?</h2>
        </>
      )}

      {!amelioree && !isTermination && (
        <div className="workday-notice">
          <InfoIcon className="workday-notice__icon" />
          <ul>
            <li>
              Seuls les employés <strong>actifs</strong> dans Workday apparaîtront dans la liste ci-dessous. Par
              exemple, un employé qui est mise à pied par manque de travail (fin de saison) est considéré actif dans
              Workday. Un employé qui est terminé (a quitté l'entreprise) est considéré comme inactif.
            </li>
            <li>
              Si l'employé n'apparaît pas dans la liste déroulante, c'est qu'il n'est pas encore activé dans Workday.
              Assurez-vous d'avoir remis toute l'information à votre recruteur (ex. date d'embauche, premier jour de
              travail…). Sans ces informations le processus ne pourra pas avancer.
            </li>
            <li>Une fois activé, revenez dans ce formulaire pour faire la réactivation ou l'embauche.</li>
          </ul>
        </div>
      )}

      {!amelioree && !isTermination && <AdAccountDelayNotice />}

      {isTermination ? (
        <>
          <div className="workday-notice">
            <InfoIcon className="workday-notice__icon" />
            <div className="workday-notice__text">
              <p>
                Vous pouvez sélectionner plusieurs employés pour cet avis. Recherchez chaque employé par numéro
                d'employé, nom ou prénom, puis cliquez sur son nom dans la liste de résultats pour l'ajouter. Répétez
                l'opération pour chaque employé additionnel visé par le même avis.
              </p>
              <p>Vous pouvez retirer un employé de la sélection en cliquant sur « Retirer » à côté de son nom.</p>
            </div>
          </div>

          <Field label="Rechercher des employés" required>
            <div className="employee-search">
              <SearchIcon className="employee-search__icon" />
              <input
                type="text"
                value={query}
                onChange={(ev) => setQuery(ev.target.value)}
                aria-label="Rechercher par numéro d'employé, nom ou prénom"
                placeholder="Numéro d'employé, nom ou prénom"
                autoComplete="off"
              />
              {query.trim() && (
                <div className="employee-results">
                  {isFetching ? (
                    <div className="employee-result-empty">Recherche…</div>
                  ) : filteredResults.length ? (
                    filteredResults.map((emp) => (
                      <div key={emp.employeeId} className="employee-result-item" {...pressable(() => addTerminationEmployee(emp))}>
                        <span className="employee-result-item__avatar">{initials(emp.prenom, emp.nom)}</span>
                        <span>
                          <div className="employee-result-item__name">
                            {emp.prenom} {emp.nom}
                          </div>
                          <div className="employee-result-item__meta">
                            #{emp.employeeId} · {emp.poste} · {emp.departement}
                          </div>
                        </span>
                      </div>
                    ))
                  ) : (
                    <div className="employee-result-empty">Aucun employé ne correspond à cette recherche.</div>
                  )}
                </div>
              )}
            </div>
          </Field>

          {request.offboarding.employees.length > 0 && (
            <div className="choice-list">
              {request.offboarding.employees.map((emp) => (
                <div key={emp.workdayEmployeeId} className="employee-selected-card">
                  <span className="employee-selected-card__avatar">{initials(emp.prenom, emp.nom)}</span>
                  <span>
                    <div className="employee-selected-card__name">
                      {emp.prenom} {emp.nom}
                    </div>
                    <div className="employee-selected-card__meta">
                      #{emp.numeroEmploye} · {emp.poste} · {emp.departement}
                    </div>
                  </span>
                  <button
                    type="button"
                    className="employee-selected-card__change"
                    onClick={() => removeTerminationEmployee(emp.workdayEmployeeId)}
                  >
                    Retirer
                  </button>
                </div>
              ))}
            </div>
          )}
        </>
      ) : (
        <>
          {!e.employee && (
            <Field label="Rechercher un employé" required>
              <div className="employee-search">
                <SearchIcon className="employee-search__icon" />
                <input
                  type="text"
                  value={query}
                  onChange={(ev) => setQuery(ev.target.value)}
                  aria-label="Rechercher par numéro d'employé, nom ou prénom"
                placeholder="Numéro d'employé, nom ou prénom"
                  autoComplete="off"
                />
                {query.trim() && (
                  <div className="employee-results">
                    {isFetching ? (
                      <div className="employee-result-empty">Recherche…</div>
                    ) : results.length ? (
                      results.map((emp) => (
                        <div key={emp.employeeId} className="employee-result-item" {...pressable(() => selectEmployee(emp))}>
                          <span className="employee-result-item__avatar">{initials(emp.prenom, emp.nom)}</span>
                          <span>
                            <div className="employee-result-item__name">
                              {emp.prenom} {emp.nom}
                            </div>
                            <div className="employee-result-item__meta">
                              #{emp.employeeId} · {emp.poste} · {emp.departement}
                            </div>
                          </span>
                        </div>
                      ))
                    ) : (
                      <div className="employee-result-empty">Aucun employé ne correspond à cette recherche.</div>
                    )}
                  </div>
                )}
              </div>
            </Field>
          )}

          {e.employee && (
            <div className="employee-selected-card">
              <span className="employee-selected-card__avatar">{initials(e.employee.prenom, e.employee.nom)}</span>
              <span>
                <div className="employee-selected-card__name">
                  {e.employee.prenom} {e.employee.nom}
                </div>
                <div className="employee-selected-card__meta">
                  #{e.employee.numeroEmploye} · {e.employee.poste} · {e.employee.departement}
                </div>
              </span>
              <button type="button" className="employee-selected-card__change" onClick={clearSelection}>
                Changer
              </button>
            </div>
          )}

          {amelioree && (
            <>
              <details className="aide-liste">
                <summary>La personne n'apparaît pas dans la liste?</summary>
                <ul>
                  <li>
                    Seuls les employés actifs dans Workday apparaissent. Une mise à pied de fin de saison reste active,
                    un départ ne l'est plus.
                  </li>
                  <li>
                    Si elle manque, elle n'est pas encore activée : remettez la date d'embauche et le premier jour à
                    votre recruteur.
                  </li>
                  <li>Une fois activée, revenez faire la demande.</li>
                </ul>
              </details>
              <h2 className="question">Quand?</h2>
            </>
          )}

          <div className="field-grid field-grid--2">
            <Field label="Date du premier jour de travail" required valid={Boolean(e.dateEntreePrevue)}>
              <DateInput value={e.dateEntreePrevue} onChange={(dateEntreePrevue) => update({ dateEntreePrevue })} />
            </Field>
            <Field label="Quart de travail (règle de paie)" required={!regleDePayeNonRequise} valid={regleDePayeNonRequise || Boolean(e.regleDePaye)}>
              <RegleDePayeSelect
                value={e.regleDePaye}
                onChange={(regleDePaye) => update({ regleDePaye })}
                disabled={regleDePayeNonRequise}
              />
              {regleDePayeNonRequise && (
                <div className="field-hint">Non requis pour un employé salarié.</div>
              )}
            </Field>
          </div>

          {e.regleDePaye === REGLE_DE_PAYE_AUTRE && (
            <Field label="Précisez le quart de travail" required valid={Boolean(e.regleDePayeCommentaire)}>
              <input
                type="text"
                value={e.regleDePayeCommentaire}
                onChange={(ev) => update({ regleDePayeCommentaire: ev.target.value })}
                placeholder="Précisez le quart de travail applicable"
              />
            </Field>
          )}
          {amelioree && <TrajetDemande premierJour={e.dateEntreePrevue} reactivation={isReactivation} />}
        </>
      )}

      <div className="required-note">
        <InfoIcon style={{ width: 16, height: 16, flexShrink: 0 }} />
        Les champs marqués d'un * sont obligatoires.
      </div>

      <StepFooter />
    </div>
  );
}
