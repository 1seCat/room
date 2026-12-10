// Типы ответов API — зеркала контрактов сервера (Komnata.Api).
// Перечисления приходят строками в camelCase.

export type RoomRole = 'owner' | 'member';

export interface UserDto {
  id: string;
  login: string;
  displayName: string;
  timeZoneId: string;
  createdAt: string;
}

export interface RoomDto {
  id: string;
  name: string;
  role: RoomRole;
  isOwner: boolean;
  memberCount: number;
}

export interface AuthResponse {
  user: UserDto;
  room: RoomDto | null;
  /** Ключ комнаты. Показывается один раз — при создании. */
  roomKey: string | null;
  storageUsedBytes: number;
  storageLimitBytes: number;
}

export interface MeResponse {
  user: UserDto;
  room: RoomDto | null;
  storageUsedBytes: number;
  storageLimitBytes: number;
  csrfToken: string;
  csrfHeaderName: string;
}

export interface CsrfTokenResponse {
  requestToken: string;
  headerName: string;
}

export interface RoomMember {
  userId: string;
  displayName: string;
  login: string;
  role: RoomRole;
  joinedAt: string;
}

export interface RoomMembersResponse {
  roomId: string;
  items: RoomMember[];
}

export type StickerType = 'tactility' | 'activity' | 'product' | 'other';

export interface ImageDto {
  fileId: string;
  sortOrder: number;
  originalName: string;
  width: number;
  height: number;
}

export interface BoardRecord {
  id: string;
  type: StickerType;
  title: string;
  text: string;
  positionX: number;
  positionY: number;
  width: number;
  height: number;
  createdAt: string;
  updatedAt: string;
  /** Добавил ли текущий пользователь стикер в избранное. Персонально для каждого. */
  isFavorite: boolean;
  images: ImageDto[];
}

export interface BoardResponse {
  userId: string;
  displayName: string;
  records: BoardRecord[];
}

export interface CalendarRecord {
  id: string;
  /** Момент времени в UTC, например «2026-12-01T12:30:00Z». */
  dateTimeUtc: string;
  /** Часовой пояс IANA, в котором вводилось время. */
  timeZoneId: string;
  /** Локальное время в поясе записи без смещения, например «2026-12-01T15:30:00». */
  localDateTime: string;
  utcOffsetMinutes: number;
  /** Календарная дата в поясе записи, «ГГГГ-ММ-ДД». */
  localDate: string;
  title: string;
  text: string;
  createdAt: string;
  updatedAt: string;
  images: ImageDto[];
}

export interface CalendarRecordsResponse {
  userId: string;
  records: CalendarRecord[];
}

export interface FileDto {
  id: string;
  originalName: string;
  contentType: string;
  size: number;
  width: number;
  height: number;
  createdAt: string;
}

/** Ответ об ошибке в формате ProblemDetails (RFC 9457). */
export interface ProblemDetails {
  type?: string;
  title?: string;
  status?: number;
  detail?: string;
  code?: string;
  traceId?: string;
  /** Ошибки по полям формы, ключи в camelCase. */
  errors?: Record<string, string[]>;
}
