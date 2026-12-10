import { useRef, useState, type ChangeEvent, type DragEvent } from 'react';
import { api, describeError, fileUrl } from '../api';
import { IconChevronLeft, IconChevronRight, IconImage, IconTrash, IconUpload } from './Icons';
import { useToast } from './Toast';
import { useAuth } from '../features/auth/AuthContext';
import { FormGroup, Spinner } from './ui';
import { cls, formatBytes } from '../lib/format';

/** Не более 10 изображений на запись. */
export const MAX_IMAGES = 10;
/** Не более 10 МБ на файл. */
export const MAX_FILE_SIZE = 10 * 1024 * 1024;

const ALLOWED_TYPES = ['image/jpeg', 'image/png', 'image/webp'];
const ALLOWED_EXTENSIONS = ['jpg', 'jpeg', 'png', 'webp'];

export interface FormImage {
  fileId: string;
  originalName: string;
  width: number;
  height: number;
  /** Истина, если файл уже прикреплён к сохранённой записи. Иначе — только что загружен. */
  attached: boolean;
}

export interface StorageUsage {
  usedBytes: number;
  limitBytes: number;
}

interface ImageEditorProps {
  images: FormImage[];
  onChange: (images: FormImage[]) => void;
  usage: StorageUsage;
  disabled?: boolean;
  /** Файл загружен, но ещё не прикреплён к записи. */
  onUploaded: (fileId: string) => void;
  /** Загруженный, но не прикреплённый файл удалён из формы. */
  onDiscarded: (fileId: string) => void;
  onPreview: (index: number) => void;
}

interface Uploading {
  key: string;
  localUrl: string;
  name: string;
}

/** Проверка перед загрузкой, чтобы не отправлять заведомо неподходящий файл. */
export function validateImageFile(file: File): string | null {
  const extension = file.name.includes('.') ? (file.name.split('.').pop() ?? '').toLowerCase() : '';
  const type = file.type.toLowerCase();
  if (!ALLOWED_TYPES.includes(type) && !ALLOWED_EXTENSIONS.includes(extension)) {
    return `«${file.name}»: только JPEG, PNG или WebP`;
  }
  if (file.size === 0) return `«${file.name}»: файл пуст`;
  if (file.size > MAX_FILE_SIZE) return `«${file.name}»: файл больше 10 МБ`;
  return null;
}

/**
 * Изображения записи: загрузка, миниатюры, изменение порядка, удаление отдельных изображений.
 * Файлы загружаются на сервер сразу; прикрепляются к записи при её сохранении.
 */
export function ImageEditor({ images, onChange, usage, disabled = false, onUploaded, onDiscarded, onPreview }: ImageEditorProps) {
  const toast = useToast();
  const { refreshMe } = useAuth();
  const [uploading, setUploading] = useState<Uploading[]>([]);
  const [errors, setErrors] = useState<string[]>([]);
  const [dragging, setDragging] = useState(false);
  const imagesRef = useRef(images);
  const inFlight = useRef(0);
  imagesRef.current = images;

  const upload = async (files: File[]) => {
    const freeSlots = MAX_IMAGES - imagesRef.current.length - inFlight.current;
    const problems: string[] = [];
    const accepted: File[] = [];
    for (const file of files) {
      // Слоты считают только подходящие файлы: отклонённые по формату или размеру их не расходуют.
      if (accepted.length >= freeSlots) {
        problems.push(`Можно прикрепить не более ${MAX_IMAGES} изображений — лишние файлы пропущены`);
        break;
      }
      const problem = validateImageFile(file);
      if (problem) problems.push(problem);
      else accepted.push(file);
    }
    // Новая партия загрузок начинает список сообщений заново; ошибки сервера добавляются по мере ответов.
    setErrors(problems);

    // По одному, чтобы порядок миниатюр совпадал с порядком выбора файлов.
    for (const file of accepted) {
      const localUrl = URL.createObjectURL(file);
      const item: Uploading = { key: localUrl, localUrl, name: file.name };
      inFlight.current += 1;
      setUploading((previous) => [...previous, item]);
      try {
        const uploaded = await api.uploadFile(file);
        onUploaded(uploaded.id);
        onChange([
          ...imagesRef.current,
          { fileId: uploaded.id, originalName: uploaded.originalName, width: uploaded.width, height: uploaded.height, attached: false },
        ]);
      } catch (error) {
        // Сервер проверяет содержимое файла и квоту хранилища — показываем его сообщение.
        setErrors((previous) => [...previous, `«${file.name}»: ${describeError(error)}`]);
      } finally {
        inFlight.current -= 1;
        URL.revokeObjectURL(localUrl);
        setUploading((previous) => previous.filter((entry) => entry.key !== item.key));
      }
    }
    // Занятое место в хранилище изменилось — обновляем подсказку.
    if (accepted.length > 0) void refreshMe();
  };

  const onPick = (event: ChangeEvent<HTMLInputElement>) => {
    const files = Array.from(event.target.files ?? []);
    event.target.value = ''; // чтобы можно было снова выбрать тот же файл
    void upload(files);
  };

  const onDrop = (event: DragEvent<HTMLDivElement>) => {
    event.preventDefault();
    setDragging(false);
    if (!disabled) void upload(Array.from(event.dataTransfer.files));
  };

  const remove = (index: number) => {
    const target = images[index];
    if (!target) return;
    onChange(images.filter((_, position) => position !== index));
    // Уже прикреплённый файл удаляет сервер при сохранении записи.
    if (!target.attached) {
      onDiscarded(target.fileId);
      void api.deleteFile(target.fileId)
        .then(() => refreshMe())
        .catch((error: unknown) => toast.show(`Не удалось удалить файл: ${describeError(error)}`, 'error'));
    }
  };

  const move = (index: number, offset: -1 | 1) => {
    const target = index + offset;
    if (target < 0 || target >= images.length) return;
    const next = [...images];
    [next[index], next[target]] = [next[target], next[index]];
    onChange(next);
  };

  const total = images.length + uploading.length;
  const busy = disabled || uploading.length > 0;

  return (
    <FormGroup
      label="Изображения"
      hint={`JPEG, PNG или WebP, до 10 МБ, не более ${MAX_IMAGES} изображений. Хранилище: ${formatBytes(usage.usedBytes)} из ${formatBytes(usage.limitBytes)}.`}
    >
      <div
        className={cls('image-editor', dragging && 'image-editor--dragging')}
        onDragOver={(event) => { event.preventDefault(); if (!busy) setDragging(true); }}
        onDragLeave={() => setDragging(false)}
        onDrop={onDrop}
      >
        {images.map((image, index) => (
          <div className="image-tile" key={image.fileId}>
            <button
              type="button"
              className="image-tile__preview"
              onClick={() => onPreview(index)}
              aria-label={`Открыть изображение ${index + 1}: ${image.originalName}`}
              title={image.originalName}
            >
              <img src={fileUrl(image.fileId, 'thumbnail')} alt={image.originalName} draggable={false} />
            </button>
            <div className="image-tile__actions">
              <button type="button" className="icon-button" aria-label="Переместить влево" title="Влево" disabled={disabled || index === 0} onClick={() => move(index, -1)}>
                <IconChevronLeft size={16} />
              </button>
              <span className="image-tile__order" title="Порядок в записи">{index + 1}</span>
              <button type="button" className="icon-button" aria-label="Переместить вправо" title="Вправо" disabled={disabled || index === images.length - 1} onClick={() => move(index, 1)}>
                <IconChevronRight size={16} />
              </button>
              <button type="button" className="icon-button icon-button--danger" aria-label={`Удалить изображение ${index + 1}`} title="Удалить" disabled={disabled} onClick={() => remove(index)}>
                <IconTrash size={16} />
              </button>
            </div>
          </div>
        ))}

        {uploading.map((item) => (
          <div className="image-tile image-tile--uploading" key={item.key} aria-label={`Загружается «${item.name}»`}>
            <img src={item.localUrl} alt="" />
            <span className="image-tile__progress"><Spinner /></span>
          </div>
        ))}

        {total < MAX_IMAGES && (
          <label className={cls('image-editor__add', disabled && 'is-disabled')}>
            {dragging ? <IconUpload /> : <IconImage />}
            <span>{dragging ? 'Отпустите, чтобы загрузить' : 'Добавить'}</span>
            <input type="file" accept="image/jpeg,image/png,image/webp,.jpg,.jpeg,.png,.webp" multiple hidden disabled={disabled} onChange={onPick} />
          </label>
        )}
      </div>
      {total >= MAX_IMAGES && <span className="field__hint">Достигнут предел в {MAX_IMAGES} изображений.</span>}
      {errors.length > 0 && (
        <ul className="image-editor__errors" aria-live="polite">
          {errors.map((message, index) => (
            <li key={`${index}-${message}`}>
              <span>{message}</span>
              <button type="button" className="icon-button" aria-label="Убрать сообщение" onClick={() => setErrors((previous) => previous.filter((_, position) => position !== index))}>
                ×
              </button>
            </li>
          ))}
        </ul>
      )}
    </FormGroup>
  );
}
