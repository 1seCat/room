import { useCallback, useRef } from 'react';

/**
 * Защита от гонки между фоновым обновлением списка и изменением данных.
 *
 * Список перечитывается при возврате на вкладку. Если ответ такой загрузки придёт после
 * изменения (например, переключения избранного), он затрёт уже обновлённое состояние
 * устаревшими данными. Поэтому загрузка, начавшаяся до изменения или во время него, отбрасывается.
 */
export function useMutationGuard() {
  const epoch = useRef(0);
  const inFlight = useRef(0);

  /** Начало изменения данных: загрузки, которые начались раньше, становятся неактуальными. */
  const begin = useCallback(() => {
    epoch.current += 1;
  }, []);

  /** Выполняет изменение данных, блокируя фоновые загрузки на его время. */
  const mutate = useCallback(async (operation: () => Promise<void>) => {
    epoch.current += 1;
    inFlight.current += 1;
    try {
      await operation();
    } finally {
      inFlight.current -= 1;
    }
  }, []);

  /**
   * Вызывается перед загрузкой. Возвращает `null`, если загрузку выполнять нельзя,
   * иначе — функцию, которая сообщает, актуален ли ещё результат.
   */
  const startLoad = useCallback((): (() => boolean) | null => {
    if (inFlight.current > 0) return null;
    const startedEpoch = epoch.current;
    return () => epoch.current === startedEpoch;
  }, []);

  return { begin, mutate, startLoad };
}
