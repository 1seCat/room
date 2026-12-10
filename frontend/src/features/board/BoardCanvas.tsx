import { useCallback, useEffect, useRef, useState, type PointerEvent as ReactPointerEvent, type ReactNode } from 'react';
import type { BoardRecord } from '../../api/types';
import { DEFAULT_VIEW, screenToBoard, zoomView, type BoardView, type Geometry } from '../../lib/boardGeometry';
import { cls } from '../../lib/format';
import { Sticker } from './Sticker';

/** Насколько далеко можно увести доску от начала координат (в пикселях экрана). */
const PAN_LIMIT = 200_000;

function clampPan(view: BoardView): BoardView {
  return {
    x: Math.min(Math.max(view.x, -PAN_LIMIT), PAN_LIMIT),
    y: Math.min(Math.max(view.y, -PAN_LIMIT), PAN_LIMIT),
    zoom: view.zoom,
  };
}

interface BoardCanvasProps {
  records: BoardRecord[];
  view: BoardView | null;
  readOnly: boolean;
  onViewChange: (view: BoardView) => void;
  onViewportChange: (size: { width: number; height: number }) => void;
  onGeometryCommit: (id: string, geometry: Geometry) => void;
  onOpen: (record: BoardRecord) => void;
  onToggleFavorite: (record: BoardRecord) => void;
  /** Подсказка поверх пустой доски. */
  hint: ReactNode;
}

interface LiveGeometry {
  id: string;
  geometry: Geometry;
}

/**
 * Свободное рабочее поле доски: прокручивается колесом или перетаскиванием фона,
 * масштабируется кнопками или жестом «Ctrl + колесо». Стикеры располагаются в координатах доски.
 */
export function BoardCanvas({
  records, view, readOnly, onViewChange, onViewportChange, onGeometryCommit, onOpen, onToggleFavorite, hint,
}: BoardCanvasProps) {
  const rootRef = useRef<HTMLDivElement>(null);
  const currentView = view ?? DEFAULT_VIEW;
  const viewRef = useRef(currentView);
  viewRef.current = currentView;
  const [live, setLive] = useState<LiveGeometry | null>(null);
  const [panning, setPanning] = useState(false);
  const panRef = useRef<{ x: number; y: number; view: BoardView } | null>(null);

  useEffect(() => {
    const element = rootRef.current;
    if (!element) return;
    const report = () => onViewportChange({ width: element.clientWidth, height: element.clientHeight });
    report();
    const observer = new ResizeObserver(report);
    observer.observe(element);
    return () => observer.disconnect();
  }, [onViewportChange]);

  useEffect(() => {
    const element = rootRef.current;
    if (!element) return;
    // passive: false — иначе страницу нельзя запретить прокручивать колесом.
    const onWheel = (event: WheelEvent) => {
      event.preventDefault();
      const rect = element.getBoundingClientRect();
      const view = viewRef.current;
      if (event.ctrlKey || event.metaKey) {
        onViewChange(zoomView(view, event.deltaY < 0 ? 1.1 : 1 / 1.1, event.clientX - rect.left, event.clientY - rect.top));
      } else {
        onViewChange(clampPan({ ...view, x: view.x - event.deltaX, y: view.y - event.deltaY }));
      }
    };
    element.addEventListener('wheel', onWheel, { passive: false });
    return () => element.removeEventListener('wheel', onWheel);
  }, [onViewChange]);

  const toBoard = useCallback((clientX: number, clientY: number) => {
    const rect = rootRef.current?.getBoundingClientRect();
    return rect ? screenToBoard(clientX, clientY, rect, viewRef.current) : { x: 0, y: 0 };
  }, []);

  const onBackgroundPointerDown = (event: ReactPointerEvent<HTMLDivElement>) => {
    if (event.button !== 0) return;
    const target = event.target as HTMLElement;
    if (target.closest('[data-sticker], [data-no-pan]')) return;
    panRef.current = { x: event.clientX, y: event.clientY, view: viewRef.current };
    event.currentTarget.setPointerCapture(event.pointerId);
    setPanning(true);
  };

  const onBackgroundPointerMove = (event: ReactPointerEvent<HTMLDivElement>) => {
    const pan = panRef.current;
    if (!pan) return;
    onViewChange(clampPan({ ...pan.view, x: pan.view.x + event.clientX - pan.x, y: pan.view.y + event.clientY - pan.y }));
  };

  const onBackgroundPointerUp = (event: ReactPointerEvent<HTMLDivElement>) => {
    if (!panRef.current) return;
    panRef.current = null;
    setPanning(false);
    if (event.currentTarget.hasPointerCapture(event.pointerId)) event.currentTarget.releasePointerCapture(event.pointerId);
  };

  const grid = 40 * currentView.zoom;

  return (
    <div
      ref={rootRef}
      className={cls('board-canvas', readOnly ? 'board-canvas--readonly' : 'board-canvas--editable', panning && 'board-canvas--panning')}
      style={{ backgroundSize: `${grid}px ${grid}px`, backgroundPosition: `${currentView.x}px ${currentView.y}px` }}
      onPointerDown={onBackgroundPointerDown}
      onPointerMove={onBackgroundPointerMove}
      onPointerUp={onBackgroundPointerUp}
      onPointerCancel={onBackgroundPointerUp}
    >
      <div
        className="board-canvas__world"
        style={{ transform: `translate(${currentView.x}px, ${currentView.y}px) scale(${currentView.zoom})` }}
      >
        {records.map((record) => (
          <Sticker
            key={record.id}
            record={record}
            live={live?.id === record.id ? live.geometry : null}
            readOnly={readOnly}
            toBoard={toBoard}
            onLive={(id, geometry) => setLive(geometry ? { id, geometry } : (previous) => (previous?.id === id ? null : previous))}
            onCommit={onGeometryCommit}
            onOpen={onOpen}
            onToggleFavorite={onToggleFavorite}
          />
        ))}
      </div>
      {hint && <div className="board-canvas__hint">{hint}</div>}
    </div>
  );
}
