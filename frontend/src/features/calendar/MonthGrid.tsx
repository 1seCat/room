import { WEEKDAYS_SHORT, dayOfMonthISO, formatTimeHM, type DateOnly } from '../../lib/datetime';
import { cls } from '../../lib/format';
import type { CalendarGridProps } from './calendarTypes';

const MAX_CHIPS = 4;

interface MonthGridProps extends CalendarGridProps {
  /** Первый день месяца, которому принадлежит сетка. */
  monthStart: DateOnly;
}

/** Сетка месяца: шесть недель, понедельник — первый день недели. Дни с записями выделяются. */
export function MonthGrid({ days, byDate, today, monthStart, writable, onSlot, onSelect }: MonthGridProps) {
  const month = monthStart.slice(0, 7);

  return (
    <div className="month-grid">
      {WEEKDAYS_SHORT.map((label) => (
        <div key={label} className="month-grid__head" aria-hidden="true">{label}</div>
      ))}
      {days.map((date) => {
        const items = byDate.get(date) ?? [];
        const outside = date.slice(0, 7) !== month;
        return (
          <div
            key={date}
            className={cls(
              'month-cell',
              outside && 'month-cell--outside',
              date === today && 'month-cell--today',
              items.length > 0 && 'month-cell--has-records',
              writable && 'month-cell--writable',
            )}
            onClick={writable ? () => onSlot(date) : undefined}
          >
            <div className="month-cell__date">
              <span className="month-cell__number">{dayOfMonthISO(date)}</span>
              {items.length > 0 && (
                <span className="month-cell__count" aria-label={`Записей: ${items.length}`}>{items.length}</span>
              )}
            </div>
            {items.length > 0 && (
              <div className="month-cell__chips">
                {items.slice(0, MAX_CHIPS).map(({ record, display }) => (
                  <button
                    type="button"
                    key={record.id}
                    className="month-chip"
                    title={`${formatTimeHM(display.parts)} — ${record.title}`}
                    onClick={(event) => {
                      event.stopPropagation();
                      onSelect(record);
                    }}
                  >
                    <span className="month-chip__time">{formatTimeHM(display.parts)}</span>
                    <span className="month-chip__title">{record.title || 'Без заголовка'}</span>
                  </button>
                ))}
                {items.length > MAX_CHIPS && <span className="month-cell__more">ещё {items.length - MAX_CHIPS}</span>}
              </div>
            )}
          </div>
        );
      })}
    </div>
  );
}
