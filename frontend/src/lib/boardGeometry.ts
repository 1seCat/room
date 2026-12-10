/**
 * Геометрия доски: координаты и размеры стикеров, преобразования экран ↔ доска.
 * Ограничения совпадают с серверными, чтобы запрос не отклонялся.
 */

export const BOARD_LIMITS = {
  minCoordinate: -100_000,
  maxCoordinate: 100_000,
  minWidth: 80,
  minHeight: 60,
  maxWidth: 2000,
  maxHeight: 2000,
} as const;

export const DEFAULT_STICKER_SIZE = { width: 320, height: 240 } as const;

export const MIN_ZOOM = 0.2;
export const MAX_ZOOM = 2.5;

export interface Geometry {
  x: number;
  y: number;
  width: number;
  height: number;
}

/** Положение начала координат доски на экране (в пикселях) и масштаб. */
export interface BoardView {
  x: number;
  y: number;
  zoom: number;
}

export const DEFAULT_VIEW: BoardView = { x: 40, y: 40, zoom: 1 };

export const RESIZE_HANDLES = ['n', 'ne', 'e', 'se', 's', 'sw', 'w', 'nw'] as const;
export type ResizeHandle = (typeof RESIZE_HANDLES)[number];

function finite(value: number, fallback: number): number {
  return Number.isFinite(value) ? value : fallback;
}

function clamp(value: number, min: number, max: number): number {
  return Math.min(Math.max(value, min), max);
}

/** Округление до 0.1 — с такой точностью координаты хранит сервер. */
export function round1(value: number): number {
  return Math.round(value * 10) / 10;
}

function clampSize(width: number, height: number): { width: number; height: number } {
  return {
    width: round1(clamp(finite(width, DEFAULT_STICKER_SIZE.width), BOARD_LIMITS.minWidth, BOARD_LIMITS.maxWidth)),
    height: round1(clamp(finite(height, DEFAULT_STICKER_SIZE.height), BOARD_LIMITS.minHeight, BOARD_LIMITS.maxHeight)),
  };
}

/** Приводит положение и размер к допустимым пределам доски. */
export function clampGeometry(geometry: Geometry): Geometry {
  return {
    x: round1(clamp(finite(geometry.x, 0), BOARD_LIMITS.minCoordinate, BOARD_LIMITS.maxCoordinate)),
    y: round1(clamp(finite(geometry.y, 0), BOARD_LIMITS.minCoordinate, BOARD_LIMITS.maxCoordinate)),
    ...clampSize(geometry.width, geometry.height),
  };
}

export function moveGeometry(origin: Geometry, dx: number, dy: number): Geometry {
  // Нечисловое смещение (например, от отменённого жеста) не должно переносить стикер в начало координат.
  return clampGeometry({ ...origin, x: origin.x + finite(dx, 0), y: origin.y + finite(dy, 0) });
}

/**
 * Изменяет размер стикера перетаскиванием границы или угла.
 * Противоположная сторона остаётся на месте; стороны, которые тянут, двигаются на dx/dy.
 */
export function resizeGeometry(origin: Geometry, handle: ResizeHandle, dx: number, dy: number): Geometry {
  let { x, y } = origin;
  let width = origin.width;
  let height = origin.height;
  if (handle.includes('e')) width = clamp(origin.width + dx, BOARD_LIMITS.minWidth, BOARD_LIMITS.maxWidth);
  if (handle.includes('s')) height = clamp(origin.height + dy, BOARD_LIMITS.minHeight, BOARD_LIMITS.maxHeight);
  if (handle.includes('w')) {
    width = clamp(origin.width - dx, BOARD_LIMITS.minWidth, BOARD_LIMITS.maxWidth);
    x = origin.x + (origin.width - width);
  }
  if (handle.includes('n')) {
    height = clamp(origin.height - dy, BOARD_LIMITS.minHeight, BOARD_LIMITS.maxHeight);
    y = origin.y + (origin.height - height);
  }
  return clampGeometry({ x, y, width, height });
}

function intersects(a: Geometry, b: Geometry, gap: number): boolean {
  return a.x < b.x + b.width + gap
    && a.x + a.width + gap > b.x
    && a.y < b.y + b.height + gap
    && a.y + a.height + gap > b.y;
}

/**
 * Ищет место для нового стикера: если выбранная позиция пересекается с существующими,
 * сдвигает её по диагонали, пока не найдётся свободная.
 */
export function findFreeSpot(candidate: Geometry, occupied: Geometry[], gap = 24, maxSteps = 40): Geometry {
  let current = candidate;
  for (let step = 0; step < maxSteps; step++) {
    if (!occupied.some((other) => intersects(current, other, gap))) return current;
    current = clampGeometry({ ...candidate, x: candidate.x + (step + 1) * 48, y: candidate.y + (step + 1) * 48 });
  }
  return current;
}

/** Точка экрана → точка доски. rect — положение холста на странице. */
export function screenToBoard(
  clientX: number,
  clientY: number,
  rect: { left: number; top: number },
  view: BoardView,
): { x: number; y: number } {
  return { x: (clientX - rect.left - view.x) / view.zoom, y: (clientY - rect.top - view.y) / view.zoom };
}

/** Центр видимой области в координатах доски. */
export function centerOfView(viewport: { width: number; height: number }, view: BoardView): { x: number; y: number } {
  return { x: (viewport.width / 2 - view.x) / view.zoom, y: (viewport.height / 2 - view.y) / view.zoom };
}

/** Масштабирование вокруг точки экрана: точка под курсором остаётся на месте. */
export function zoomView(view: BoardView, factor: number, originX: number, originY: number): BoardView {
  const zoom = clamp(view.zoom * factor, MIN_ZOOM, MAX_ZOOM);
  const ratio = zoom / view.zoom;
  return {
    zoom,
    x: originX - (originX - view.x) * ratio,
    y: originY - (originY - view.y) * ratio,
  };
}

/** Вписывает все стикеры в видимую область. */
export function fitView(geometries: Geometry[], viewport: { width: number; height: number }, padding = 60): BoardView {
  if (geometries.length === 0 || viewport.width <= 0 || viewport.height <= 0) return DEFAULT_VIEW;
  const minX = Math.min(...geometries.map((g) => g.x));
  const minY = Math.min(...geometries.map((g) => g.y));
  const maxX = Math.max(...geometries.map((g) => g.x + g.width));
  const maxY = Math.max(...geometries.map((g) => g.y + g.height));
  const width = Math.max(maxX - minX, 1);
  const height = Math.max(maxY - minY, 1);
  const zoom = clamp(Math.min((viewport.width - padding * 2) / width, (viewport.height - padding * 2) / height, 1.25), MIN_ZOOM, MAX_ZOOM);
  return {
    zoom,
    x: (viewport.width - width * zoom) / 2 - minX * zoom,
    y: (viewport.height - height * zoom) / 2 - minY * zoom,
  };
}
