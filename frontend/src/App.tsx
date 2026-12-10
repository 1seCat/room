import { useState } from 'react';
import { ErrorBoundary } from './components/ErrorBoundary';
import { ErrorBanner, FullScreenLoader } from './components/ui';
import { ToastProvider } from './components/Toast';
import { AuthProvider, useAuth } from './features/auth/AuthContext';
import { AuthPage } from './features/auth/AuthPage';
import { AppShell, type Tab } from './features/shell/AppShell';
import './styles/base.css';

export default function App() {
  return (
    <ErrorBoundary>
      <ToastProvider>
        <AuthProvider>
          <Root />
        </AuthProvider>
      </ToastProvider>
    </ErrorBoundary>
  );
}

function Root() {
  const auth = useAuth();
  const [tab, setTab] = useState<Tab>('board');

  if (auth.status === 'loading') {
    return auth.bootError ? (
      <div className="screen-message">
        <ErrorBanner message={`Не удалось связаться с сервером: ${auth.bootError}`} onRetry={auth.retryBoot} />
      </div>
    ) : (
      <FullScreenLoader label="Проверяем сессию…" />
    );
  }

  if (auth.status === 'anonymous') return <AuthPage />;

  return <AppShell tab={tab} onTabChange={setTab} />;
}
