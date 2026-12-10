import { useEffect, useRef, useState } from 'react';
import { api, errorDetails, fileUrl, omitErrors } from '../../api';
import type { CalendarRecord } from '../../api/types';
import { Dialog } from '../../components/Dialog';
import { IconEdit, IconTrash } from '../../components/Icons';
import { ImageEditor, type FormImage, type StorageUsage } from '../../components/ImageEditor';
import { ImageGallery, toLightboxImages } from '../../components/ImageGallery';
import { Lightbox } from '../../components/Lightbox';
import { Field, Spinner } from '../../components/ui';
import { ZoneSelect } from '../../components/ZoneSelect';
import {
  formatInstant,
  formatISODateLong,
  formatOffset,
  formatTimeHM,
  formatUtc,
  getOffsetMinutes,
  getZonedParts,
  isValidTimeZone,
  parseLocalDateTime,
  resolveZonedTime,
  type DateOnly,
} from '../../lib/datetime';
import { formatDateTime } from '../../lib/format';
import type { RecordDialogState } from './calendarTypes';

interface RecordForm {
  /** Локальное время без смещения: «ГГГГ-ММ-ДДТЧЧ:ММ». */
  localDateTime: string;
  timeZoneId: string;
  title: string;
  text: string;
  images: FormImage[];
}

interface RecordDialogProps {
  state: RecordDialogState;
  /** Актуальная запись из списка. */
  liveRecord: CalendarRecord | null;
  isOwn: boolean;
  /** Пояс текущего пользователя — по умолчанию для новых записей. */
  myTimeZone: string;
  usage: StorageUsage;
  onClose: () => void;
  onSaved: (record: CalendarRecord, mode: 'create' | 'edit') => void;
  onDeleteRequest: (record: CalendarRecord) => void;
}

function minutesToTime(minutes: number): string {
  return `${String(Math.floor(minutes / 60)).padStart(2, '0')}:${String(minutes % 60).padStart(2, '0')}`;
}

function initialForm(state: RecordDialogState, myTimeZone: string): RecordForm {
  if (state.mode === 'create') {
    return {
      localDateTime: `${state.preset.date}T${minutesToTime(state.preset.minutes)}`,
      timeZoneId: isValidTimeZone(myTimeZone) ? myTimeZone : 'UTC',
      title: '',
      text: '',
      images: [],
    };
  }
  return {
    localDateTime: state.record.localDateTime.slice(0, 16),
    timeZoneId: state.record.timeZoneId,
    title: state.record.title,
    text: state.record.text,
    images: state.record.images.map((image) => ({
      fileId: image.fileId,
      originalName: image.originalName,
      width: image.width,
      height: image.height,
      attached: true,
    })),
  };
}

/** Создание, просмотр и изменение записи календаря. */
export function RecordDialog({ state, liveRecord, isOwn, myTimeZone, usage, onClose, onSaved, onDeleteRequest }: RecordDialogProps) {
  const source = state.mode === 'view' ? (liveRecord ?? state.record) : state.mode === 'edit' ? state.record : null;
  const [editing, setEditing] = useState(state.mode === 'create' || state.mode === 'edit');
  const [form, setForm] = useState<RecordForm>(() => initialForm(state, myTimeZone));
  const [errors, setErrors] = useState<Record<string, string>>({});
  const [saving, setSaving] = useState(false);
  const [preview, setPreview] = useState<number | null>(null);
  const pendingUploads = useRef(new Set<string>());

  useEffect(() => () => {
    for (const fileId of pendingUploads.current) void api.deleteFile(fileId).catch(() => undefined);
  }, []);

  // Ошибка поля относится к прежнему значению: поле изменили — ошибка снята.
  // Ошибка времени («такого времени не существует») зависит и от даты, и от пояса — снимаются обе.
  const update = (patch: Partial<RecordForm>) => {
    setForm((previous) => ({ ...previous, ...patch }));
    setErrors((previous) => omitErrors(previous, [
      ...Object.keys(patch),
      ...('localDateTime' in patch ? ['timeZoneId'] : []),
      ...('timeZoneId' in patch ? ['localDateTime'] : []),
    ]));
  };

  const save = async () => {
    const input = {
      localDateTime: `${form.localDateTime}:00`,
      timeZoneId: form.timeZoneId,
      title: form.title.trim(),
      text: form.text,
      imageFileIds: form.images.map((image) => image.fileId),
    };
    setSaving(true);
    setErrors({});
    try {
      let saved: CalendarRecord;
      if (state.mode === 'create') {
        saved = await api.createCalendarRecord(input);
      } else if (source) {
        saved = await api.updateCalendarRecord(source.id, input);
      } else {
        return;
      }
      pendingUploads.current.clear();
      onSaved(saved, state.mode === 'create' ? 'create' : 'edit');
    } catch (error) {
      const { fields, form: formError } = errorDetails(error);
      setErrors(formError ? { form: formError } : fields);
    } finally {
      setSaving(false);
    }
  };

  // --- Просмотр ---
  if (!editing && source) {
    const record = source;
    const instant = new Date(record.dateTimeUtc);
    const ownZone = isValidTimeZone(myTimeZone) ? myTimeZone : 'UTC';
    const local = parseLocalDateTime(record.localDateTime) ?? getZonedParts(instant, record.timeZoneId);
    const localDate: DateOnly = `${local.year}-${String(local.month).padStart(2, '0')}-${String(local.day).padStart(2, '0')}`;
    return (
      <>
        <Dialog
          title={record.title || 'Запись'}
          onClose={onClose}
          width="lg"
          footer={
            <>
              <span className="dialog__spacer" />
              <button type="button" className="button" onClick={onClose} data-autofocus>Закрыть</button>
              {isOwn && (
                <button type="button" className="button button--danger" onClick={() => onDeleteRequest(record)}>
                  <IconTrash />
                  Удалить
                </button>
              )}
              {isOwn && (
                <button type="button" className="button button--primary" onClick={() => setEditing(true)}>
                  <IconEdit />
                  Изменить
                </button>
              )}
            </>
          }
        >
          <div className="record-view">
            <h3 className="record-view__title">{record.title}</h3>
            <dl className="record-details">
              <div>
                <dt>Дата и время</dt>
                <dd>
                  {formatISODateLong(localDate)} · {formatTimeHM(local)}
                  <span className="record-details__zone">{record.timeZoneId} ({formatOffset(record.utcOffsetMinutes)})</span>
                </dd>
              </div>
              {record.timeZoneId !== ownZone && (
                <div>
                  <dt>В вашем поясе</dt>
                  <dd>
                    {formatInstant(instant, ownZone)}
                    <span className="record-details__zone">{ownZone}</span>
                  </dd>
                </div>
              )}
              <div>
                <dt>UTC</dt>
                <dd>{formatUtc(instant)}</dd>
              </div>
            </dl>
            {record.text && <p className="record-view__text">{record.text}</p>}
            <ImageGallery images={record.images} onOpen={setPreview} />
            <p className="record-view__meta">
              Создана {formatDateTime(record.createdAt)} · Изменена {formatDateTime(record.updatedAt)}
            </p>
          </div>
        </Dialog>
        {preview !== null && (
          <Lightbox
            images={toLightboxImages(record.images)}
            index={preview}
            onNavigate={setPreview}
            onClose={() => setPreview(null)}
          />
        )}
      </>
    );
  }

  // --- Форма ---
  const parts = parseLocalDateTime(form.localDateTime);
  const zoneValid = isValidTimeZone(form.timeZoneId);
  const resolution = parts && zoneValid ? resolveZonedTime(parts, form.timeZoneId) : null;
  const zoneNotes: string[] = [];
  if (resolution && !resolution.exists) {
    zoneNotes.push('Такого времени не существует в этом поясе: в эту ночь часы переводят вперёд.');
  } else if (resolution && resolution.ambiguous) {
    zoneNotes.push('Это время существует дважды из-за перевода часов. Будет сохранён более поздний момент.');
  }
  const zoneHint = zoneValid
    ? `Пояс, в котором вводится время: ${form.timeZoneId}${resolution ? ` (${formatOffset(getOffsetMinutes(resolution.instant, form.timeZoneId))})` : ''}`
    : 'Неизвестный часовой пояс';

  return (
    <>
      <Dialog
        title={source ? 'Изменение записи' : 'Новая запись'}
        onClose={onClose}
        dismissible={!saving}
        width="lg"
        footer={
          <>
            <span className="dialog__hint">Ctrl+Enter — сохранить</span>
            <span className="dialog__spacer" />
            <button type="button" className="button" onClick={onClose} disabled={saving}>Отменить</button>
            <button type="button" className="button button--primary" onClick={() => void save()} disabled={saving}>
              {saving ? <Spinner /> : null}
              Сохранить
            </button>
          </>
        }
      >
        <div
          className="form"
          onKeyDown={(event) => {
            if (event.key === 'Enter' && (event.ctrlKey || event.metaKey)) {
              event.preventDefault();
              if (!saving) void save();
            }
          }}
        >
          <Field label="Дата и время" error={errors.localDateTime}>
            <input
              className="input"
              type="datetime-local"
              value={form.localDateTime}
              onChange={(event) => update({ localDateTime: event.target.value })}
              data-autofocus
            />
          </Field>

          <Field label="Часовой пояс" error={errors.timeZoneId} hint={zoneHint}>
            <ZoneSelect value={form.timeZoneId} onChange={(timeZoneId) => update({ timeZoneId })} disabled={saving} />
          </Field>
          {zoneNotes.map((note) => (
            <p key={note} className="form__note" role="status">{note}</p>
          ))}

          <Field label="Заголовок" error={errors.title} hint={`${form.title.length} из 200`}>
            <input
              className="input"
              value={form.title}
              maxLength={200}
              onChange={(event) => update({ title: event.target.value })}
            />
          </Field>

          <Field label="Текст" error={errors.text} hint={`${form.text.length} из 10 000`}>
            <textarea
              className="input"
              rows={5}
              maxLength={10000}
              value={form.text}
              onChange={(event) => update({ text: event.target.value })}
            />
          </Field>

          <ImageEditor
            images={form.images}
            onChange={(images) => update({ images })}
            usage={usage}
            disabled={saving}
            onUploaded={(fileId) => pendingUploads.current.add(fileId)}
            onDiscarded={(fileId) => pendingUploads.current.delete(fileId)}
            onPreview={setPreview}
          />

          {errors.form && <p className="form__error" role="alert">{errors.form}</p>}
        </div>
      </Dialog>
      {preview !== null && (
        <Lightbox
          images={form.images.map((image) => ({ url: fileUrl(image.fileId), title: image.originalName }))}
          index={preview}
          onNavigate={setPreview}
          onClose={() => setPreview(null)}
        />
      )}
    </>
  );
}
