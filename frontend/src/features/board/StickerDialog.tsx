import { useEffect, useRef, useState, type KeyboardEvent } from 'react';
import { api, errorDetails, fileUrl, omitErrors } from '../../api';
import type { BoardRecord, StickerType } from '../../api/types';
import { Dialog } from '../../components/Dialog';
import { IconEdit, IconStar, IconTrash } from '../../components/Icons';
import { ImageEditor, type FormImage, type StorageUsage } from '../../components/ImageEditor';
import { ImageGallery, toLightboxImages } from '../../components/ImageGallery';
import { Lightbox } from '../../components/Lightbox';
import { Field, FormGroup, Spinner } from '../../components/ui';
import type { Geometry } from '../../lib/boardGeometry';
import { cls, formatDateTime } from '../../lib/format';
import { geometryToApi } from './Sticker';
import { STICKER_TYPE_LIST, STICKER_TYPES } from './stickerTypes';

/** «create» — новый стикер с положением на доске, «view» — просмотр существующего. */
export type BoardDialogState = { mode: 'create'; geometry: Geometry } | { mode: 'view'; record: BoardRecord };

interface StickerForm {
  type: StickerType;
  title: string;
  text: string;
  images: FormImage[];
}

interface StickerDialogProps {
  state: BoardDialogState;
  /** Актуальная запись из списка — например, после переключения избранного. */
  liveRecord: BoardRecord | null;
  isOwn: boolean;
  usage: StorageUsage;
  onClose: () => void;
  onSaved: (record: BoardRecord, mode: 'create' | 'edit') => void;
  onDeleteRequest: (record: BoardRecord) => void;
  onToggleFavorite: (record: BoardRecord) => void;
}

function fromRecord(record: BoardRecord | null): StickerForm {
  if (!record) return { type: 'tactility', title: '', text: '', images: [] };
  return {
    type: record.type,
    title: record.title,
    text: record.text,
    images: record.images.map((image) => ({
        fileId: image.fileId,
        originalName: image.originalName,
        width: image.width,
        height: image.height,
        attached: true,
      })),
  };
}

/**
 * Просмотр стикера, создание и редактирование.
 * «Отменить» не создаёт запись: загруженные, но не прикреплённые файлы при этом удаляются.
 */
export function StickerDialog({ state, liveRecord, isOwn, usage, onClose, onSaved, onDeleteRequest, onToggleFavorite }: StickerDialogProps) {
  const source = state.mode === 'view' ? (liveRecord ?? state.record) : null;
  const [editing, setEditing] = useState(state.mode === 'create');
  const [form, setForm] = useState<StickerForm>(() => fromRecord(source));
  const [errors, setErrors] = useState<Record<string, string>>({});
  const [saving, setSaving] = useState(false);
  const [preview, setPreview] = useState<number | null>(null);
  const pendingUploads = useRef(new Set<string>());

  useEffect(() => () => {
    // Окно закрыли без сохранения: загруженные, но не прикреплённые файлы больше не нужны.
    for (const fileId of pendingUploads.current) void api.deleteFile(fileId).catch(() => undefined);
  }, []);

  // Ошибка поля относится к прежнему значению: поле изменили — ошибка снята.
  const update = (patch: Partial<StickerForm>) => {
    setForm((previous) => ({ ...previous, ...patch }));
    setErrors((previous) => omitErrors(previous, Object.keys(patch)));
  };

  const save = async () => {
    const input = {
      type: form.type,
      title: form.title.trim(),
      text: form.text,
      imageFileIds: form.images.map((image) => image.fileId),
    };
    setSaving(true);
    setErrors({});
    try {
      let saved: BoardRecord;
      if (state.mode === 'create') {
        saved = await api.createSticker({ ...input, ...geometryToApi(state.geometry) });
      } else if (source) {
        saved = await api.updateSticker(source.id, input);
      } else {
        return;
      }
      // Теперь файлы прикреплены к записи — удалять их при закрытии не нужно.
      pendingUploads.current.clear();
      onSaved(saved, state.mode === 'create' ? 'create' : 'edit');
    } catch (error) {
      const { fields, form: formError } = errorDetails(error);
      setErrors(formError ? { form: formError } : fields);
    } finally {
      setSaving(false);
    }
  };

  const onFormKeyDown = (event: KeyboardEvent<HTMLDivElement>) => {
    if (event.key === 'Enter' && (event.ctrlKey || event.metaKey)) {
      event.preventDefault();
      if (!saving) void save();
    }
  };

  // --- Режим просмотра ---
  if (!editing && source) {
    const record = source;
    const config = STICKER_TYPES[record.type] ?? STICKER_TYPES.other;
    return (
      <>
        <Dialog
          title={record.title || 'Стикер'}
          onClose={onClose}
          width="lg"
          footer={
            <>
              <button type="button" className="button" onClick={() => onToggleFavorite(record)} data-autofocus>
                <IconStar filled={record.isFavorite} />
                {record.isFavorite ? 'Убрать из избранного' : 'В избранное'}
              </button>
              {isOwn && (
                <button type="button" className="button button--danger" onClick={() => onDeleteRequest(record)}>
                  <IconTrash />
                  Удалить
                </button>
              )}
              <span className="dialog__spacer" />
              <button type="button" className="button" onClick={onClose}>Закрыть</button>
              {isOwn && (
                <button type="button" className="button button--primary" onClick={() => setEditing(true)}>
                  <IconEdit />
                  Редактировать
                </button>
              )}
            </>
          }
        >
          <div className={cls('record-view', `record-view--${record.type}`)}>
            <span className="record-view__type">
              {config.icon}
              {config.label}
            </span>
            <h3 className="record-view__title">{record.title}</h3>
            {record.text && <p className="record-view__text">{record.text}</p>}
            <ImageGallery images={record.images} onOpen={setPreview} />
            <p className="record-view__meta">
              Создан {formatDateTime(record.createdAt)} · Изменён {formatDateTime(record.updatedAt)}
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

  // --- Создание и редактирование ---
  return (
    <>
      <Dialog
        title={source ? 'Редактирование стикера' : 'Новый стикер'}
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
        <div className="form" onKeyDown={onFormKeyDown}>
          <FormGroup label="Тип стикера">
            <div className="type-picker">
              {STICKER_TYPE_LIST.map((option) => (
                <button
                  type="button"
                  key={option.type}
                  className={cls('type-picker__option', `type-picker__option--${option.type}`, form.type === option.type && 'is-active')}
                  aria-pressed={form.type === option.type}
                  onClick={() => update({ type: option.type })}
                >
                  {option.icon}
                  <span>{option.label}</span>
                </button>
              ))}
            </div>
          </FormGroup>

          <Field label="Заголовок" error={errors.title} hint={`${form.title.length} из 200`}>
            <input
              className="input"
              value={form.title}
              maxLength={200}
              onChange={(event) => update({ title: event.target.value })}
              data-autofocus
            />
          </Field>

          <Field label="Текст" error={errors.text} hint={`${form.text.length} из 10 000`}>
            <textarea
              className="input"
              rows={6}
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
