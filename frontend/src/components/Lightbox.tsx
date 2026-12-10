import { useEffect, useState, type KeyboardEvent } from 'react';
import { Dialog } from './Dialog';
import { IconChevronLeft, IconChevronRight } from './Icons';

export interface LightboxImage {
  url: string;
  title: string;
}

export interface LightboxState {
  images: LightboxImage[];
  index: number;
}

interface LightboxProps {
  images: LightboxImage[];
  index: number;
  onNavigate: (index: number) => void;
  onClose: () => void;
}

/** Открывает изображение в увеличенном виде: стрелки, клавиатура, счётчик. */
export function Lightbox({ images, index, onNavigate, onClose }: LightboxProps) {
  const [loaded, setLoaded] = useState(false);
  const current = images[index];

  useEffect(() => {
    setLoaded(false);
  }, [index, images]);

  const count = images.length;

  const onKeyDown = (event: KeyboardEvent<HTMLDivElement>) => {
    if (count < 2) return;
    if (event.key === 'ArrowLeft' && index > 0) {
      event.preventDefault();
      onNavigate(index - 1);
    } else if (event.key === 'ArrowRight' && index < count - 1) {
      event.preventDefault();
      onNavigate(index + 1);
    }
  };

  return (
    <Dialog onClose={onClose} width="xl" hideHeader className="lightbox-overlay">
      <div className="lightbox" onKeyDown={onKeyDown}>
        {count > 1 && index > 0 && (
          <button
            type="button"
            className="lightbox__nav lightbox__nav--prev"
            aria-label="Предыдущее изображение"
            onClick={() => onNavigate(index - 1)}
          >
            <IconChevronLeft size={32} />
          </button>
        )}
        <figure className="lightbox__figure">
          {!loaded && <span className="lightbox__loading">Загрузка…</span>}
          <img
            key={current.url}
            src={current.url}
            alt={current.title}
            className={loaded ? 'lightbox__image' : 'lightbox__image lightbox__image--hidden'}
            onLoad={() => setLoaded(true)}
            draggable={false}
          />
          <figcaption className="lightbox__caption">
            <span className="lightbox__title">{current.title}</span>
            {count > 1 && <span className="lightbox__counter">{index + 1} из {count}</span>}
          </figcaption>
        </figure>
        {count > 1 && index < count - 1 && (
          <button
            type="button"
            className="lightbox__nav lightbox__nav--next"
            aria-label="Следующее изображение"
            onClick={() => onNavigate(index + 1)}
          >
            <IconChevronRight size={32} />
          </button>
        )}
        <button type="button" className="button lightbox__close" onClick={onClose} data-autofocus>Закрыть</button>
      </div>
    </Dialog>
  );
}
