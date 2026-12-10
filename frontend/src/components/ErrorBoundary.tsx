import { Component, type ErrorInfo, type ReactNode } from 'react';

interface Props {
  children: ReactNode;
}

interface State {
  error: Error | null;
}

/** Не даёт неожиданной ошибке оставить пользователя перед пустым экраном. */
export class ErrorBoundary extends Component<Props, State> {
  override state: State = { error: null };

  static getDerivedStateFromError(error: Error): State {
    return { error };
  }

  override componentDidCatch(error: Error, info: ErrorInfo): void {
    console.error('Необработанная ошибка интерфейса', error, info.componentStack);
  }

  override render(): ReactNode {
    if (!this.state.error) return this.props.children;
    return (
      <div className="screen-error">
        <h1>Что-то пошло не так</h1>
        <p>Произошла ошибка в интерфейсе. Обновите страницу; если ошибка повторяется, сообщите администратору.</p>
        <pre className="screen-error__details">{this.state.error.message}</pre>
        <button type="button" className="button button--primary" onClick={() => window.location.reload()}>Обновить страницу</button>
      </div>
    );
  }
}
