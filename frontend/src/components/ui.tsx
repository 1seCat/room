import type { ReactNode } from 'react';
import { IconAlert, IconClose } from './Icons';
import { cls } from '../lib/format';

/** Индикатор загрузки. */
export function Spinner({ label }: { label?: string }) {
  return (
    <span className="spinner" role={label ? 'status' : undefined} aria-label={label ?? 'Загрузка'} aria-hidden={label ? undefined : true} />
  );
}

/** Полная загрузка — пока неизвестно, есть ли сессия. */
export function FullScreenLoader({ label }: { label: ReactNode }) {
  return (
    <div className="screen-loader">
      <Spinner />
      <span>{label}</span>
    </div>
  );
}

/** Сообщение об ошибке с повторной попыткой. */
export function ErrorBanner({ message, onRetry }: { message: string; onRetry?: () => void }) {
  return (
    <div className="banner banner--error" role="alert">
      <IconAlert />
      <span className="banner__text">{message}</span>
      {onRetry && (
        <button type="button" className="button button--small" onClick={onRetry}>Повторить</button>
      )}
    </div>
  );
}

interface FieldProps {
  label: string;
  error?: string | null;
  hint?: ReactNode;
  children: ReactNode;
}

/** Поле формы с подписью, подсказкой и сообщением об ошибке. Внутри — один элемент ввода. */
export function Field({ label, error, hint, children }: FieldProps) {
  return (
    <label className={cls('field', error && 'field--invalid')}>
      <span className="field__label">{label}</span>
      {children}
      {error ? (
        <span className="field__error" role="alert">{error}</span>
      ) : hint ? (
        <span className="field__hint">{hint}</span>
      ) : null}
    </label>
  );
}

/** Заголовок группы полей — когда внутри несколько элементов (кнопки, переключатели). */
export function FormGroup({ label, error, hint, children }: FieldProps) {
  return (
    <div className={cls('field', error && 'field--invalid')} role="group" aria-label={label}>
      <span className="field__label">{label}</span>
      {children}
      {error ? (
        <span className="field__error" role="alert">{error}</span>
      ) : hint ? (
        <span className="field__hint">{hint}</span>
      ) : null}
    </div>
  );
}

/** Ничего не найдено или список пуст. */
export function EmptyState({ icon, title, description, action }: { icon?: ReactNode; title: string; description?: ReactNode; action?: ReactNode }) {
  return (
    <div className="empty-state">
      {icon && <span className="empty-state__icon" aria-hidden="true">{icon}</span>}
      <strong className="empty-state__title">{title}</strong>
      {description && <span className="empty-state__text">{description}</span>}
      {action}
    </div>
  );
}

export function CloseButton({ label = 'Убрать', onClick }: { label?: string; onClick: () => void }) {
  return (
    <button type="button" className="icon-button" aria-label={label} title={label} onClick={onClick}>
      <IconClose size={16} />
    </button>
  );
}
