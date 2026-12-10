import { createContext, useCallback, useContext, useEffect, useMemo, useRef, useState, type ReactNode } from 'react';
import { ApiError, api, describeError, rememberCsrfToken, setUnauthorizedHandler } from '../../api';
import type { RegisterInput } from '../../api';
import type { MeResponse, RoomMember, RoomRole } from '../../api/types';

export type AuthStatus = 'loading' | 'anonymous' | 'authenticated';
export type LoadState = 'idle' | 'loading' | 'ready' | 'error';

/** Участник, чьи доска и календарь открыты. */
export interface SelectedMember {
  userId: string;
  displayName: string;
  login: string;
  role: RoomRole;
  isSelf: boolean;
}

interface AuthContextValue {
  status: AuthStatus;
  /** Ошибка при первоначальной проверке сессии (сервер недоступен). */
  bootError: string | null;
  retryBoot: () => void;
  me: MeResponse | null;
  /** Сообщение после принудительного завершения сессии. */
  sessionMessage: string | null;
  clearSessionMessage: () => void;
  members: RoomMember[];
  membersState: LoadState;
  refreshMembers: () => Promise<void>;
  selectedMember: SelectedMember;
  selectUser: (userId: string) => void;
  login: (login: string, password: string) => Promise<void>;
  register: (input: RegisterInput) => Promise<void>;
  logout: () => Promise<void>;
  refreshMe: () => Promise<void>;
  /** Ключ комнаты, который нужно один раз показать пользователю. */
  roomKeyToShare: string | null;
  setRoomKeyToShare: (key: string | null) => void;
}

const AuthContext = createContext<AuthContextValue | null>(null);

const SELF_MEMBER: SelectedMember = { userId: '', displayName: '', login: '', role: 'member', isSelf: true };

export function AuthProvider({ children }: { children: ReactNode }) {
  const [status, setStatus] = useState<AuthStatus>('loading');
  const [bootError, setBootError] = useState<string | null>(null);
  const [me, setMe] = useState<MeResponse | null>(null);
  const [sessionMessage, setSessionMessage] = useState<string | null>(null);
  const [members, setMembers] = useState<RoomMember[]>([]);
  const [membersState, setMembersState] = useState<LoadState>('idle');
  const [selectedUserId, setSelectedUserId] = useState('');
  const [roomKeyToShare, setRoomKeyToShare] = useState<string | null>(null);
  const statusRef = useRef(status);
  statusRef.current = status;

  const applyMe = useCallback((response: MeResponse) => {
    // CSRF-токен привязан к пользователю: вместе с профилем всегда приходит свежий.
    rememberCsrfToken(response.csrfToken, response.csrfHeaderName);
    setMe(response);
    setStatus('authenticated');
    setBootError(null);
    setSelectedUserId((current) => current || response.user.id);
  }, []);

  const boot = useCallback(() => {
    let cancelled = false;
    setBootError(null);
    api.getMe()
      .then((response) => {
        if (!cancelled) applyMe(response);
      })
      .catch((error: unknown) => {
        if (cancelled) return;
        if (error instanceof ApiError && error.status === 401) {
          // Сессии нет — обычное состояние, показываем форму входа.
          rememberCsrfToken(null);
          setStatus('anonymous');
        } else {
          setBootError(describeError(error));
        }
      });
    return () => {
      cancelled = true;
    };
  }, [applyMe]);

  useEffect(() => boot(), [boot]);

  useEffect(() => {
    setUnauthorizedHandler(() => {
      rememberCsrfToken(null);
      if (statusRef.current === 'authenticated') setSessionMessage('Сессия завершена. Войдите снова.');
      setMe(null);
      setMembers([]);
      setStatus('anonymous');
    });
    return () => setUnauthorizedHandler(null);
  }, []);

  const refreshMe = useCallback(async () => {
    applyMe(await api.getMe());
  }, [applyMe]);

  const roomId = me?.room?.id ?? null;
  const refreshMembers = useCallback(async () => {
    if (!roomId) {
      setMembers([]);
      setMembersState('idle');
      return;
    }
    setMembersState('loading');
    try {
      const response = await api.getMembers();
      setMembers(response.items);
      setMembersState('ready');
    } catch {
      setMembersState('error');
    }
  }, [roomId]);

  useEffect(() => {
    void refreshMembers();
  }, [refreshMembers]);

  const login = useCallback(async (name: string, password: string) => {
    await api.login(name, password);
    // Анонимный CSRF-токен привязан к другому пользователю — после входа он недействителен.
    rememberCsrfToken(null);
    await refreshMe();
    setSessionMessage(null);
  }, [refreshMe]);

  const register = useCallback(async (input: RegisterInput) => {
    const response = await api.register(input);
    rememberCsrfToken(null);
    await refreshMe();
    setSessionMessage(null);
    setRoomKeyToShare(response.roomKey);
  }, [refreshMe]);

  const logout = useCallback(async () => {
    try {
      await api.logout();
    } finally {
      rememberCsrfToken(null);
      setMe(null);
      setMembers([]);
      setStatus('anonymous');
    }
  }, []);

  const selectedMember = useMemo<SelectedMember>(() => {
    if (!me) return SELF_MEMBER;
    if (!selectedUserId || selectedUserId === me.user.id) {
      return {
        userId: me.user.id,
        displayName: me.user.displayName,
        login: me.user.login,
        role: me.room?.role ?? 'member',
        isSelf: true,
      };
    }
    const member = members.find((candidate) => candidate.userId === selectedUserId);
    // Выбранный участник мог выйти из комнаты — тогда остаёмся на своих данных.
    return member ? { ...member, isSelf: false } : {
      userId: me.user.id, displayName: me.user.displayName, login: me.user.login, role: me.room?.role ?? 'member', isSelf: true,
    };
  }, [me, members, selectedUserId]);

  const clearSessionMessage = useCallback(() => setSessionMessage(null), []);

  const value = useMemo<AuthContextValue>(() => ({
    status, bootError, retryBoot: boot, me, sessionMessage, clearSessionMessage,
    members, membersState, refreshMembers, selectedMember,
    selectUser: setSelectedUserId,
    login, register, logout, refreshMe,
    roomKeyToShare, setRoomKeyToShare,
  }), [status, bootError, boot, me, sessionMessage, clearSessionMessage, members, membersState, refreshMembers, selectedMember, login, register, logout, refreshMe, roomKeyToShare]);

  return <AuthContext.Provider value={value}>{children}</AuthContext.Provider>;
}

export function useAuth(): AuthContextValue {
  const context = useContext(AuthContext);
  if (!context) throw new Error('useAuth должен использоваться внутри AuthProvider');
  return context;
}
