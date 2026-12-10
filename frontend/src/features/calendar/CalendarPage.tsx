import { useEffect, useMemo, useState } from 'react';
import { api, describeError } from '../../api';
import type { CalendarRecord } from '../../api/types';
import { IconChevronLeft, IconChevronRight, IconPlus } from '../../components/Icons';
import { ConfirmDialog } from '../../components/ConfirmDialog';
import { useToast } from '../../components/Toast';
import { ErrorBanner } from '../../components/ui';
import type { StorageUsage } from '../../components/ImageEditor';
import {
  displayTime,
  getZonedParts,
  isValidTimeZone,
  todayISO,
  type DateOnly,
  type DisplayRule,
} from '../../lib/datetime';
import { cls, readStoredString, storeString } from '../../lib/format';
import { useMutationGuard } from '../../lib/useMutationGuard';
import {
  CALENDAR_VIEW_MODES,
  VIEW_MODE_LABELS,
  computePeriod,
  periodUtcRange,
  shiftAnchor,
  type CalendarViewMode,
} from './period';
import { MonthGrid } from './MonthGrid';
import { TimeGrid } from './TimeGrid';
import { RecordList } from './RecordList';
import { RecordDialog } from './RecordDialog';
import type { DisplayedRecord, RecordDialogState, RecordsByDate } from './calendarTypes';
import './calendar.css';

const VIEW_KEY = 'komnata.calendar.view';
const RULE_KEY = 'komnata.calendar.rule';
const DISPLAY_RULES: readonly DisplayRule[] = ['record', 'mine'];
const DEFAULT_MINUTES = 12 * 60;

interface CalendarPageProps {
  ownerId: string;
  isOwn: boolean;
  ownerName: string;
  /** Часовой пояс текущего пользователя из профиля. */
  myTimeZone: string;
  usage: StorageUsage;
}

function toByDate(items: DisplayedRecord[]): RecordsByDate {
  const map: RecordsByDate = new Map();
  for (const item of items) {
    const list = map.get(item.display.date);
    if (list) list.push(item);
    else map.set(item.display.date, [item]);
  }
  return map;
}

/**
 * Личный календарь: календарная сетка (день, неделя, месяц) и список записей.
 * Выбор участника комнаты находится в общей боковой панели.
 */
export function CalendarPage({ ownerId, isOwn, ownerName, myTimeZone, usage }: CalendarPageProps) {
  const toast = useToast();
  const zone = isValidTimeZone(myTimeZone) ? myTimeZone : 'UTC';
  const [viewMode, setViewMode] = useState<CalendarViewMode>(
    () => (readStoredString(VIEW_KEY, CALENDAR_VIEW_MODES) as CalendarViewMode | null) ?? 'month',
  );
  const [displayRule, setDisplayRule] = useState<DisplayRule>(
    () => (readStoredString(RULE_KEY, DISPLAY_RULES) as DisplayRule | null) ?? 'record',
  );
  const [today] = useState<DateOnly>(() => todayISO(zone));
  const [anchor, setAnchor] = useState<DateOnly>(today);
  const [search, setSearch] = useState('');
  const [records, setRecords] = useState<CalendarRecord[] | null>(null);
  const [loading, setLoading] = useState(true);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [dialog, setDialog] = useState<RecordDialogState | null>(null);
  const [pendingDelete, setPendingDelete] = useState<CalendarRecord | null>(null);
  const { begin, mutate, startLoad } = useMutationGuard();

  useEffect(() => storeString(VIEW_KEY, viewMode), [viewMode]);
  useEffect(() => storeString(RULE_KEY, displayRule), [displayRule]);

  const period = useMemo(() => computePeriod(viewMode, anchor), [viewMode, anchor]);
  const range = useMemo(() => periodUtcRange(period.start, period.end), [period]);
  const rangeKey = `${range.fromUtc}/${range.toUtc}`;
  // Диапазон, для которого уже получен ответ (данные или ошибка). Пока он не совпал с текущим — идёт загрузка.
  const [answeredKey, setAnsweredKey] = useState<string | null>(null);

  useEffect(() => {
    let cancelled = false;
    // Во время изменения данных фоновая загрузка вернула бы устаревшее состояние.
    const isCurrent = startLoad();
    if (!isCurrent) return;
    setLoading(true);
    setLoadError(null);
    api.getCalendarRecords(ownerId, range)
      .then((items) => {
        if (cancelled || !isCurrent()) return;
        setRecords(items);
        setAnsweredKey(rangeKey);
      })
      .catch((error: unknown) => {
        if (cancelled || !isCurrent()) return;
        setLoadError(describeError(error));
        setAnsweredKey(rangeKey);
      })
      .finally(() => {
        if (!cancelled) setLoading(false);
      });
    return () => {
      cancelled = true;
    };
  }, [ownerId, range, startLoad]);

  // Записи периода: дата и время берутся по выбранному правилу — одном и том же для сетки и списка.
  const inPeriod = useMemo(() => (records ?? [])
    .map((record) => ({ record, display: displayTime(record, displayRule, zone) }))
    .filter((item) => item.display.date >= period.start && item.display.date <= period.end)
    .sort((a, b) => +new Date(a.record.dateTimeUtc) - +new Date(b.record.dateTimeUtc)), [records, displayRule, zone, period]);

  const query = search.trim().toLowerCase();
  const matching = useMemo(() => (query
    ? inPeriod.filter((item) => item.record.title.toLowerCase().includes(query) || item.record.text.toLowerCase().includes(query))
    : inPeriod), [inPeriod, query]);
  const byDate = useMemo(() => toByDate(matching), [matching]);

  const openCreate = (date?: DateOnly, minutes?: number) => {
    const now = getZonedParts(new Date(), zone);
    const targetDate = date ?? (period.start <= today && today <= period.end ? today : period.start);
    const targetMinutes = minutes ?? (targetDate === today ? Math.min(23 * 60, now.hour * 60) : DEFAULT_MINUTES);
    setDialog({ mode: 'create', preset: { date: targetDate, minutes: targetMinutes } });
  };

  const onSaved = (saved: CalendarRecord, mode: 'create' | 'edit') => {
    // Сервер уже вернул актуальную запись — идущая параллельно загрузка не должна её затереть.
    begin();
    setRecords((current) => {
      const list = current ?? [];
      return mode === 'create' ? [...list, saved] : list.map((record) => (record.id === saved.id ? saved : record));
    });
    setDialog(null);
  };

  const deleteRecord = async () => {
    const target = pendingDelete;
    if (!target) return;
    await mutate(async () => {
      try {
        await api.deleteCalendarRecord(target.id);
        setRecords((current) => (current ?? []).filter((record) => record.id !== target.id));
        setDialog(null);
        setPendingDelete(null);
        toast.show('Запись удалена', 'success');
      } catch (error) {
        toast.show(`Не удалось удалить запись: ${describeError(error)}`, 'error');
      }
    });
  };

  const liveDialogRecord = dialog?.mode === 'view'
    ? (records?.find((record) => record.id === dialog.record.id) ?? dialog.record)
    : null;

  return (
    <section className="calendar" aria-label={`Календарь: ${ownerName}`}>
      <div className="calendar__toolbar">
        <div className="segmented" role="group" aria-label="Вид календаря">
          {CALENDAR_VIEW_MODES.map((mode) => (
            <button
              type="button"
              key={mode}
              className={cls('segmented__button', viewMode === mode && 'is-active')}
              aria-pressed={viewMode === mode}
              onClick={() => setViewMode(mode)}
            >
              {VIEW_MODE_LABELS[mode]}
            </button>
          ))}
        </div>

        <div className="calendar__nav">
          <button
            type="button"
            className="icon-button"
            aria-label="Предыдущий период"
            onClick={() => setAnchor((current) => shiftAnchor(current, viewMode, -1))}
          >
            <IconChevronLeft />
          </button>
          <button type="button" className="button button--small" onClick={() => setAnchor(today)}>Сегодня</button>
          <button
            type="button"
            className="icon-button"
            aria-label="Следующий период"
            onClick={() => setAnchor((current) => shiftAnchor(current, viewMode, 1))}
          >
            <IconChevronRight />
          </button>
        </div>

        <h2 className="calendar__period">{period.label}</h2>

        <div className="calendar__spacer" />

        <select
          className="input input--select"
          value={displayRule}
          onChange={(event) => setDisplayRule(event.target.value as DisplayRule)}
          aria-label="Правило отображения времени"
        >
          <option value="record">Время в поясе записи</option>
          <option value="mine">Время в моём поясе ({zone})</option>
        </select>

        {isOwn && (
          <button type="button" className="button button--primary" onClick={() => openCreate()}>
            <IconPlus />
            Запись
          </button>
        )}
      </div>

      <div className="calendar__body">
        <div className="calendar__grid">
          {!isOwn && <p className="calendar__readonly">Изменять записи может только {ownerName}</p>}
          {loadError && <ErrorBanner message={loadError} />}
          {viewMode === 'month' ? (
            <MonthGrid
              days={period.days}
              monthStart={period.start}
              byDate={byDate}
              today={today}
              writable={isOwn}
              onSlot={(date) => openCreate(date)}
              onSelect={(record) => setDialog({ mode: 'view', record })}
            />
          ) : (
            <TimeGrid
              days={period.days}
              byDate={byDate}
              today={today}
              writable={isOwn}
              dataKey={answeredKey === rangeKey ? rangeKey : null}
              nowZone={displayRule === 'mine' ? zone : null}
              onSlot={(date, minutes) => openCreate(date, minutes)}
              onSelect={(record) => setDialog({ mode: 'view', record })}
            />
          )}
        </div>

        <RecordList
          items={matching}
          loading={loading}
          isOwn={isOwn}
          ownerName={ownerName}
          periodLabel={period.label}
          displayRule={displayRule}
          today={today}
          search={search}
          onSearch={setSearch}
          onSelect={(record) => setDialog({ mode: 'view', record })}
        />
      </div>

      {dialog && (
        <RecordDialog
          state={dialog}
          liveRecord={liveDialogRecord}
          isOwn={isOwn}
          myTimeZone={zone}
          usage={usage}
          onClose={() => setDialog(null)}
          onSaved={onSaved}
          onDeleteRequest={setPendingDelete}
        />
      )}

      {pendingDelete && (
        <ConfirmDialog
          title="Удалить запись?"
          message={`«${pendingDelete.title || 'Без заголовка'}» и её изображения будут удалены без возможности восстановления.`}
          confirmLabel="Удалить"
          onConfirm={deleteRecord}
          onCancel={() => setPendingDelete(null)}
        />
      )}
    </section>
  );
}
