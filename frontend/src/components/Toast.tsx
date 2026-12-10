import { createContext, useCallback, useContext, useMemo, useRef, useState, type ReactNode } from 'react';
import { IconAlert, IconCheck, IconClose } from './Icons';
import { cls } from '../lib/format';

export type ToastKind = 'info' | 'success' | 'error';

export interface ToastApi {
  show: (message: string, kind?: ToastKind) => void;
}

interface ToastItem {
  id: number;
  message: string;
  kind: ToastKind;
}

const ToastContext = createContext<ToastApi | null>(null);

/** Краткие сообщения о результате действий. */
export function ToastProvider({ children }: { children: ReactNode }) {
  const [toasts, setToasts] = useState<ToastItem[]>([]);
  const counter = useRef(0);

  const show = useCallback((message: string, kind: ToastKind = 'info') => {
    counter.current += 1;
    const id = counter.current;
    setToasts((previous) => [...previous.slice(-3), { id, message, kind }]);
    window.setTimeout(() => setToasts((previous) => previous.filter((toast) => toast.id !== id)), kind === 'error' ? 8000 : 4000);
  }, []);

  const value = useMemo(() => ({ show }), [show]);

  return (
    <ToastContext.Provider value={value}>
      {children}
      <div className="toasts" role="status" aria-live="polite">
        {toasts.map((toast) => (
          <div key={toast.id} className={cls('toast', `toast--${toast.kind}`)}>
            <span className="toast__icon" aria-hidden="true">
              {toast.kind === 'error' ? <IconAlert /> : toast.kind === 'success' ? <IconCheck /> : null}
            </span>
            <span className="toast__text">{toast.message}</span>
            <button
              type="button"
              className="toast__close"
              aria-label="Закрыть сообщение"
              onClick={() => setToasts((previous) => previous.filter((item) => item.id !== toast.id))}
            >
              <IconClose size={16} />
            </button>
          </div>
        ))}
      </div>
    </ToastContext.Provider>
  );
}

export function useToast(): ToastApi {
  const context = useContext(ToastContext);
  if (!context) throw new Error('useToast должен использоваться внутри ToastProvider');
  return context;
}
