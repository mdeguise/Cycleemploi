import { useEffect, useState } from 'react';
import { useParams, useNavigate } from 'react-router-dom';
import { useApi } from '../api/ApiContext';
import { Field } from '../components/FormField';
import type { D365AccessApprovalDetailDto, MeDto } from '../api/types';

/** Stage2's form is otherwise entirely read-only (it only ever confirms what Stage1 entered) — this
 * one field is the exception, unlocked specifically for these two named Stage2 approvers so they can
 * correct the amount before the TDX ticket is created. No further server-side restriction beyond the
 * existing role check: every Stage2 holder is one of these two people by construction. */
const ELEVATED_LIMIT_EMAILS = ['mbessette@tremblant.ca', 'jmontreuil-emond@tremblant.ca'];
const ELEVATED_APPROVAL_LIMITS = [0, 500, 2000, 5000, 25000, 50000, 100000, 500000, 1000000, 1500000];

function formatLimit(v: number): string {
  return v === 0 ? 'Aucune' : `${v.toLocaleString('fr-CA')} $`;
}

export function D365ApprovalFormPage({ me }: { me: MeDto }) {
  const { requestId } = useParams<{ requestId: string }>();
  const navigate = useNavigate();
  const api = useApi();
  const isElevatedApprover = ELEVATED_LIMIT_EMAILS.includes((me.email ?? '').toLowerCase());

  const [data, setData] = useState<D365AccessApprovalDetailDto | null>(null);
  const [isLoading, setIsLoading] = useState(true);
  const [loadError, setLoadError] = useState<string | null>(null);

  const [jobTitleEnglish, setJobTitleEnglish] = useState('');
  const [approvalLimit, setApprovalLimit] = useState('');
  const [levyEmployee, setLevyEmployee] = useState(false);
  const [apAccessDetails, setApAccessDetails] = useState('');
  const [additionalLegalEntities, setAdditionalLegalEntities] = useState('');
  const [defaultShippingAddress, setDefaultShippingAddress] = useState('');
  const [comments, setComments] = useState('');
  const [roles, setRoles] = useState<string[]>([]);

  const [isSubmitting, setIsSubmitting] = useState(false);
  const [submitError, setSubmitError] = useState<string | null>(null);
  const [submitResult, setSubmitResult] = useState<{ succeeded: boolean; ticketNumber?: string | null; notice?: string | null } | null>(null);

  const [isCancelling, setIsCancelling] = useState(false);
  const [cancelError, setCancelError] = useState<string | null>(null);
  const [isRejecting, setIsRejecting] = useState(false);
  const [rejectError, setRejectError] = useState<string | null>(null);

  const load = () => {
    if (!requestId) return;
    setIsLoading(true);
    setLoadError(null);
    api.d365AccessApprovals
      .detail(Number(requestId))
      .then((d) => {
        setData(d);
        setJobTitleEnglish(d.jobTitleEnglish ?? '');
        setApprovalLimit(d.approvalLimit != null ? String(d.approvalLimit) : '');
        setLevyEmployee(d.levyEmployee ?? false);
        setApAccessDetails(d.apAccessDetails ?? '');
        setAdditionalLegalEntities(d.additionalLegalEntities ?? '');
        setDefaultShippingAddress(d.defaultShippingAddress ?? '');
        setComments(d.comments ?? '');
        setRoles(d.roles);
      })
      .catch((err) => setLoadError(err instanceof Error ? err.message : 'Erreur inconnue'))
      .finally(() => setIsLoading(false));
  };

  useEffect(load, [api, requestId]);

  const toggleRole = (role: string) => {
    setRoles((prev) => (prev.includes(role) ? prev.filter((r) => r !== role) : [...prev, role]));
  };

  const handleSubmit = async (ev: React.FormEvent) => {
    ev.preventDefault();
    if (!requestId) return;
    setSubmitError(null);

    if (!jobTitleEnglish.trim()) {
      setSubmitError('Le titre du poste (anglais) est requis.');
      return;
    }
    const limit = Number(approvalLimit);
    if (approvalLimit.trim() === '' || Number.isNaN(limit) || limit < 0) {
      setSubmitError('La limite d\'approbation doit être un montant valide.');
      return;
    }

    setIsSubmitting(true);
    try {
      const result = await api.d365AccessApprovals.complete(Number(requestId), {
        jobTitleEnglish: jobTitleEnglish.trim(),
        approvalLimit: limit,
        levyEmployee,
        apAccessDetails: apAccessDetails.trim() || null,
        additionalLegalEntities: additionalLegalEntities.trim() || null,
        defaultShippingAddress: defaultShippingAddress.trim() || null,
        comments: comments.trim() || null,
        roles,
      });
      setSubmitResult(result);
      if (!result.succeeded) {
        setSubmitError(result.error ?? 'La création du billet TDX a échoué.');
      }
      load();
    } catch (err) {
      setSubmitError(err instanceof Error ? err.message : 'Erreur inconnue');
    } finally {
      setIsSubmitting(false);
    }
  };

  const handleConfirmStage2 = async () => {
    if (!requestId) return;
    setSubmitError(null);
    setIsSubmitting(true);
    try {
      const canEditLimit = isElevatedApprover && data?.status === 'Stage1Approved';
      const result = await api.d365AccessApprovals.confirmStage2(
        Number(requestId),
        canEditLimit ? { approvalLimit: Number(approvalLimit) } : {},
      );
      setSubmitResult(result);
      if (!result.succeeded) {
        setSubmitError(result.error ?? 'La création du billet TDX a échoué.');
      }
      load();
    } catch (err) {
      setSubmitError(err instanceof Error ? err.message : 'Erreur inconnue');
    } finally {
      setIsSubmitting(false);
    }
  };

  const handleCancel = async () => {
    if (!requestId) return;
    const reason = window.prompt('Annuler cette demande — motif (optionnel) :');
    if (reason === null) return; // clicked Cancel on the prompt itself, not a real confirmation

    setCancelError(null);
    setIsCancelling(true);
    try {
      await api.d365AccessApprovals.cancel(Number(requestId), { reason: reason.trim() || null });
      load();
    } catch (err) {
      setCancelError(err instanceof Error ? err.message : 'Erreur inconnue');
    } finally {
      setIsCancelling(false);
    }
  };

  const handleReject = async () => {
    if (!requestId) return;
    const reason = window.prompt('Rejeter cette demande — motif (obligatoire, transmis au demandeur) :');
    if (reason === null) return;
    if (!reason.trim()) {
      setRejectError('Un motif est requis pour rejeter une demande.');
      return;
    }

    setRejectError(null);
    setIsRejecting(true);
    try {
      await api.d365AccessApprovals.reject(Number(requestId), { reason: reason.trim() });
      load();
    } catch (err) {
      setRejectError(err instanceof Error ? err.message : 'Erreur inconnue');
    } finally {
      setIsRejecting(false);
    }
  };

  if (isLoading) return <div className="step-panel">Chargement…</div>;
  if (loadError) return <div className="step-panel"><div className="big-notice">{loadError}</div></div>;
  if (!data) return null;

  // Stage1 (or the Dynaway approver) edits the form; Stage2 only ever confirms what Stage1 already
  // entered — same fields, shown read-only. Anyone else viewing (an oversight Admin, a D365Viewer,
  // or the wrong stage's approver) also gets the read-only view.
  const isEditableStage = data.canComplete && data.status === 'Pending';
  const isConfirmStage = data.canConfirmStage2 && data.status === 'Stage1Approved';
  const readOnly = !isEditableStage || !!submitResult;
  const approvalLimitEditableAtConfirm = isConfirmStage && isElevatedApprover && !submitResult;
  const approvalLimitReadOnly = readOnly && !approvalLimitEditableAtConfirm;

  // data.category is null for an approval created before the Dynaway/Procurement/Other redesign —
  // that one still routes through the legacy generic Stage1/Stage2 chain (isDynawayPath decides
  // single- vs two-stage there, same as before this redesign shipped).
  const isSingleStage = data.category === 'Dynaway' || data.category === 'Other' || (data.category == null && data.isDynawayPath);
  const stageLabel =
    data.category === 'Dynaway' ? 'Dynaway (étape unique)'
    : data.category === 'Other' ? 'Other (étape unique)'
    : data.category === 'Procurement' ? (data.status === 'Stage1Approved' ? 'Procurement — Étape 2' : 'Procurement — Étape 1')
    : data.isDynawayPath ? 'Dynaway (étape unique)'
    : data.status === 'Stage1Approved' ? 'Étape 2' : 'Étape 1';

  return (
    <div className="step-panel">
      <div className="step-panel__header">
        <div>
          <div className="step-panel__title">Accès D365 — {data.employeeName}</div>
          <div className="step-panel__subtitle">
            Demande {data.requestNumber} — demandée par {data.requesterName} — {stageLabel}
          </div>
        </div>
      </div>

      {!submitResult && data.status === 'Pending' && (
        <div className="big-notice">
          {isSingleStage
            ? 'En appuyant sur « Envoyer », une véritable demande d\'accès D365 sera créée dans TDX (formulaire « D365 - Access », équipe ENT - FinApp Triage) — cette action n\'est pas réversible depuis cette page.'
            : 'En appuyant sur « Envoyer », cette demande passera à l\'étape 2 pour une confirmation finale — aucun billet TDX n\'est encore créé à cette étape.'}
        </div>
      )}
      {!submitResult && data.status === 'Stage1Approved' && (
        <div className="big-notice">
          Approuvée en étape 1 par {data.stage1ApprovedByDisplayName ?? '—'}
          {data.stage1ApprovedAt ? ` le ${new Date(data.stage1ApprovedAt).toLocaleDateString('fr-CA')}` : ''}. En appuyant
          sur « Confirmer », une véritable demande d'accès D365 sera créée dans TDX — cette action n'est pas réversible
          depuis cette page.
        </div>
      )}
      {submitResult?.succeeded && (
        <div className="big-notice">
          {submitResult.ticketNumber
            ? `Billet TDX créé — numéro ${submitResult.ticketNumber}. Cette approbation est maintenant complétée.`
            : "Étape 1 approuvée. La demande attend la confirmation finale (étape 2) : aucun billet TDX n'est encore créé."}
          {submitResult.notice && <p role="status"><strong>{submitResult.notice}</strong></p>}
        </div>
      )}
      {!isEditableStage && !isConfirmStage && (data.status === 'Pending' || data.status === 'Stage1Approved') && (
        <div className="big-notice">
          {me.isD365Approver ? (
            <>Vous consultez cette demande, mais vous n'êtes pas l'approbateur assigné à l'étape actuelle ({stageLabel}).</>
          ) : (
            <>
              Vous consultez cette demande à titre de Personnel TI (accès en lecture seule) — seul l'approbateur assigné à
              l'étape actuelle peut agir.
            </>
          )}
        </div>
      )}
      {data.status === 'Completed' && !submitResult && (
        <div className="big-notice">Cette approbation a déjà été complétée — les valeurs ci-dessous sont en lecture seule.</div>
      )}
      {data.status === 'Cancelled' && (
        <div className="big-notice">
          Cette demande a été annulée{data.cancelledByDisplayName ? ` par ${data.cancelledByDisplayName}` : ''}
          {data.cancelledAt ? ` le ${new Date(data.cancelledAt).toLocaleDateString('fr-CA')}` : ''}.
          {data.cancelReason ? ` Motif : « ${data.cancelReason} ».` : ' Aucun motif fourni.'}
        </div>
      )}
      {data.status === 'Rejected' && (
        <div className="big-notice">
          Cette demande a été rejetée{data.rejectedByDisplayName ? ` par ${data.rejectedByDisplayName}` : ''}
          {data.rejectedAt ? ` le ${new Date(data.rejectedAt).toLocaleDateString('fr-CA')}` : ''}.
          {data.rejectReason ? ` Motif : « ${data.rejectReason} ».` : ''}
        </div>
      )}

      <div className="field-section-title">Informations connues</div>
      <div className="field-grid field-grid--2">
        <Field label="Employé"><input type="text" value={data.employeeName} disabled /></Field>
        <Field label="Courriel"><input type="text" value={data.employeeEmail ?? '—'} disabled /></Field>
        <Field label="Titre de poste (Workday)"><input type="text" value={data.positionTitle ?? '—'} disabled /></Field>
        <Field label="Code d'emploi"><input type="text" value={data.jobCode ?? '—'} disabled /></Field>
        <Field label="Département"><input type="text" value={data.departement ?? '—'} disabled /></Field>
        <Field label="Gestionnaire"><input type="text" value={data.managerName ?? '—'} disabled /></Field>
        <Field label="Date de début"><input type="text" value={data.startDate ?? '—'} disabled /></Field>
        <Field label="Demandé par"><input type="text" value={data.requesterName} disabled /></Field>
        <Field label="Resort"><input type="text" value="Tremblant" disabled /></Field>
        <Field label="Access Type"><input type="text" value={data.accessType} disabled /></Field>
        <Field label="Entité légale"><input type="text" value={data.legalEntity} disabled /></Field>
        <Field label="Numéro de département"><input type="text" value={data.departmentNumber ?? '—'} disabled /></Field>
      </div>

      <form onSubmit={handleSubmit}>
        <div className="field-section-title">{isConfirmStage ? 'Rempli en étape 1 — à confirmer' : 'À compléter'}</div>
        <div className="field-grid field-grid--2">
          <Field label="Titre du poste (anglais)" required>
            <input type="text" value={jobTitleEnglish} onChange={(ev) => setJobTitleEnglish(ev.target.value)} disabled={readOnly} />
          </Field>
          <Field label="Limite d'approbation ($)" required>
            {approvalLimitEditableAtConfirm ? (
              <select value={approvalLimit} onChange={(ev) => setApprovalLimit(ev.target.value)}>
                {/* Stage1 enters a free numeric amount — if it isn't one of the fixed choices, show
                    it anyway so the dropdown never silently substitutes a different value. */}
                {!ELEVATED_APPROVAL_LIMITS.includes(Number(approvalLimit)) && approvalLimit !== '' && (
                  <option value={approvalLimit}>{Number(approvalLimit).toLocaleString('fr-CA')} $ (saisi à l'étape 1)</option>
                )}
                {ELEVATED_APPROVAL_LIMITS.map((v) => (
                  <option key={v} value={v}>{formatLimit(v)}</option>
                ))}
              </select>
            ) : (
              <input type="number" min="0" step="0.01" value={approvalLimit} onChange={(ev) => setApprovalLimit(ev.target.value)} disabled={approvalLimitReadOnly} />
            )}
          </Field>
        </div>

        <Field label="Employé assujetti à une levée (Levy Employee)">
          <select value={levyEmployee ? 'Oui' : 'Non'} onChange={(ev) => setLevyEmployee(ev.target.value === 'Oui')} disabled={readOnly}>
            <option value="Non">Non</option>
            <option value="Oui">Oui</option>
          </select>
        </Field>

        <label style={{ display: 'flex', alignItems: 'center', gap: 10, marginTop: 12, fontSize: 16 }}>
          <input
            type="checkbox"
            checked={data.category === 'Dynaway' || (data.category == null && data.isDynawayPath)}
            disabled
            style={{ width: 20, height: 20 }}
          />
          Besoin de gestion des actifs (Asset Management) avec Dynaway
        </label>

        <Field label="Rôles D365 requis" required>
          <div className="choice-list">
            {data.roleCatalog.map((role) => (
              <label key={role} style={{ display: 'flex', alignItems: 'center', gap: 8, padding: '6px 0' }}>
                <input
                  type="checkbox"
                  checked={roles.includes(role)}
                  onChange={() => toggleRole(role)}
                  disabled={readOnly}
                />
                {role}
              </label>
            ))}
          </div>
        </Field>

        <Field label="Détails d'accès aux comptes payables (optionnel)">
          <textarea value={apAccessDetails} onChange={(ev) => setApAccessDetails(ev.target.value)} disabled={readOnly} />
        </Field>

        <Field label="Entités légales additionnelles (optionnel)">
          <textarea value={additionalLegalEntities} onChange={(ev) => setAdditionalLegalEntities(ev.target.value)} disabled={readOnly} />
        </Field>

        <Field label="Adresse d'expédition par défaut (optionnel)">
          <input type="text" value={defaultShippingAddress} onChange={(ev) => setDefaultShippingAddress(ev.target.value)} disabled={readOnly} />
        </Field>

        <Field label="Détails additionnels ou commentaires (optionnel)">
          <textarea value={comments} onChange={(ev) => setComments(ev.target.value)} disabled={readOnly} />
        </Field>

        {data.peers.length > 0 && (
          <>
            <div className="field-section-title">Employés occupant un poste similaire ({data.positionTitle})</div>
            <table style={{ width: '100%', borderCollapse: 'collapse', marginBottom: 16 }}>
              <thead>
                <tr style={{ textAlign: 'left', borderBottom: '2px solid var(--border, #ddd)' }}>
                  <th style={{ padding: '8px 12px' }}>Employé</th>
                  <th style={{ padding: '8px 12px' }}>Rôles D365 actuels</th>
                </tr>
              </thead>
              <tbody>
                {data.peers.map((p) => (
                  <tr key={p.employeeId} style={{ borderBottom: '1px solid var(--border, #eee)' }}>
                    <td style={{ padding: '8px 12px' }}>{p.employeeName}</td>
                    <td style={{ padding: '8px 12px' }}>
                      {p.roles.length === 0 ? (
                        <span style={{ color: 'var(--muted)' }}>Aucun rôle D365</span>
                      ) : (
                        <div className="review-tag-list">
                          {p.roles.map((r) => (
                            <span key={r} className="review-tag">{r}</span>
                          ))}
                        </div>
                      )}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </>
        )}

        {submitError && <div className="required-note" style={{ color: 'var(--tremblant-red-dark)' }}>{submitError}</div>}
        {cancelError && <div className="required-note" style={{ color: 'var(--tremblant-red-dark)' }}>{cancelError}</div>}
        {rejectError && <div className="required-note" style={{ color: 'var(--tremblant-red-dark)' }}>{rejectError}</div>}

        <div style={{ display: 'flex', gap: 12, marginTop: 16 }}>
          <button type="button" className="btn btn-secondary" onClick={() => navigate('/admin/d365-approvals')}>
            Retour
          </button>
          {data.canReject && !submitResult && (
            <button type="button" className="btn btn-danger" onClick={handleReject} disabled={isRejecting}>
              {isRejecting ? 'Rejet…' : 'Rejeter'}
            </button>
          )}
          {data.canCancel && !submitResult && (
            <button type="button" className="btn btn-danger" onClick={handleCancel} disabled={isCancelling}>
              {isCancelling ? 'Annulation…' : 'Annuler la demande'}
            </button>
          )}
          {isEditableStage && !submitResult && (
            <button type="submit" className="btn btn-primary" disabled={isSubmitting}>
              {isSubmitting ? 'Envoi…' : 'Envoyer'}
            </button>
          )}
          {isConfirmStage && !submitResult && (
            <button type="button" className="btn btn-primary" onClick={handleConfirmStage2} disabled={isSubmitting}>
              {isSubmitting ? 'Confirmation…' : 'Confirmer'}
            </button>
          )}
        </div>
      </form>
    </div>
  );
}
