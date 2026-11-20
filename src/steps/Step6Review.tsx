import { useState } from 'react';
import { useWizard } from '../context/WizardContext';
import { ApiError } from '../api/client';
import { CcPicker } from '../components/CcPicker';
import { StepFooter } from '../components/StepFooter';
import { SubmissionModal } from '../components/SubmissionModal';
import {
  CheckCircleIcon,
  UserIcon,
  BriefcaseIcon,
  LockIcon,
  LaptopIcon,
  AppsIcon,
  GridIcon,
  ShieldIcon,
  ShirtIcon,
} from '../components/icons';
import { REGLE_DE_PAYE_AUTRE, ACCES_BADGE, BESOIN_CODE_ALARME, STATIONNEMENT_REQUIS, ACCES_D365, DYNAWAY } from '../data/catalogs';
import { formatDateFr } from '../utils/formatDate';

/** The backend rejects an exact repeat submission (same requester/type/employees within 5 minutes,
 * see RequestsController.Create) with 409 + a JSON body carrying a requester-friendly message
 * naming the original request number — surface that instead of the generic fallback. */
function extractSubmitErrorMessage(err: unknown): string {
  if (err instanceof ApiError && err.status === 409) {
    try {
      const body = JSON.parse(err.message) as { error?: string };
      if (body.error) return body.error;
    } catch {
      // Not JSON — fall through to the generic message below.
    }
  }
  return err instanceof Error ? err.message : 'La soumission a échoué. Veuillez réessayer.';
}

export function Step6Review() {
  const { request, setRequest, goToStep, submitRequest, resetForNewRequest } = useWizard();
  const { employee: e, access: a, equipment: eq, applications: apps, d365: d, comments: c } = request;
  const selected = e.employee;
  const [showConfirmation, setShowConfirmation] = useState(false);
  const [isSubmitting, setIsSubmitting] = useState(false);
  const [submitError, setSubmitError] = useState<string | null>(null);

  // Catalog values are stored as their own display text (see backend/Api/Controllers/
  // RequestsController.cs's multi-select junction tables) — no id-to-name lookup needed anymore,
  // the stored value IS the display name.
  const nameFor = (value: string) => value;

  const handleSubmit = async () => {
    if (isSubmitting) return;
    setSubmitError(null);
    setIsSubmitting(true);
    try {
      await submitRequest();
      setShowConfirmation(true);
    } catch (err) {
      setSubmitError(extractSubmitErrorMessage(err));
    } finally {
      setIsSubmitting(false);
    }
  };

  return (
    <div className="step-panel">
      <div className="step-panel__header">
        <span className="step-panel__icon">
          <CheckCircleIcon style={{ width: 22, height: 22 }} />
        </span>
        <div>
          <div className="step-panel__title">Révision et soumission</div>
          <div className="step-panel__subtitle">Vérifiez les informations avant d'envoyer la demande</div>
        </div>
      </div>

      <div className="review-section">
        <div className="review-section__header">
          <span style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
            <UserIcon style={{ width: 15, height: 15 }} /> Employé
          </span>
          <button type="button" className="review-section__edit" onClick={() => goToStep(0)}>
            Modifier
          </button>
        </div>
        <div className="review-section__body">
          <div>
            <div className="review-item__label">Type de demande</div>
            <div className="review-item__value">{request.typeDemande || '—'}</div>
          </div>
          <div>
            <div className="review-item__label">Nom complet</div>
            <div className="review-item__value">{selected ? `${selected.prenom} ${selected.nom}` : '—'}</div>
          </div>
          <div>
            <div className="review-item__label">Numéro d'employé</div>
            <div className="review-item__value">{selected?.numeroEmploye || '—'}</div>
          </div>
          <div>
            <div className="review-item__label">Date d'entrée prévue</div>
            <div className="review-item__value">{e.dateEntreePrevue ? formatDateFr(e.dateEntreePrevue) : '—'}</div>
          </div>
          <div>
            <div className="review-item__label">Règle de paye</div>
            <div className="review-item__value">{e.regleDePaye || '—'}</div>
          </div>
          {e.regleDePaye === REGLE_DE_PAYE_AUTRE && (
            <div>
              <div className="review-item__label">Précisions</div>
              <div className="review-item__value">{e.regleDePayeCommentaire || '—'}</div>
            </div>
          )}
        </div>
      </div>

      <div className="review-section">
        <div className="review-section__header">
          <span style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
            <BriefcaseIcon style={{ width: 15, height: 15 }} /> Poste et département
          </span>
          <button type="button" className="review-section__edit" onClick={() => goToStep(1)}>
            Modifier
          </button>
        </div>
        <div className="review-section__body">
          <div>
            <div className="review-item__label">Département</div>
            <div className="review-item__value">{selected?.departement || '—'}</div>
          </div>
          <div>
            <div className="review-item__label">Poste</div>
            <div className="review-item__value">{selected?.poste || '—'}</div>
          </div>
          <div>
            <div className="review-item__label">Code d'emploi</div>
            <div className="review-item__value">{selected?.codeEmploi || '—'}</div>
          </div>
          <div>
            <div className="review-item__label">Type d'employé</div>
            <div className="review-item__value">{selected?.typeEmploi || '—'}</div>
          </div>
          <div>
            <div className="review-item__label">Gestionnaire immédiat</div>
            <div className="review-item__value">{selected?.gestionnaire || '—'}</div>
          </div>
        </div>
      </div>

      <div className="review-section">
        <div className="review-section__header">
          <span style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
            <LockIcon style={{ width: 15, height: 15 }} /> Accès et comptes
          </span>
          <button type="button" className="review-section__edit" onClick={() => goToStep(2)}>
            Modifier
          </button>
        </div>
        <div className="review-section__body">
          <div>
            <div className="review-item__label">Systèmes et accès</div>
            <div className="review-tag-list">
              {a.systemes.length ? (
                a.systemes.map((value) => (
                  <span key={value} className="review-tag">
                    {nameFor(value)}
                  </span>
                ))
              ) : (
                <span className="review-item__value">Aucun accès sélectionné</span>
              )}
            </div>
          </div>
          {a.systemes.includes(ACCES_BADGE) && (
            <div>
              <div className="review-item__label">Zones ou édifices requis</div>
              <div className="review-item__value">{a.badgeZones || '—'}</div>
            </div>
          )}
          {a.systemes.includes(BESOIN_CODE_ALARME) && (
            <div>
              <div className="review-item__label">Précisions - code d'alarme</div>
              <div className="review-item__value">{a.codeAlarmeDetails || '—'}</div>
            </div>
          )}
          <div>
            <div className="review-item__label">Système POS et Hébergement</div>
            <div className="review-tag-list">
              {a.posHebergement.length ? (
                a.posHebergement.map((nom) => (
                  <span key={nom} className="review-tag">
                    {nom}
                  </span>
                ))
              ) : (
                <span className="review-item__value">Aucun système sélectionné</span>
              )}
            </div>
          </div>
          {a.systemes.includes(STATIONNEMENT_REQUIS) && (
            <div>
              <div className="review-item__label">Précisions - stationnement</div>
              <div className="review-item__value">{a.stationnement || '—'}</div>
            </div>
          )}
        </div>
      </div>

      {a.systemes.includes(ACCES_D365) && (
        <div className="review-section">
          <div className="review-section__header">
            <span style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
              <GridIcon style={{ width: 15, height: 15 }} /> D365 et Dynaway
            </span>
            <button type="button" className="review-section__edit" onClick={() => goToStep(3)}>
              Modifier
            </button>
          </div>
          <div className="review-section__body">
            <div>
              <div className="review-item__label">Dynaway</div>
              <div className="review-item__value">{apps.applications.includes(DYNAWAY) ? 'Oui' : 'Non'}</div>
            </div>
            <div>
              <div className="review-item__label">Access Type</div>
              <div className="review-item__value">{d.accessType || '—'}</div>
            </div>
            <div>
              <div className="review-item__label">Titre du poste (anglais)</div>
              <div className="review-item__value">{d.jobTitleEnglish || '—'}</div>
            </div>
            <div>
              <div className="review-item__label">Limite d'approbation</div>
              <div className="review-item__value">{d.approvalLimit === '0' || !d.approvalLimit ? 'Aucune' : `${Number(d.approvalLimit).toLocaleString('fr-CA')} $`}</div>
            </div>
            <div>
              <div className="review-item__label">Numéro de département</div>
              <div className="review-item__value">{d.departmentNumber || '—'}</div>
            </div>
            <div>
              <div className="review-item__label">Nom du gestionnaire</div>
              <div className="review-item__value">{selected?.gestionnaire || '—'}</div>
            </div>
            <div>
              <div className="review-item__label">Rôles D365</div>
              <div className="review-tag-list">
                {d.roles.length ? (
                  d.roles.map((role) => (
                    <span key={role} className="review-tag">
                      {role}
                    </span>
                  ))
                ) : (
                  <span className="review-item__value">Aucun rôle sélectionné</span>
                )}
              </div>
            </div>
          </div>
        </div>
      )}

      <div className="review-section">
        <div className="review-section__header">
          <span style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
            <LaptopIcon style={{ width: 15, height: 15 }} /> Équipement
          </span>
          <button type="button" className="review-section__edit" onClick={() => goToStep(4)}>
            Modifier
          </button>
        </div>
        <div className="review-section__body">
          <div className="review-tag-list">
            {eq.equipements.length ? (
              eq.equipements.map((value) => (
                <span key={value} className="review-tag">
                  {nameFor(value)}
                </span>
              ))
            ) : (
              <span className="review-item__value">Aucun équipement sélectionné</span>
            )}
          </div>
        </div>
      </div>

      <div className="review-section">
        <div className="review-section__header">
          <span style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
            <AppsIcon style={{ width: 15, height: 15 }} /> Applications
          </span>
          <button type="button" className="review-section__edit" onClick={() => goToStep(2)}>
            Modifier
          </button>
        </div>
        <div className="review-section__body">
          <div>
            <div className="review-item__label">Applications sélectionnées</div>
            <div className="review-tag-list">
              {apps.applications.filter((value) => value !== DYNAWAY).length ? (
                apps.applications
                  .filter((value) => value !== DYNAWAY)
                  .map((value) => (
                    <span key={value} className="review-tag">
                      {nameFor(value)}
                    </span>
                  ))
              ) : (
                <span className="review-item__value">Aucune application sélectionnée</span>
              )}
            </div>
          </div>
          <div>
            <div className="review-item__label">Autre logiciel requis</div>
            <div className="review-item__value">{apps.autreLogiciel || '—'}</div>
          </div>
        </div>
      </div>

      <div className="review-section">
        <div className="review-section__header">
          <span style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
            <ShieldIcon style={{ width: 15, height: 15 }} /> Commentaires et suivis
          </span>
          <button type="button" className="review-section__edit" onClick={() => goToStep(5)}>
            Modifier
          </button>
        </div>
        <div className="review-section__body">
          <div>
            <div className="review-item__label">
              <span style={{ display: 'flex', alignItems: 'center', gap: 6 }}>
                Ressources humaines
                <span className="confidential-badge">
                  <LockIcon style={{ width: 10, height: 10 }} />
                  Visible uniquement par les ressources humaines
                </span>
              </span>
            </div>
            <div className="review-item__value">{c.commentairesRH || '—'}</div>
          </div>
          <div>
            <div className="review-item__label">
              <span style={{ display: 'flex', alignItems: 'center', gap: 6 }}>
                <LaptopIcon style={{ width: 12, height: 12 }} /> Technologies de l'information
              </span>
            </div>
            <div className="review-item__value">{c.commentairesIT || '—'}</div>
          </div>
          <div>
            <div className="review-item__label">
              <span style={{ display: 'flex', alignItems: 'center', gap: 6 }}>
                <LockIcon style={{ width: 12, height: 12 }} /> Stationnement
              </span>
            </div>
            <div className="review-item__value">{c.commentairesStationnement || '—'}</div>
          </div>
          <div>
            <div className="review-item__label">
              <span style={{ display: 'flex', alignItems: 'center', gap: 6 }}>
                <LockIcon style={{ width: 12, height: 12 }} /> Carte ou puce d'accès
              </span>
            </div>
            <div className="review-item__value">{c.commentairesPuceAcces || '—'}</div>
          </div>
          <div>
            <div className="review-item__label">
              <span style={{ display: 'flex', alignItems: 'center', gap: 6 }}>
                <ShirtIcon style={{ width: 12, height: 12 }} /> Uniformes et matériel à fournir
              </span>
            </div>
            <div className="review-item__value">{c.commentairesRedingote || '—'}</div>
          </div>
        </div>
      </div>

      <CcPicker value={request.ccEmails} onChange={(ccEmails) => setRequest((prev) => ({ ...prev, ccEmails }))} />

      {submitError && (
        <div className="required-note" style={{ color: 'var(--tremblant-red-dark)' }}>
          {submitError}
        </div>
      )}

      {isSubmitting && (
        <div className="step-panel__subtitle" role="status">
          Envoi en cours — ceci peut prendre jusqu'à une minute pendant la création des billets. Ne fermez pas cette
          page et ne cliquez qu'une seule fois sur « Soumettre la demande ».
        </div>
      )}

      <StepFooter onSubmit={handleSubmit} submitDisabled={isSubmitting} isSubmitting={isSubmitting} />
      <SubmissionModal
        open={showConfirmation}
        onClose={() => {
          setShowConfirmation(false);
          resetForNewRequest();
        }}
      />
    </div>
  );
}
