import type { CalendarRecord } from '../../api/types';
import type { DateOnly, DisplayedTime } from '../../lib/datetime';

/** Запись календаря вместе с её временем по выбранному правилу отображения. */
export interface DisplayedRecord {
  record: CalendarRecord;
  display: DisplayedTime;
}

/** «create» — новая запись с предзаполненной датой и временем, «view» — просмотр, «edit» — изменение. */
export type RecordDialogState =
  | { mode: 'view'; record: CalendarRecord }
  | { mode: 'edit'; record: CalendarRecord }
  | { mode: 'create'; preset: { date: DateOnly; minutes: number } };

/** Записи, сгруппированные по календарным дням. */
export type RecordsByDate = Map<DateOnly, DisplayedRecord[]>;

/** Общие свойства сеток календаря. */
export interface CalendarGridProps {
  /** Дни, которые показывает сетка: 1 для дня, 7 для недели, 42 для месяца. */
  days: DateOnly[];
  byDate: RecordsByDate;
  today: DateOnly;
  /** Может ли текущий пользователь создавать записи (только владелец календаря). */
  writable: boolean;
  onSlot: (date: DateOnly, minutes?: number) => void;
  onSelect: (record: CalendarRecord) => void;
}
