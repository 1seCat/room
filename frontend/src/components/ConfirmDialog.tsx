import { useState } from 'react';
import { Dialog } from './Dialog';
import { Spinner } from './ui';

interface ConfirmDialogProps {
  title: string;
  message: string;
  /** Текст кнопки подтверждения, например «Удалить». */
  confirmLabel: string;
  danger?: boolean;
  onConfirm: () => Promise<void> | void;
  onCancel: () => void;
}

/** Запрос явного подтверждения необратимого действия. */
export function ConfirmDialog({ title, message, confirmLabel, danger = true, onConfirm, onCancel }: ConfirmDialogProps) {
  const [pending, setPending] = useState(false);

  const confirm = async () => {
    setPending(true);
    try {
      await onConfirm();
    } finally {
      setPending(false);
    }
  };

  return (
    <Dialog
      title={title}
      onClose={onCancel}
      dismissible={!pending}
      width="md"
      footer={
        <>
          <button type="button" className="button" onClick={onCancel} disabled={pending}>Отмена</button>
          <button type="button" className={danger ? 'button button--danger' : 'button button--primary'} onClick={confirm} disabled={pending} data-autofocus>
            {pending ? <Spinner /> : null}
            {confirmLabel}
          </button>
        </>
      }
    >
      <p className="confirm-message">{message}</p>
    </Dialog>
  );
}
