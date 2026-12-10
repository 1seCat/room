import type { ReactElement } from 'react';
import type { StickerType } from '../../api/types';

/** Описание типа стикера. Цвет и иконку задаёт приложение — пользователь меняет только тип. */
export interface StickerTypeConfig {
  type: StickerType;
  label: string;
  icon: ReactElement;
}

const ICON_PROPS = {
  width: 16,
  height: 16,
  viewBox: '0 0 24 24',
  fill: 'none',
  stroke: 'currentColor',
  strokeWidth: 2,
  strokeLinecap: 'round',
  strokeLinejoin: 'round',
  'aria-hidden': true,
} as const;

export const STICKER_TYPES: Record<StickerType, StickerTypeConfig> = {
  tactility: {
    type: 'tactility',
    label: 'Тактильность',
    icon: (
      <svg {...ICON_PROPS}>
        <path d="M18 11V6a2 2 0 0 0-2-2a2 2 0 0 0-2 2" />
        <path d="M14 10V4a2 2 0 0 0-2-2a2 2 0 0 0-2 2v2" />
        <path d="M10 10.5V6a2 2 0 0 0-2-2a2 2 0 0 0-2 2v8" />
        <path d="M18 8a2 2 0 1 1 4 0v6a8 8 0 0 1-8 8h-2c-2.8 0-4.5-.86-5.99-2.34l-3.6-3.6a2 2 0 0 1 2.83-2.82L7 15" />
      </svg>
    ),
  },
  activity: {
    type: 'activity',
    label: 'Занятие',
    icon: (
      <svg {...ICON_PROPS}>
        <path d="M4 14a1 1 0 0 1-.78-1.63l9.9-10.2a.5.5 0 0 1 .86.46l-1.92 6.02A1 1 0 0 0 13 10h7a1 1 0 0 1 .78 1.63l-9.9 10.2a.5.5 0 0 1-.86-.46l1.92-6.02A1 1 0 0 0 11 14z" />
      </svg>
    ),
  },
  product: {
    type: 'product',
    label: 'Товар',
    icon: (
      <svg {...ICON_PROPS}>
        <path d="M6 2 3 6v14a2 2 0 0 0 2 2h14a2 2 0 0 0 2-2V6l-3-4Z" />
        <path d="M3 6h18" />
        <path d="M16 10a4 4 0 0 1-8 0" />
      </svg>
    ),
  },
  other: {
    type: 'other',
    label: 'Разное',
    icon: (
      <svg {...ICON_PROPS}>
        <path d="M16 3H5a2 2 0 0 0-2 2v14a2 2 0 0 0 2 2h11l5-5V5a2 2 0 0 0-2-2Z" />
        <path d="M15 3v4a2 2 0 0 0 2 2h4" />
      </svg>
    ),
  },
};

export const STICKER_TYPE_LIST: StickerTypeConfig[] = [
  STICKER_TYPES.tactility,
  STICKER_TYPES.activity,
  STICKER_TYPES.product,
  STICKER_TYPES.other,
];
