import { fileUrl } from '../api';
import type { LightboxImage } from './Lightbox';

/** Изображения прикреплённые к сохранённой записи. */
export interface GalleryImage {
  fileId: string;
  originalName: string;
}

interface ImageGalleryProps {
  images: GalleryImage[];
  /** Индекс изображения, которое открыли. */
  onOpen: (index: number) => void;
}

export function toLightboxImages(images: GalleryImage[]): LightboxImage[] {
  return images.map((image) => ({ url: fileUrl(image.fileId), title: image.originalName }));
}

/** Сетка миниатюр. Нажатие открывает изображение в увеличенном виде. */
export function ImageGallery({ images, onOpen }: ImageGalleryProps) {
  if (images.length === 0) return null;
  return (
    <div className="gallery">
      {images.map((image, index) => (
        <button
          type="button"
          key={image.fileId}
          className="gallery__item"
          onClick={() => onOpen(index)}
          aria-label={`Открыть изображение ${index + 1} из ${images.length}: ${image.originalName}`}
          title={image.originalName}
        >
          <img src={fileUrl(image.fileId, 'thumbnail')} alt={image.originalName} loading="lazy" draggable={false} />
        </button>
      ))}
    </div>
  );
}
