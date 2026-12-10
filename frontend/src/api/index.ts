import { API_BASE, request } from './client';
import type {
  AuthResponse,
  BoardRecord,
  BoardResponse,
  CalendarRecord,
  CalendarRecordsResponse,
  FileDto,
  MeResponse,
  RoomDto,
  RoomMembersResponse,
  StickerType,
} from './types';

export {
  API_BASE,
  ApiError,
  describeError,
  errorDetails,
  fieldError,
  forgetCsrfToken,
  omitErrors,
  rememberCsrfToken,
  setUnauthorizedHandler,
} from './client';

export interface RegisterInput {
  login: string;
  password: string;
  passwordConfirmation: string;
  scenario: 'create' | 'join';
  displayName?: string;
  timeZoneId?: string;
  roomName?: string;
  roomKey?: string;
}

/** Положение и размер стикера в системе координат доски. */
export interface StickerGeometry {
  positionX: number;
  positionY: number;
  width: number;
  height: number;
}

export interface RecordInput {
  type: StickerType;
  title: string;
  text: string;
  /** Идентификаторы изображений в нужном порядке. */
  imageFileIds: string[];
}

export interface CalendarRecordInput {
  /** Локальное время без смещения: «ГГГГ-ММ-ДДТЧЧ:ММ:СС». Пояс задаётся отдельно. */
  localDateTime: string;
  timeZoneId: string;
  title: string;
  text: string;
  imageFileIds: string[];
}

export interface CreatedRoom {
  room: RoomDto;
  roomKey: string;
}

export interface CalendarRange {
  fromUtc: string;
  toUtc: string;
}

export const api = {
  getMe: () => request<MeResponse>('GET', '/api/me'),

  login: (login: string, password: string) =>
    request<AuthResponse>('POST', '/api/auth/login', { login, password }),

  register: (input: RegisterInput) => request<AuthResponse>('POST', '/api/auth/register', input),

  logout: () => request<void>('POST', '/api/auth/logout'),

  getMembers: () => request<RoomMembersResponse>('GET', '/api/rooms/current/members'),

  createRoom: (name: string) => request<CreatedRoom>('POST', '/api/rooms', { name }),

  joinRoom: (roomKey: string) => request<RoomMembersResponse>('POST', '/api/rooms/join', { roomKey }),

  getBoard: (userId: string) =>
    request<BoardResponse>('GET', `/api/boards/${encodeURIComponent(userId)}`).then((response) => response.records),

  createSticker: (input: RecordInput & StickerGeometry) =>
    request<BoardRecord>('POST', '/api/boards/me/records', input),

  updateSticker: (id: string, input: RecordInput) =>
    request<BoardRecord>('PUT', `/api/boards/me/records/${id}`, input),

  moveSticker: (id: string, geometry: StickerGeometry) =>
    request<void>('PATCH', `/api/boards/me/records/${id}/position`, geometry),

  deleteSticker: (id: string) => request<void>('DELETE', `/api/boards/me/records/${id}`),

  setFavorite: (id: string, favorite: boolean) =>
    request<void>(favorite ? 'PUT' : 'DELETE', `/api/boards/records/${id}/favorite`),

  getCalendarRecords: (userId: string, range: CalendarRange) => {
    const search = new URLSearchParams({ fromUtc: range.fromUtc, toUtc: range.toUtc }).toString();
    return request<CalendarRecordsResponse>('GET', `/api/calendar/users/${encodeURIComponent(userId)}/records?${search}`)
      .then((response) => response.records);
  },

  createCalendarRecord: (input: CalendarRecordInput) =>
    request<CalendarRecord>('POST', '/api/calendar/me/records', input),

  updateCalendarRecord: (id: string, input: CalendarRecordInput) =>
    request<CalendarRecord>('PUT', `/api/calendar/me/records/${id}`, input),

  deleteCalendarRecord: (id: string) => request<void>('DELETE', `/api/calendar/me/records/${id}`),

  uploadFile: (file: File) => {
    const form = new FormData();
    form.append('file', file, file.name);
    return request<FileDto>('POST', '/api/files', form);
  },

  /** Удаляет файл, который ещё не прикреплён к записи. */
  deleteFile: (id: string) => request<void>('DELETE', `/api/files/${id}`),
};

/** Адрес оригинала или миниатюры. Права проверяет сервер по cookie сессии. */
export function fileUrl(fileId: string, variant: 'original' | 'thumbnail' = 'original'): string {
  return `${API_BASE}/api/files/${encodeURIComponent(fileId)}${variant === 'thumbnail' ? '?variant=thumbnail' : ''}`;
}
