import { useState, type FormEvent } from 'react';
import { errorDetails } from '../../api';
import type { RegisterInput } from '../../api';
import { ZoneSelect } from '../../components/ZoneSelect';
import { ErrorBanner, Field, Spinner } from '../../components/ui';
import { cls } from '../../lib/format';
import { detectDeviceTimeZone } from '../../lib/datetime';
import { useAuth } from './AuthContext';
import './auth.css';

type FormErrors = Record<string, string>;

const LOGIN_PATTERN = /^[\p{L}\p{Nd}_.-]{3,50}$/u;
export const PASSWORD_MIN = 12;
const PASSWORD_MAX = 128;

export function AuthPage() {
  const auth = useAuth();
  const [mode, setMode] = useState<'login' | 'register'>('login');

  return (
    <div className="auth">
      <div className="auth__card">
        <div className="auth__brand">
          <span className="auth__logo" aria-hidden="true">Комната</span>
          <span className="auth__tagline">Визуальная доска со стикерами и календарь</span>
        </div>
        <div className="auth__tabs" role="tablist" aria-label="Вход или регистрация">
          <button type="button" role="tab" aria-selected={mode === 'login'} className={cls('auth__tab', mode === 'login' && 'is-active')} onClick={() => setMode('login')}>Вход</button>
          <button type="button" role="tab" aria-selected={mode === 'register'} className={cls('auth__tab', mode === 'register' && 'is-active')} onClick={() => setMode('register')}>Регистрация</button>
        </div>
        {auth.sessionMessage && <p className="auth__notice" role="status">{auth.sessionMessage}</p>}
        {mode === 'login' ? <LoginForm /> : <RegisterForm />}
      </div>
    </div>
  );
}

function LoginForm() {
  const auth = useAuth();
  const [login, setLogin] = useState('');
  const [password, setPassword] = useState('');
  const [errors, setErrors] = useState<FormErrors>({});
  const [pending, setPending] = useState(false);

  const submit = async (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault();
    const problems: FormErrors = {};
    if (!login.trim()) problems.login = 'Введите логин';
    if (!password) problems.password = 'Введите пароль';
    setErrors(problems);
    if (Object.keys(problems).length > 0) return;
    setPending(true);
    try {
      await auth.login(login.trim(), password);
    } catch (error) {
      const { fields, form } = errorDetails(error);
      setErrors(form ? { form } : fields);
    } finally {
      setPending(false);
    }
  };

  return (
    <form className="auth-form" onSubmit={submit} noValidate>
      {errors.form && <ErrorBanner message={errors.form} />}
      <Field label="Логин" error={errors.login}>
        <input className="input" value={login} onChange={(event) => setLogin(event.target.value)} autoComplete="username" data-autofocus maxLength={50} />
      </Field>
      <Field label="Пароль" error={errors.password}>
        <input className="input" type="password" value={password} onChange={(event) => setPassword(event.target.value)} autoComplete="current-password" />
      </Field>
      <button type="submit" className="button button--primary button--block" disabled={pending}>
        {pending ? <Spinner /> : null}
        Войти
      </button>
    </form>
  );
}

function RegisterForm() {
  const auth = useAuth();
  const [scenario, setScenario] = useState<RegisterInput['scenario']>('create');
  const [login, setLogin] = useState('');
  const [password, setPassword] = useState('');
  const [confirmation, setConfirmation] = useState('');
  const [displayName, setDisplayName] = useState('');
  const [timeZoneId, setTimeZoneId] = useState(() => detectDeviceTimeZone());
  const [roomName, setRoomName] = useState('');
  const [roomKey, setRoomKey] = useState('');
  const [errors, setErrors] = useState<FormErrors>({});
  const [pending, setPending] = useState(false);

  const submit = async (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault();
    const name = login.trim();
    const problems: FormErrors = {};
    if (!LOGIN_PATTERN.test(name)) problems.login = '3–50 символов: буквы, цифры и знаки «_», «-», «.»';
    if (password.length < PASSWORD_MIN || password.length > PASSWORD_MAX) problems.password = `Пароль — от ${PASSWORD_MIN} до ${PASSWORD_MAX} символов`;
    if (confirmation !== password) problems.passwordConfirmation = 'Пароли не совпадают';
    if (scenario === 'join' && !roomKey.trim()) problems.roomKey = 'Введите ключ комнаты';
    setErrors(problems);
    if (Object.keys(problems).length > 0) return;

    setPending(true);
    try {
      await auth.register({
        login: name,
        password,
        passwordConfirmation: confirmation,
        scenario,
        displayName: displayName.trim() || undefined,
        timeZoneId,
        roomName: roomName.trim() || undefined,
        roomKey: scenario === 'join' ? roomKey.trim() : undefined,
      });
    } catch (error) {
      const { fields, form } = errorDetails(error);
      setErrors(form ? { form } : fields);
    } finally {
      setPending(false);
    }
  };

  return (
    <form className="auth-form" onSubmit={submit} noValidate>
      <div className="auth-form__scenario" role="radiogroup" aria-label="Комната">
        <button type="button" role="radio" aria-checked={scenario === 'create'} className={cls('choice-card', scenario === 'create' && 'is-active')} onClick={() => setScenario('create')}>
          <strong>Создать комнату</strong>
          <span>Вы станете владельцем и получите ключ для приглашения участников</span>
        </button>
        <button type="button" role="radio" aria-checked={scenario === 'join'} className={cls('choice-card', scenario === 'join' && 'is-active')} onClick={() => setScenario('join')}>
          <strong>Подключиться к комнате</strong>
          <span>Введите ключ, который вам дал владелец комнаты</span>
        </button>
      </div>

      <Field label="Логин" error={errors.login} hint="Буквы, цифры и знаки «_», «-», «.», 3–50 символов">
        <input className="input" value={login} onChange={(event) => setLogin(event.target.value)} autoComplete="username" maxLength={50} data-autofocus />
      </Field>
      <div className="auth-form__row">
        <Field label="Пароль" error={errors.password} hint="Не менее 12 символов; распространённые пароли не принимаются">
          <input className="input" type="password" value={password} onChange={(event) => setPassword(event.target.value)} autoComplete="new-password" />
        </Field>
        <Field label="Пароль ещё раз" error={errors.passwordConfirmation}>
          <input className="input" type="password" value={confirmation} onChange={(event) => setConfirmation(event.target.value)} autoComplete="new-password" />
        </Field>
      </div>
      <div className="auth-form__row">
        <Field label="Отображаемое имя" error={errors.displayName} hint="Необязательно; если пусто, показывается логин">
          <input className="input" value={displayName} onChange={(event) => setDisplayName(event.target.value)} maxLength={100} />
        </Field>
        <Field label="Часовой пояс" error={errors.timeZoneId} hint="Для календаря; определён по устройству">
          <ZoneSelect value={timeZoneId} onChange={setTimeZoneId} />
        </Field>
      </div>
      {scenario === 'create' ? (
        <Field label="Название комнаты" error={errors.roomName} hint="Необязательно">
          <input className="input" value={roomName} onChange={(event) => setRoomName(event.target.value)} maxLength={100} />
        </Field>
      ) : (
        <Field label="Ключ комнаты" error={errors.roomKey}>
          <input className="input" value={roomKey} onChange={(event) => setRoomKey(event.target.value)} autoComplete="off" placeholder="XXXXX-XXXXX-XXXXX-XXXXX" />
        </Field>
      )}
      {errors.form && <ErrorBanner message={errors.form} />}
      <button type="submit" className="button button--primary button--block" disabled={pending}>
        {pending ? <Spinner /> : null}
        Зарегистрироваться
      </button>
    </form>
  );
}
