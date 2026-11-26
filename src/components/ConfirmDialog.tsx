import { useId, useState, type ReactNode } from 'react';
import { Dialog } from './Dialog';

/** Confirmation before anything destructive: names what will be removed, and « Annuler » comes first so it receives the
 * focus (Enter or Escape never deletes by accident). A failure stays in the dialog instead of passing silently. */
export function ConfirmDialog({
  title,
  children,
  confirmLabel,
  onConfirm,
  onClose,
}: {
  title: string;
  children: ReactNode;
  confirmLabel: string;
  onConfirm: () => Promise<unknown>;
  onClose: () => void;
}) {
  const titleId = useId();
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const confirm = async () => {
    setBusy(true);
    setError(null);
    try {
      await onConfirm();
      onClose();
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Erreur inconnue');
      setBusy(false);
    }
  };

  return (
    <Dialog
      labelledBy={titleId}
      cardClassName="modal-card"
      onBackdrop={busy ? undefined : onClose}
      onEscape={busy ? undefined : onClose}
    >
      <div className="modal-card__title" id={titleId}>{title}</div>
      <p className="modal-card__text">{children}</p>
      {error && (
        <div className="required-note" role="alert" style={{ color: 'var(--tremblant-red-dark)' }}>
          {error}
        </div>
      )}
      <div style={{ display: 'flex', justifyContent: 'center', gap: 12, flexWrap: 'wrap', marginTop: 16 }}>
        <button type="button" className="btn btn-secondary" onClick={onClose} disabled={busy}>
          Annuler
        </button>
        <button type="button" className="btn btn-danger" onClick={confirm} disabled={busy}>
          {busy ? 'Suppression…' : confirmLabel}
        </button>
      </div>
    </Dialog>
  );
}
