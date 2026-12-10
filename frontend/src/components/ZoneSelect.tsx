import { useMemo } from 'react';
import { detectDeviceTimeZone, groupTimeZones, listTimeZones, zoneCity } from '../lib/datetime';

interface ZoneSelectProps {
  /** Идентификатор IANA, например «Europe/Moscow». */
  value: string;
  onChange: (zone: string) => void;
  disabled?: boolean;
}

/** Выбор часового пояса IANA, сгруппированного по регионам. */
export function ZoneSelect({ value, onChange, disabled }: ZoneSelectProps) {
  const groups = useMemo(() => groupTimeZones(listTimeZones()), []);
  // Значения может не быть в списке (старый браузер с сокращённым списком) — добавляем, чтобы выбор не терялся.
  const known = groups.some((group) => group.zones.includes(value));
  const current = value || detectDeviceTimeZone();

  return (
    <select
      className="input"
      value={current}
      onChange={(event) => onChange(event.target.value)}
      disabled={disabled}
    >
      {!known && <option value={current}>{current}</option>}
      {groups.map((group) => (
        <optgroup key={group.region} label={group.label}>
          {group.zones.map((zone) => (
            <option key={zone} value={zone}>{zoneCity(zone)}</option>
          ))}
        </optgroup>
      ))}
    </select>
  );
}
