import { useCallback, useEffect, useMemo, useRef, useState, type ReactNode } from 'react';
import { api, describeError } from '../../api';
import type { BoardRecord, StickerType } from '../../api/types';
import { IconFit, IconPlus, IconRefresh, IconSearch, IconStickyNote, IconZoomIn, IconZoomOut } from '../../components/Icons';
import { ConfirmDialog } from '../../components/ConfirmDialog';
import { useToast } from '../../components/Toast';
import { ErrorBanner, Spinner } from '../../components/ui';
import type { StorageUsage } from '../../components/ImageEditor';
import {
  BOARD_LIMITS,
  DEFAULT_STICKER_SIZE,
  DEFAULT_VIEW,
  centerOfView,
  clampGeometry,
  findFreeSpot,
  fitView,
  zoomView,
  type BoardView,
  type Geometry,
} from '../../lib/boardGeometry';
import { cls } from '../../lib/format';
import { useMutationGuard } from '../../lib/useMutationGuard';
import { BoardCanvas } from './BoardCanvas';
import { geometryOf, geometryToApi } from './Sticker';
import { StickerDialog, type BoardDialogState } from './StickerDialog';
import { STICKER_TYPE_LIST } from './stickerTypes';
import './board.css';

const VIEW_STORAGE_PREFIX = 'komnata.board.view.';

interface BoardPageProps {
  ownerId: string;
  isOwn: boolean;
  ownerName: string;
  usage: StorageUsage;
}

function loadView(ownerId: string): BoardView | null {
  try {
    const raw = window.localStorage.getItem(VIEW_STORAGE_PREFIX + ownerId);
    if (!raw) return null;
    const parsed = JSON.parse(raw) as Partial<BoardView>;
    if (typeof parsed.x === 'number' && typeof parsed.y === 'number' && typeof parsed.zoom === 'number' && parsed.zoom > 0) {
      return { x: parsed.x, y: parsed.y, zoom: parsed.zoom };
    }
  } catch {
    // Повреждённое значение — просто начинаем с исходного вида.
  }
  return null;
}

function saveView(ownerId: string, view: BoardView): void {
  try {
    window.localStorage.setItem(VIEW_STORAGE_PREFIX + ownerId, JSON.stringify(view));
  } catch {
    // Хранилище недоступно — вид не запомнится.
  }
}

/** Визуальная доска: свободное поле со стикерами, поиск, фильтры и избранное. */
export function BoardPage({ ownerId, isOwn, ownerName, usage }: BoardPageProps) {
  const toast = useToast();
  const [records, setRecords] = useState<BoardRecord[] | null>(null);
  const [loading, setLoading] = useState(true);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [search, setSearch] = useState('');
  const [typeFilter, setTypeFilter] = useState<StickerType | 'all'>('all');
  const [favoritesOnly, setFavoritesOnly] = useState(false);
  const [view, setView] = useState<BoardView | null>(null);
  const [viewport, setViewport] = useState({ width: 0, height: 0 });
  // Пока false — при первой загрузке автоматически вписываем стикеры в экран.
  const [viewSettled, setViewSettled] = useState(false);
  const [dialog, setDialog] = useState<BoardDialogState | null>(null);
  const [pendingDelete, setPendingDelete] = useState<BoardRecord | null>(null);
  const recordsRef = useRef<BoardRecord[]>([]);
  recordsRef.current = records ?? [];
  const { begin, mutate, startLoad } = useMutationGuard();

  const load = useCallback(async () => {
    const isCurrent = startLoad();
    // Во время изменения данных фоновая загрузка вернула бы устаревшее состояние.
    if (!isCurrent) return;
    setLoadError(null);
    setLoading(true);
    try {
      const loaded = await api.getBoard(ownerId);
      if (isCurrent()) setRecords(loaded);
    } catch (error) {
      if (isCurrent()) setLoadError(describeError(error));
    } finally {
      setLoading(false);
    }
  }, [ownerId, startLoad]);

  useEffect(() => {
    setRecords(null);
    setDialog(null);
    setPendingDelete(null);
    const saved = loadView(ownerId);
    setView(saved);
    setViewSettled(saved !== null);
    void load();
  }, [ownerId, load]);

  // Автоматически показываем все стикеры, если пользователь ещё не перемещал доску.
  useEffect(() => {
    if (viewSettled || !records || viewport.width === 0 || viewport.height === 0) return;
    setView(records.length > 0 ? fitView(records.map(geometryOf), viewport) : DEFAULT_VIEW);
    setViewSettled(true);
  }, [viewSettled, records, viewport]);

  useEffect(() => {
    if (view) saveView(ownerId, view);
  }, [ownerId, view]);

  // Кто-то мог изменить доску в другом окне — обновляем при возврате на вкладку.
  useEffect(() => {
    const onFocus = () => void load();
    window.addEventListener('focus', onFocus);
    return () => window.removeEventListener('focus', onFocus);
  }, [load]);

  const query = search.trim().toLowerCase();
  const visible = useMemo(() => (records ?? []).filter((record) => {
    if (typeFilter !== 'all' && record.type !== typeFilter) return false;
    if (favoritesOnly && !record.isFavorite) return false;
    if (!query) return true;
    return record.title.toLowerCase().includes(query) || record.text.toLowerCase().includes(query);
  }), [records, typeFilter, favoritesOnly, query]);

  const anyOnScreen = view !== null && visible.some((record) => {
    const left = record.positionX * view.zoom + view.x;
    const top = record.positionY * view.zoom + view.y;
    return left < viewport.width && top < viewport.height && left + record.width * view.zoom > 0 && top + record.height * view.zoom > 0;
  });

  const zoomBy = (factor: number) => {
    setView((current) => (current ? zoomView(current, factor, viewport.width / 2, viewport.height / 2) : current));
  };

  const showAll = () => {
    if (records && records.length > 0) setView(fitView(records.map(geometryOf), viewport));
    else setView(DEFAULT_VIEW);
  };

  const openCreate = () => {
    const center = centerOfView(viewport, view ?? DEFAULT_VIEW);
    const geometry = clampGeometry({
      x: center.x - DEFAULT_STICKER_SIZE.width / 2,
      y: center.y - DEFAULT_STICKER_SIZE.height / 2,
      ...DEFAULT_STICKER_SIZE,
    });
    // Новый стикер не должен закрыть уже имеющиеся.
    setDialog({ mode: 'create', geometry: findFreeSpot(geometry, (records ?? []).map(geometryOf)) });
  };

  const commitGeometry = useCallback((id: string, geometry: Geometry) => {
    const previous = recordsRef.current.find((record) => record.id === id);
    if (!previous) return;
    // Оптимистично показываем новое положение сразу; при ошибке возвращаем прежнее.
    setRecords((current) => (current ?? []).map((record) => (record.id === id ? { ...record, ...geometryToApi(geometry) } : record)));
    void mutate(async () => {
      try {
        await api.moveSticker(id, geometryToApi(geometry));
      } catch (error) {
        toast.show(`Положение не сохранено: ${describeError(error)}`, 'error');
        setRecords((current) => (current ?? []).map((record) => (record.id === id ? previous : record)));
      }
    });
  }, [toast, mutate]);

  const toggleFavorite = useCallback((target: BoardRecord) => {
    const previous = recordsRef.current.find((record) => record.id === target.id);
    if (!previous) return;
    const next = { ...previous, isFavorite: !previous.isFavorite };
    setRecords((current) => (current ?? []).map((record) => (record.id === previous.id ? next : record)));
    void mutate(async () => {
      try {
        await api.setFavorite(previous.id, next.isFavorite);
      } catch (error) {
        toast.show(`Не удалось изменить избранное: ${describeError(error)}`, 'error');
        setRecords((current) => (current ?? []).map((record) => (record.id === previous.id ? previous : record)));
      }
    });
  }, [toast, mutate]);

  const onSaved = (saved: BoardRecord, mode: 'create' | 'edit') => {
    // Сервер уже вернул актуальную запись — идущая параллельно загрузка не должна её затереть.
    begin();
    setRecords((current) => {
      const list = current ?? [];
      return mode === 'create' ? [saved, ...list] : list.map((record) => (record.id === saved.id ? saved : record));
    });
    setDialog(null);
  };

  const deleteRecord = async () => {
    const target = pendingDelete;
    if (!target) return;
    await mutate(async () => {
      try {
        await api.deleteSticker(target.id);
        setRecords((current) => (current ?? []).filter((record) => record.id !== target.id));
        setDialog(null);
        setPendingDelete(null);
        toast.show('Стикер удалён', 'success');
      } catch (error) {
        // Окно подтверждения остаётся открытым — можно повторить.
        toast.show(`Не удалось удалить стикер: ${describeError(error)}`, 'error');
      }
    });
  };

  const liveDialogRecord = dialog?.mode === 'view'
    ? (records?.find((record) => record.id === dialog.record.id) ?? dialog.record)
    : null;

  let hint: ReactNode = null;
  if (!loading && records && visible.length === 0) {
    hint = (
      <div className="board-hint">
        <IconStickyNote size={40} />
        {records.length === 0
          ? (isOwn
            ? <><strong>Доска пока пуста</strong><span>Нажмите «Новый стикер», чтобы добавить первую заметку</span></>
            : <><strong>На доске пока нет стикеров</strong></>)
          : <><strong>Ничего не найдено</strong><span>Измените поиск или фильтры</span></>}
      </div>
    );
  } else if (records && visible.length > 0 && !anyOnScreen) {
    hint = (
      <div className="board-hint board-hint--lost">
        <span>Стикеры за пределами экрана</span>
        <button type="button" className="button button--small" onClick={showAll} data-no-pan>Показать всё</button>
      </div>
    );
  }

  return (
    <section className="board" aria-label={`Доска: ${ownerName}`}>
      <div className="board__toolbar">
        <div className="board__heading">
          <h2 className="board__title">Доска — {ownerName}</h2>
          {!isOwn && <span className="badge" title="Изменять доску может только её владелец">Режим просмотра</span>}
        </div>

        <div className="board__controls">
          <div className="search-box">
            <IconSearch />
            <input
              type="search"
              className="input input--with-icon"
              placeholder="Поиск по заголовку и тексту"
              value={search}
              onChange={(event) => setSearch(event.target.value)}
              aria-label="Поиск по стикерам"
            />
          </div>

          <select
            className="input input--select"
            value={typeFilter}
            onChange={(event) => setTypeFilter(event.target.value as StickerType | 'all')}
            aria-label="Фильтр по типу стикера"
          >
            <option value="all">Все типы</option>
            {STICKER_TYPE_LIST.map((option) => (
              <option key={option.type} value={option.type}>{option.label}</option>
            ))}
          </select>

          <div className="segmented" role="group" aria-label="Какие стикеры показывать">
            <button
              type="button"
              className={cls('segmented__button', !favoritesOnly && 'is-active')}
              aria-pressed={!favoritesOnly}
              onClick={() => setFavoritesOnly(false)}
            >
              Все
            </button>
            <button
              type="button"
              className={cls('segmented__button', favoritesOnly && 'is-active')}
              aria-pressed={favoritesOnly}
              onClick={() => setFavoritesOnly(true)}
            >
              Избранное
            </button>
          </div>
        </div>

        <div className="board__actions">
          <div className="zoom-controls" role="group" aria-label="Масштаб доски">
            <button type="button" className="icon-button" aria-label="Уменьшить масштаб" title="Уменьшить" onClick={() => zoomBy(1 / 1.2)} disabled={!view}>
              <IconZoomOut />
            </button>
            <span className="zoom-controls__value">{Math.round((view?.zoom ?? 1) * 100)}%</span>
            <button type="button" className="icon-button" aria-label="Увеличить масштаб" title="Увеличить" onClick={() => zoomBy(1.2)} disabled={!view}>
              <IconZoomIn />
            </button>
            <button type="button" className="icon-button" aria-label="Показать все стикеры" title="Показать все стикеры" onClick={showAll}>
              <IconFit />
            </button>
          </div>
          <button type="button" className="icon-button" aria-label="Обновить доску" title="Обновить" onClick={() => void load()} disabled={loading}>
            {loading ? <Spinner /> : <IconRefresh />}
          </button>
          {isOwn && (
            <button type="button" className="button button--primary" onClick={openCreate}>
              <IconPlus />
              Новый стикер
            </button>
          )}
        </div>
      </div>

      {loadError && <ErrorBanner message={loadError} onRetry={() => void load()} />}

      <BoardCanvas
        records={visible}
        view={view}
        readOnly={!isOwn}
        onViewChange={setView}
        onViewportChange={setViewport}
        onGeometryCommit={commitGeometry}
        onOpen={(record) => setDialog({ mode: 'view', record })}
        onToggleFavorite={toggleFavorite}
        hint={hint}
      />

      <p className="board__help">
        {isOwn
          ? 'Прокрутка — колесо или перетаскивание фона, масштаб — Ctrl + колесо. Стикер перетаскивается мышью, размер меняется за границу или угол.'
          : 'Прокрутка — колесо или перетаскивание фона, масштаб — Ctrl + колесо. Нажмите на стикер, чтобы открыть его.'}
        {' '}Диапазон координат доски: от {BOARD_LIMITS.minCoordinate} до {BOARD_LIMITS.maxCoordinate}.
      </p>

      {dialog && (
        <StickerDialog
          state={dialog}
          liveRecord={liveDialogRecord}
          isOwn={isOwn}
          usage={usage}
          onClose={() => setDialog(null)}
          onSaved={onSaved}
          onDeleteRequest={setPendingDelete}
          onToggleFavorite={toggleFavorite}
        />
      )}

      {pendingDelete && (
        <ConfirmDialog
          title="Удалить стикер?"
          message={`«${pendingDelete.title || 'Без заголовка'}» и его изображения будут удалены без возможности восстановления.`}
          confirmLabel="Удалить"
          onConfirm={deleteRecord}
          onCancel={() => setPendingDelete(null)}
        />
      )}
    </section>
  );
}
