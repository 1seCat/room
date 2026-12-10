import { useRef, useState, type KeyboardEvent, type MouseEvent, type PointerEvent as ReactPointerEvent } from 'react';
import { fileUrl } from '../../api';
import type { BoardRecord } from '../../api/types';
import { IconStar } from '../../components/Icons';
import {
  RESIZE_HANDLES,
  moveGeometry,
  resizeGeometry,
  type Geometry,
  type ResizeHandle,
} from '../../lib/boardGeometry';
import { cls } from '../../lib/format';
import { STICKER_TYPES } from './stickerTypes';

export function geometryOf(record: BoardRecord): Geometry {
  return { x: record.positionX, y: record.positionY, width: record.width, height: record.height };
}

export function geometryToApi(geometry: Geometry): { positionX: number; positionY: number; width: number; height: number } {
  return { positionX: geometry.x, positionY: geometry.y, width: geometry.width, height: geometry.height };
}

interface DragState {
  kind: 'move' | 'resize';
  handle: ResizeHandle | null;
  startBoard: { x: number; y: number };
  startClient: { x: number; y: number };
  origin: Geometry;
  latest: Geometry;
  moved: boolean;
}

/** Нажатие без движения меньше этого расстояния считается кликом и открывает стикер. */
const CLICK_THRESHOLD_PX = 4;

interface StickerProps {
  record: BoardRecord;
  /** Геометрия во время перетаскивания; null — берётся из записи. */
  live: Geometry | null;
  readOnly: boolean;
  toBoard: (clientX: number, clientY: number) => { x: number; y: number };
  onLive: (id: string, geometry: Geometry | null) => void;
  onCommit: (id: string, geometry: Geometry) => void;
  onOpen: (record: BoardRecord) => void;
  onToggleFavorite: (record: BoardRecord) => void;
}

/**
 * Стикер на доске. Владелец доски может перетаскивать его и менять размер за границы и углы;
 * остальные участники видят стикер в режиме просмотра.
 */
export function Sticker({ record, live, readOnly, toBoard, onLive, onCommit, onOpen, onToggleFavorite }: StickerProps) {
  const [dragging, setDragging] = useState(false);
  const dragRef = useRef<DragState | null>(null);
  const config = STICKER_TYPES[record.type] ?? STICKER_TYPES.other;
  const geometry: Geometry = live ?? geometryOf(record);
  const thumbs = record.images.slice(0, 4);

  const onPointerDown = (event: ReactPointerEvent<HTMLDivElement>) => {
    if (readOnly || event.button !== 0 || dragRef.current) return;
    const target = event.target as HTMLElement;
    // Кнопка «избранное» не должна запускать перетаскивание.
    if (target.closest('[data-no-drag]')) return;
    const handleElement = target.closest<HTMLElement>('[data-handle]');
    const handle = (handleElement?.dataset.handle ?? null) as ResizeHandle | null;
    dragRef.current = {
      kind: handle ? 'resize' : 'move',
      handle,
      startBoard: toBoard(event.clientX, event.clientY),
      startClient: { x: event.clientX, y: event.clientY },
      origin: geometryOf(record),
      latest: geometryOf(record),
      moved: false,
    };
    event.currentTarget.setPointerCapture(event.pointerId);
    // Без этого браузер начинает выделять текст вместо перетаскивания.
    event.preventDefault();
  };

  const onPointerMove = (event: ReactPointerEvent<HTMLDivElement>) => {
    const drag = dragRef.current;
    if (!drag) return;
    if (!drag.moved && Math.hypot(event.clientX - drag.startClient.x, event.clientY - drag.startClient.y) < CLICK_THRESHOLD_PX) return;
    if (!drag.moved) {
      drag.moved = true;
      setDragging(true);
    }
    const board = toBoard(event.clientX, event.clientY);
    drag.latest = drag.kind === 'move'
      ? moveGeometry(drag.origin, board.x - drag.startBoard.x, board.y - drag.startBoard.y)
      : resizeGeometry(drag.origin, drag.handle ?? 'se', board.x - drag.startBoard.x, board.y - drag.startBoard.y);
    onLive(record.id, drag.latest);
  };

  const finishDrag = (event: ReactPointerEvent<HTMLElement>, cancelled: boolean) => {
    const drag = dragRef.current;
    if (!drag) return;
    dragRef.current = null;
    setDragging(false);
    if (event.currentTarget.hasPointerCapture(event.pointerId)) event.currentTarget.releasePointerCapture(event.pointerId);
    onLive(record.id, null);
    if (!drag.moved) {
      if (!cancelled) onOpen(record);
      return;
    }
    // При отмене (например, палец ушёл за край экрана) положение не сохраняем.
    if (!cancelled) onCommit(record.id, drag.latest);
  };

  const onKeyDown = (event: KeyboardEvent<HTMLDivElement>) => {
    if (event.key === 'Enter' || event.key === ' ') {
      event.preventDefault();
      onOpen(record);
    }
  };

  // В режиме просмотра перетаскивания нет, и открытие по клику идёт отдельно от логики перетаскивания.
  // Клик по звезде не должен открывать стикер.
  const onOpenClick = (event: MouseEvent<HTMLElement>) => {
    if ((event.target as HTMLElement).closest('[data-no-drag]')) return;
    onOpen(record);
  };

  return (
    <article
      className={cls(
        'sticker',
        `sticker--${record.type}`,
        !readOnly && 'sticker--draggable',
        dragging && 'sticker--dragging',
        record.isFavorite && 'sticker--favorite',
      )}
      style={{ left: geometry.x, top: geometry.y, width: geometry.width, height: geometry.height }}
      data-sticker
      role="button"
      tabIndex={0}
      aria-label={`${config.label}: ${record.title || 'Без заголовка'}${record.isFavorite ? ', в избранном' : ''}`}
      onPointerDown={onPointerDown}
      onPointerMove={onPointerMove}
      onPointerUp={(event) => finishDrag(event, false)}
      onPointerCancel={(event) => finishDrag(event, true)}
      onClick={readOnly ? onOpenClick : undefined}
      onKeyDown={onKeyDown}
    >
      {/* Содержимое обрезается по скруглённым углам, а захваты остаются снаружи — за них удобнее браться. */}
      <div className="sticker__inner">
        <header className="sticker__header">
          <span className="sticker__icon" aria-hidden="true">{config.icon}</span>
          <span className="sticker__type">{config.label}</span>
          <button
            type="button"
            className={cls('sticker__star', record.isFavorite && 'is-active')}
            data-no-drag
            aria-pressed={record.isFavorite}
            aria-label={record.isFavorite ? 'Убрать из избранного' : 'Добавить в избранное'}
            title={record.isFavorite ? 'Убрать из избранного' : 'Добавить в избранное'}
            onClick={() => onToggleFavorite(record)}
          >
            <IconStar filled={record.isFavorite} size={17} />
          </button>
        </header>

        <div className="sticker__body">
          {record.title && <h3 className="sticker__title" title={record.title}>{record.title}</h3>}
          {record.text && <div className="sticker__text">{record.text}</div>}
        </div>

        {thumbs.length > 0 && (
          <div className="sticker__thumbs" aria-hidden="true">
            {thumbs.map((image) => (
              <img key={image.fileId} className="sticker__thumb" src={fileUrl(image.fileId, 'thumbnail')} alt="" draggable={false} />
            ))}
            {record.images.length > thumbs.length && <span className="sticker__more">+{record.images.length - thumbs.length}</span>}
          </div>
        )}
      </div>

      {!readOnly && RESIZE_HANDLES.map((handle) => (
        <div key={handle} className="sticker__handle" data-handle={handle} />
      ))}
    </article>
  );
}
