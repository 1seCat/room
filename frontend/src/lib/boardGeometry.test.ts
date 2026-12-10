import { describe, expect, it } from 'vitest';
import {
  BOARD_LIMITS,
  centerOfView,
  clampGeometry,
  findFreeSpot,
  fitView,
  moveGeometry,
  resizeGeometry,
  screenToBoard,
  zoomView,
  type Geometry,
} from './boardGeometry';

const origin: Geometry = { x: 100, y: 200, width: 300, height: 200 };

describe('moveGeometry', () => {
  it('moves the sticker and rounds to 0.1', () => {
    expect(moveGeometry(origin, 10.04, -5.06)).toEqual({ x: 110, y: 194.9, width: 300, height: 200 });
  });

  it('keeps the sticker inside the board', () => {
    const moved = moveGeometry(origin, 1_000_000, -1_000_000);
    expect(moved.x).toBe(BOARD_LIMITS.maxCoordinate);
    expect(moved.y).toBe(BOARD_LIMITS.minCoordinate);
  });

  it('ignores non-finite deltas', () => {
    expect(moveGeometry(origin, Number.NaN, Number.NaN)).toEqual(origin);
  });
});

describe('resizeGeometry', () => {
  it('stretches the right edge keeping the left edge in place', () => {
    expect(resizeGeometry(origin, 'e', 50, 999)).toEqual({ x: 100, y: 200, width: 350, height: 200 });
  });

  it('stretches the bottom edge keeping the top edge in place', () => {
    expect(resizeGeometry(origin, 's', 999, 40)).toEqual({ x: 100, y: 200, width: 300, height: 240 });
  });

  it('moves the left edge and keeps the right edge in place', () => {
    expect(resizeGeometry(origin, 'w', -20, 0)).toEqual({ x: 80, y: 200, width: 320, height: 200 });
    expect(resizeGeometry(origin, 'w', 20, 0)).toEqual({ x: 120, y: 200, width: 280, height: 200 });
  });

  it('moves the top edge and keeps the bottom edge in place', () => {
    expect(resizeGeometry(origin, 'n', 0, 10)).toEqual({ x: 100, y: 210, width: 300, height: 190 });
  });

  it('resizes from a corner in both directions', () => {
    expect(resizeGeometry(origin, 'se', 100, -50)).toEqual({ x: 100, y: 200, width: 400, height: 150 });
    expect(resizeGeometry(origin, 'nw', 10, 10)).toEqual({ x: 110, y: 210, width: 290, height: 190 });
  });

  it('never goes below the minimum size', () => {
    const tiny = resizeGeometry(origin, 'se', -5000, -5000);
    expect(tiny.width).toBe(BOARD_LIMITS.minWidth);
    expect(tiny.height).toBe(BOARD_LIMITS.minHeight);
    // Левый и верхний края при этом остаются на месте.
    expect(tiny.x).toBe(100);
    expect(tiny.y).toBe(200);
  });

  it('keeps the opposite edge in place when hitting the minimum size', () => {
    const shrunk = resizeGeometry(origin, 'nw', 5000, 5000);
    expect(shrunk.width).toBe(BOARD_LIMITS.minWidth);
    expect(shrunk.height).toBe(BOARD_LIMITS.minHeight);
    expect(shrunk.x + shrunk.width).toBe(origin.x + origin.width);
    expect(shrunk.y + shrunk.height).toBe(origin.y + origin.height);
  });

  it('never exceeds the maximum size', () => {
    const huge = resizeGeometry(origin, 'se', 5000, 5000);
    expect(huge.width).toBe(BOARD_LIMITS.maxWidth);
    expect(huge.height).toBe(BOARD_LIMITS.maxHeight);
  });
});

describe('clampGeometry', () => {
  it('replaces invalid values with defaults', () => {
    // Нечисловые координаты и размер заменяются безопасными значениями.
    expect(clampGeometry({ x: Number.NaN, y: Number.POSITIVE_INFINITY, width: Number.NaN, height: -5 })).toEqual({
      x: 0,
      y: 0,
      width: 320,
      height: BOARD_LIMITS.minHeight,
    });
    expect(clampGeometry({ x: 1, y: 2, width: 10_000, height: 10_000 })).toEqual({
      x: 1,
      y: 2,
      width: BOARD_LIMITS.maxWidth,
      height: BOARD_LIMITS.maxHeight,
    });
  });
});

describe('findFreeSpot', () => {
  const existing: Geometry = { x: 300, y: 200, width: 320, height: 240 };

  it('keeps the spot when it is free', () => {
    expect(findFreeSpot({ x: 0, y: 0, width: 320, height: 240 }, [{ x: 400, y: 400, width: 320, height: 240 }]))
      .toEqual({ x: 0, y: 0, width: 320, height: 240 });
    // Позиция вплотную (меньше отступа) считается занятой.
    expect(findFreeSpot({ x: 0, y: 0, width: 320, height: 240 }, [{ x: 340, y: 0, width: 320, height: 240 }]).x).not.toBe(0);
    expect(findFreeSpot({ x: 100, y: 100, width: 320, height: 240 }, [])).toEqual({ x: 100, y: 100, width: 320, height: 240 });
  });

  it('shifts the sticker diagonally until nothing overlaps', () => {
    const same: Geometry = { x: 300, y: 200, width: 320, height: 240 };
    const spot = findFreeSpot(same, [existing]);
    expect(spot).not.toEqual(same);
    // Ни один из углов нового стикера не попадает в занятую область (с отступом).
    const overlap = spot.x < existing.x + existing.width + 24 && spot.x + spot.width + 24 > existing.x
      && spot.y < existing.y + existing.height + 24 && spot.y + spot.height + 24 > existing.y;
    expect(overlap).toBe(false);
    expect(spot.x).toBeGreaterThan(same.x);
    expect(spot.y).toBeGreaterThan(same.y);
  });
});

describe('screenToBoard', () => {
  it('applies pan and zoom', () => {
    expect(screenToBoard(240, 140, { left: 0, top: 0 }, { x: 40, y: 40, zoom: 2 })).toEqual({ x: 100, y: 50 });
    expect(screenToBoard(240, 140, { left: 100, top: 100 }, { x: 40, y: 40, zoom: 0.5 })).toEqual({ x: 200, y: 0 });
  });
});

describe('centerOfView', () => {
  it('returns the board point in the middle of the viewport', () => {
    expect(centerOfView({ width: 1000, height: 600 }, { x: 0, y: 0, zoom: 1 })).toEqual({ x: 500, y: 300 });
    // Начало координат доски сдвинуто в центр экрана: там и находится центр видимой области.
    expect(centerOfView({ width: 1000, height: 600 }, { x: 500, y: 300, zoom: 2 })).toEqual({ x: 0, y: 0 });
    expect(centerOfView({ width: 1000, height: 600 }, { x: 0, y: 0, zoom: 2 })).toEqual({ x: 250, y: 150 });
  });
});

describe('zoomView', () => {
  it('keeps the point under the cursor fixed', () => {
    const view = { x: 100, y: 50, zoom: 1 };
    const zoomed = zoomView(view, 2, 400, 300);
    expect(zoomed.zoom).toBe(2);
    expect(zoomed.x).toBe(400 - (400 - 100) * 2);
    expect(zoomed.y).toBe(300 - (300 - 50) * 2);
  });

  it('respects zoom limits', () => {
    expect(zoomView({ x: 0, y: 0, zoom: 0.25 }, 0.1, 0, 0).zoom).toBe(0.2);
    expect(zoomView({ x: 0, y: 0, zoom: 2 }, 10, 0, 0).zoom).toBe(2.5);
  });
});

describe('fitView', () => {
  it('returns the default view when there are no stickers', () => {
    expect(fitView([], { width: 800, height: 600 })).toEqual({ x: 40, y: 40, zoom: 1 });
  });

  it('fits all stickers with margins', () => {
    const view = fitView(
      [{ x: 0, y: 0, width: 400, height: 300 }, { x: 600, y: 500, width: 400, height: 300 }],
      { width: 1000, height: 600 },
      50,
    );
    const left = 0 * view.zoom + view.x;
    const right = 1000 * view.zoom + view.x;
    const top = 0 * view.zoom + view.y;
    const bottom = 800 * view.zoom + view.y;
    expect(left).toBeGreaterThanOrEqual(0);
    expect(right).toBeLessThanOrEqual(1000);
    expect(top).toBeGreaterThanOrEqual(0);
    expect(bottom).toBeLessThanOrEqual(600);
  });
});
