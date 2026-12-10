import { fileUrl } from '../../api';
import { IconCalendar, IconSearch } from '../../components/Icons';
import { EmptyState, Spinner } from '../../components/ui';
import { formatISODateLong, formatTimeHM, formatOffset, type DateOnly, type DisplayRule } from '../../lib/datetime';
import { cls, truncate } from '../../lib/format';
import type { DisplayedRecord } from './calendarTypes';

/** Сколько миниатюр записей показывается в списке. */
const THUMB_LIMIT = 4;

interface RecordListProps {
  items: DisplayedRecord[];
  loading: boolean;
  isOwn: boolean;
  ownerName: string;
  periodLabel: string;
  displayRule: DisplayRule;
  today: DateOnly;
  search: string;
  onSearch: (value: string) => void;
  onSelect: (record: DisplayedRecord['record']) => void;
}

function groupByDate(items: DisplayedRecord[]): Map<DateOnly, DisplayedRecord[]> {
  const groups = new Map<DateOnly, DisplayedRecord[]>();
  for (const item of items) {
    const list = groups.get(item.display.date);
    if (list) list.push(item);
    else groups.set(item.display.date, [item]);
  }
  return groups;
}

/**
 * Список записей выбранного пользователя за период. Дни и время — по тому же правилу,
 * что и в календарной сетке.
 */
export function RecordList({
  items, loading, isOwn, ownerName, periodLabel, displayRule, today, search, onSearch, onSelect,
}: RecordListProps) {
  const groups = groupByDate(items);

  return (
    <aside className="record-list" aria-label="Записи календаря">
      <header className="record-list__header">
        <div className="record-list__heading">
          <h2 className="record-list__title">Записи — {ownerName}</h2>
          <span className="record-list__period">{periodLabel}</span>
        </div>
        <div className="search-box">
          <IconSearch />
          <input
            type="search"
            className="input input--with-icon"
            placeholder="Поиск по заголовку и тексту"
            value={search}
            onChange={(event) => onSearch(event.target.value)}
            aria-label="Поиск по записям"
          />
        </div>
      </header>

      <div className="record-list__body">
        {loading && items.length === 0 && (
          <p className="record-list__status"><Spinner /> Загрузка записей…</p>
        )}
        {!loading && items.length === 0 && (
          <EmptyState
            icon={<IconCalendar size={36} />}
            title={search ? 'Ничего не найдено' : 'Записей нет'}
            description={
              search
                ? 'Измените запрос или выберите другой период'
                : isOwn
                  ? 'Нажмите «Запись» или выберите день в календаре'
                  : `У ${ownerName} в этом периоде записей нет`
            }
          />
        )}
        {[...groups].map(([date, list]) => (
          <section key={date} className="record-group">
            <h3 className={cls('record-group__date', date === today && 'is-today')}>
              {formatISODateLong(date)}
              {date === today && ' · сегодня'}
            </h3>
            <ul className="record-group__items">
              {list.map(({ record, display }) => (
                <li key={record.id}>
                  <button type="button" className="record-item" onClick={() => onSelect(record)}>
                    <span className="record-item__time">
                      {formatTimeHM(display.parts)}
                      {displayRule === 'record' && <small>{formatOffset(display.offsetMinutes)}</small>}
                    </span>
                    <span className="record-item__main">
                      <span className="record-item__title">{record.title || 'Без заголовка'}</span>
                      {record.text && <span className="record-item__text">{truncate(record.text, 110)}</span>}
                      {record.images.length > 0 && (
                        <span className="record-item__thumbs" aria-label={`Изображений: ${record.images.length}`}>
                          {record.images.slice(0, THUMB_LIMIT).map((image) => (
                            <img
                              key={image.fileId}
                              className="record-item__thumb"
                              src={fileUrl(image.fileId, 'thumbnail')}
                              alt=""
                              loading="lazy"
                            />
                          ))}
                          {record.images.length > THUMB_LIMIT && (
                            <span className="record-item__more">+{record.images.length - THUMB_LIMIT}</span>
                          )}
                        </span>
                      )}
                    </span>
                  </button>
                </li>
              ))}
            </ul>
          </section>
        ))}
      </div>
    </aside>
  );
}
