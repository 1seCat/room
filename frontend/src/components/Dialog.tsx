import { useEffect, useId, useRef, type KeyboardEvent, type ReactNode } from 'react';
import { createPortal } from 'react-dom';
import { IconClose } from './Icons';
import { cls } from '../lib/format';

interface DialogEntry {
  close: () => void;
}

// Escape нажимает только самый верхний диалог: стек общих обработчиков вместо отдельных слушателей.
const dialogStack: DialogEntry[] = [];
let escapeListenerInstalled = false;

function installEscapeListener(): void {
  if (escapeListenerInstalled) return;
  escapeListenerInstalled = true;
  document.addEventListener(
    'keydown',
    (event) => {
      if (event.key !== 'Escape' || dialogStack.length === 0) return;
      event.preventDefault();
      event.stopPropagation();
      dialogStack[dialogStack.length - 1]?.close();
    },
    true,
  );
}

const FOCUSABLE = [
  'a[href]',
  'button:not([disabled])',
  'input:not([disabled]):not([type="hidden"])',
  'select:not([disabled])',
  'textarea:not([disabled])',
  '[tabindex]:not([tabindex="-1"])',
].join(',');

export interface DialogProps {
  title?: ReactNode;
  onClose: () => void;
  /** Разрешить закрытие по Escape и клику по фону. Выключайте на время сохранения. */
  dismissible?: boolean;
  width?: 'md' | 'lg' | 'xl';
  className?: string;
  /** Спрятать заголовок (например, для просмотра изображений). */
  hideHeader?: boolean;
  children: ReactNode;
  footer?: ReactNode;
}

/** Модальное окно: блокирует фон, ловит фокус, закрывается по Escape. */
export function Dialog({ title, onClose, dismissible = true, width = 'md', className, hideHeader = false, children, footer }: DialogProps) {
  const panelRef = useRef<HTMLDivElement>(null);
  // Уникальный id: одновременно могут быть открыты несколько диалогов.
  const titleId = useId();
  const onCloseRef = useRef(onClose);
  const dismissibleRef = useRef(dismissible);
  onCloseRef.current = onClose;
  dismissibleRef.current = dismissible;

  useEffect(() => {
    installEscapeListener();
    const entry: DialogEntry = { close: () => { if (dismissibleRef.current) onCloseRef.current(); } };
    dialogStack.push(entry);

    const previousFocus = document.activeElement instanceof HTMLElement ? document.activeElement : null;
    const panel = panelRef.current;
    // Фокус — в первое поле формы: кнопка закрытия не должна его перехватывать.
    const preferred = panel?.querySelector<HTMLElement>('[data-autofocus]');
    const firstField = panel?.querySelector<HTMLElement>('.dialog__body input:not([type="hidden"]), .dialog__body textarea, .dialog__body select');
    (preferred ?? firstField ?? panel)?.focus();

    const previousOverflow = document.body.style.overflow;
    document.body.style.overflow = 'hidden';

    return () => {
      const index = dialogStack.indexOf(entry);
      if (index >= 0) dialogStack.splice(index, 1);
      // Несколько диалогов могут быть открыты одновременно — фокус и прокрутку возвращаем, когда закрылся последний.
      if (dialogStack.length === 0) {
        document.body.style.overflow = previousOverflow;
        previousFocus?.focus();
      }
    };
  }, []);

  // Фокус не выходит за пределы окна, пока открыт только этот диалог.
  const onKeyDown = (event: KeyboardEvent<HTMLDivElement>) => {
    if (event.key !== 'Tab') return;
    const panel = panelRef.current;
    if (!panel) return;
    const items = Array.from(panel.querySelectorAll<HTMLElement>(FOCUSABLE)).filter((element) => element.offsetParent !== null);
    const first = items[0];
    const last = items[items.length - 1];
    if (!first || !last) return;
    const active = document.activeElement;
    if (event.shiftKey && (active === first || !panel.contains(active))) {
      event.preventDefault();
      last.focus();
    } else if (!event.shiftKey && (active === last || !panel.contains(active))) {
      event.preventDefault();
      first.focus();
    }
  };

  return createPortal(
    <div
      className={cls('dialog-overlay', className)}
      onPointerDown={(event) => {
        // Клик по фону закрывает окно; клик внутри окна не должен этого делать.
        if (dismissible && event.target === event.currentTarget) onClose();
      }}
    >
      <div
        ref={panelRef}
        role="dialog"
        aria-modal="true"
        aria-labelledby={hideHeader ? undefined : titleId}
        aria-label={hideHeader ? 'Диалог' : undefined}
        className={cls('dialog', `dialog--${width}`, hideHeader && 'dialog--bare')}
        tabIndex={-1}
        onKeyDown={onKeyDown}
      >
        {!hideHeader && (
          <header className="dialog__header">
            <h2 id={titleId} className="dialog__title">{title}</h2>
            {dismissible && (
              <button type="button" className="dialog__close" aria-label="Закрыть" onClick={onClose}>
                <IconClose />
              </button>
            )}
          </header>
        )}
        <div className="dialog__body">{children}</div>
        {footer && <footer className="dialog__footer">{footer}</footer>}
      </div>
    </div>,
    document.body,
  );
}
