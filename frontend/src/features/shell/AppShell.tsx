import { lazy, Suspense, useState, type FormEvent } from 'react';
import { api, describeError, errorDetails } from '../../api';
import { Dialog } from '../../components/Dialog';
import { IconCopy, IconKey, IconLogout, IconPlus, IconStickyNote, IconCalendar, IconCheck, IconUsers } from '../../components/Icons';
import { useToast } from '../../components/Toast';
import { ErrorBanner, Field, FullScreenLoader, Spinner } from '../../components/ui';
import { cls } from '../../lib/format';
import { useAuth } from '../auth/AuthContext';
import './shell.css';

export type Tab = 'board' | 'calendar';

interface AppShellProps {
  tab: Tab;
  onTabChange: (tab: Tab) => void;
}

export function AppShell({ tab, onTabChange }: AppShellProps) {
  const auth = useAuth();
  const me = auth.me;
  if (!me) return null;

  const owner = auth.selectedMember;
  const usage = { usedBytes: me.storageUsedBytes, limitBytes: me.storageLimitBytes };

  return (
    <div className="app">
      <header className="topbar">
        <span className="topbar__brand">Комната</span>
        <nav className="topbar__tabs" aria-label="Разделы">
          <button
            type="button"
            className={cls('topbar__tab', tab === 'board' && 'is-active')}
            aria-current={tab === 'board' ? 'page' : undefined}
            onClick={() => onTabChange('board')}
          >
            <IconStickyNote />
            Доска
          </button>
          <button
            type="button"
            className={cls('topbar__tab', tab === 'calendar' && 'is-active')}
            aria-current={tab === 'calendar' ? 'page' : undefined}
            onClick={() => onTabChange('calendar')}
          >
            <IconCalendar />
            Календарь
          </button>
        </nav>
        <div className="topbar__user">
          <span className="topbar__name" title={me.user.login}>{me.user.displayName}</span>
          <button type="button" className="topbar__logout" onClick={() => void auth.logout()} aria-label="Выйти" title="Выйти">
            <IconLogout />
          </button>
        </div>
      </header>

      <div className="workspace">
        <Sidebar />
        <main className="content">
          {tab === 'board' ? (
            <BoardTab ownerId={owner.userId} isOwn={owner.isSelf} ownerName={owner.displayName} usage={usage} />
          ) : (
            <CalendarTab ownerId={owner.userId} isOwn={owner.isSelf} ownerName={owner.displayName} myTimeZone={me.user.timeZoneId} usage={usage} />
          )}
        </main>
      </div>

      {auth.roomKeyToShare && <ShareRoomKeyDialog roomKey={auth.roomKeyToShare} onClose={() => auth.setRoomKeyToShare(null)} />}
    </div>
  );
}

// Страницы подключаются лениво, чтобы не загружать код календаря, пока не открыт.
const BoardPage = lazy(() => import('../board/BoardPage').then((module) => ({ default: module.BoardPage })));
const CalendarPage = lazy(() => import('../calendar/CalendarPage').then((module) => ({ default: module.CalendarPage })));

interface TabProps {
  ownerId: string;
  isOwn: boolean;
  ownerName: string;
  usage: { usedBytes: number; limitBytes: number };
}

function BoardTab({ ownerId, isOwn, ownerName, usage }: TabProps) {
  return (
    <Suspense fallback={<FullScreenLoader label="Открываем доску…" />}>
      <BoardPage ownerId={ownerId} isOwn={isOwn} ownerName={ownerName} usage={usage} />
    </Suspense>
  );
}

function CalendarTab({ ownerId, isOwn, ownerName, usage, myTimeZone }: TabProps & { myTimeZone: string }) {
  return (
    <Suspense fallback={<FullScreenLoader label="Открываем календарь…" />}>
      <CalendarPage ownerId={ownerId} isOwn={isOwn} ownerName={ownerName} usage={usage} myTimeZone={myTimeZone} />
    </Suspense>
  );
}

function Sidebar() {
  const auth = useAuth();
  const me = auth.me;
  if (!me) return null;

  return (
    <aside className="sidebar">
      <section className="sidebar__section">
        <h2 className="sidebar__title"><IconUsers /> Комната</h2>
        {me.room ? (
          <p className="sidebar__room">
            <strong>{me.room.name}</strong>
            <span>Участников: {me.room.memberCount}</span>
          </p>
        ) : (
          <NoRoomPanel />
        )}
      </section>

      <section className="sidebar__section">
        <h2 className="sidebar__title">Чьи данные открыть</h2>
        <div className="member-list">
          <button
            type="button"
            className={cls('member', auth.selectedMember.isSelf && 'is-active')}
            aria-pressed={auth.selectedMember.isSelf}
            onClick={() => auth.selectUser(me.user.id)}
          >
            <span className="member__avatar" aria-hidden="true">{me.user.displayName.slice(0, 1).toUpperCase()}</span>
            <span className="member__name">{me.user.displayName}</span>
            <span className="member__badge">вы</span>
          </button>
          {/* Текущий пользователь уже показан выше со ссылкой «вы» */}
          {auth.members.filter((member) => member.userId !== me.user.id).map((member) => (
            <button
              type="button"
              key={member.userId}
              className={cls('member', auth.selectedMember.userId === member.userId && 'is-active')}
              aria-pressed={auth.selectedMember.userId === member.userId}
              onClick={() => auth.selectUser(member.userId)}
            >
              <span className="member__avatar" aria-hidden="true">{member.displayName.slice(0, 1).toUpperCase()}</span>
              <span className="member__name">{member.displayName}</span>
              {member.role === 'owner' && <span className="member__badge member__badge--owner" title="Владелец комнаты">владелец</span>}
            </button>
          ))}
          {auth.membersState === 'loading' && <p className="sidebar__note"><Spinner /> Загружаем участников…</p>}
          {auth.membersState === 'error' && (
            <p className="sidebar__note">
              Не удалось загрузить участников.
              <button type="button" className="link-button" onClick={() => void auth.refreshMembers()}>Повторить</button>
            </p>
          )}
        </div>
      </section>
    </aside>
  );
}

/** Пользователь без комнаты может создать новую или подключиться по ключу. */
function NoRoomPanel() {
  const auth = useAuth();
  const [roomName, setRoomName] = useState('');
  const [roomKey, setRoomKey] = useState('');
  const [error, setError] = useState<string | null>(null);
  const [pending, setPending] = useState(false);

  const run = async (action: () => Promise<void>) => {
    setPending(true);
    setError(null);
    try {
      await action();
      await auth.refreshMe();
    } catch (failure) {
      const { form } = errorDetails(failure);
      setError(form ?? describeError(failure));
    } finally {
      setPending(false);
    }
  };

  const create = () => run(async () => {
    const created = await api.createRoom(roomName.trim() || 'Моя комната');
    auth.setRoomKeyToShare(created.roomKey);
  });

  const join = () => run(async () => {
    await api.joinRoom(roomKey.trim());
  });

  return (
    <div className="no-room">
      <p className="no-room__text">Вы не состоите в комнате. Без неё видны только ваши доска и календарь.</p>
      <input
        className="input"
        value={roomName}
        onChange={(event) => setRoomName(event.target.value)}
        placeholder="Название комнаты (необязательно)"
        maxLength={100}
        aria-label="Название комнаты"
      />
      <button type="button" className="button button--primary button--block" onClick={() => void create()} disabled={pending}>
        {pending ? <Spinner /> : <IconPlus />}
        Создать комнату
      </button>
      {error && <ErrorBanner message={error} />}
      <form
        className="no-room__join"
        onSubmit={(event: FormEvent<HTMLFormElement>) => {
          event.preventDefault();
          if (roomKey.trim()) void join();
        }}
      >
        <Field label="Или подключиться по ключу">
          <input className="input" value={roomKey} onChange={(event) => setRoomKey(event.target.value)} placeholder="XXXXX-XXXXX-XXXXX-XXXXX" autoComplete="off" />
        </Field>
        <button type="submit" className="button button--block" disabled={pending || !roomKey.trim()}>
          <IconKey />
          Подключиться
        </button>
      </form>
    </div>
  );
}

/** Ключ комнаты показывается только один раз — сразу после создания. */
export function ShareRoomKeyDialog({ roomKey, onClose }: { roomKey: string; onClose: () => void }) {
  const toast = useToast();
  const [copied, setCopied] = useState(false);

  const copy = async () => {
    try {
      await navigator.clipboard.writeText(roomKey);
      setCopied(true);
      toast.show('Ключ скопирован', 'success');
    } catch {
      toast.show('Не удалось скопировать автоматически — выделите ключ и скопируйте вручную', 'error');
    }
  };

  return (
    <Dialog
      title="Ключ комнаты"
      onClose={onClose}
      footer={<button type="button" className="button button--primary" onClick={onClose} data-autofocus>Понятно</button>}
    >
      <div className="share-key">
        <p>
          Передайте ключ участникам, которых хотите пригласить. <strong>Больше он не показывается</strong>:
          сохраните его сейчас.
        </p>
        <div className="share-key__value">
          <code>{roomKey}</code>
          <button type="button" className="button" onClick={() => void copy()} aria-label="Скопировать ключ комнаты">
            {copied ? <IconCheck /> : <IconCopy />}
            {copied ? 'Скопировано' : 'Скопировать'}
          </button>
        </div>
      </div>
    </Dialog>
  );
}
