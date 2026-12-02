/* =========================================================================
 * NESIA DOWNLOADER V3 — TOAST NOTIFICATIONS & CONFIRMATION MODAL
 * ========================================================================= */

import { icon } from '../icons.js';
import { escapeHtml } from '../utils.js';

export interface ToastAction {
  label: string;
  variant?: 'primary' | 'secondary';
  onClick: () => void;
}

export interface ToastOptions {
  id?: string;
  title: string;
  subtitle?: string;
  tone?: 'default' | 'success' | 'error';
  durationMs?: number;
  actions?: ToastAction[];
}

export class ToastManager {
  private readonly container: HTMLElement;

  constructor(containerId = 'toastContainer') {
    const el = document.getElementById(containerId);
    if (!el) throw new Error(`Missing #${containerId}`);
    this.container = el;
  }

  public show(opts: ToastOptions): void {
    if (opts.id) {
      const existing = this.container.querySelector<HTMLElement>(`[data-toast-id="${CSS.escape(opts.id)}"]`);
      if (existing) existing.remove();
    }

    const card = document.createElement('div');
    card.className = 'toast-card';
    if (opts.id) card.dataset.toastId = opts.id;

    const iconName = opts.tone === 'success' ? 'check-circle' : opts.tone === 'error' ? 'alert' : 'paste';
    const iconCls = opts.tone === 'success' ? 'success' : opts.tone === 'error' ? 'error' : '';

    card.innerHTML = `
      <div class="toast-icon ${iconCls}">${icon(iconName, 16)}</div>
      <div class="toast-body">
        <div class="toast-head">
          <span class="toast-title">${escapeHtml(opts.title)}</span>
          <button type="button" class="link-bar-clear" data-dismiss aria-label="Dismiss" title="Dismiss">
            ${icon('close', 14)}
          </button>
        </div>
        ${opts.subtitle ? `<div class="toast-sub" title="${escapeHtml(opts.subtitle)}">${escapeHtml(opts.subtitle)}</div>` : ''}
        ${opts.actions && opts.actions.length > 0 ? '<div class="toast-actions"></div>' : ''}
      </div>
    `;

    const remove = (): void => {
      if (timerId !== null) window.clearTimeout(timerId);
      card.remove();
    };

    card.querySelector('[data-dismiss]')?.addEventListener('click', remove);

    if (opts.actions && opts.actions.length > 0) {
      const actionsWrap = card.querySelector('.toast-actions')!;
      for (const act of opts.actions) {
        const btn = document.createElement('button');
        btn.type = 'button';
        btn.className = act.variant === 'secondary' ? 'btn-secondary btn-sm' : 'btn-primary btn-sm';
        btn.textContent = act.label;
        btn.addEventListener('click', () => {
          remove();
          act.onClick();
        });
        actionsWrap.appendChild(btn);
      }
    }

    const duration = opts.durationMs ?? 5000;
    let timerId: number | null = null;
    const startTimer = (): void => {
      if (duration <= 0) return;
      if (timerId !== null) window.clearTimeout(timerId);
      timerId = window.setTimeout(remove, duration);
    };
    const pauseTimer = (): void => {
      if (timerId !== null) {
        window.clearTimeout(timerId);
        timerId = null;
      }
    };

    card.addEventListener('mouseenter', pauseTimer);
    card.addEventListener('mouseleave', startTimer);

    this.container.appendChild(card);
    startTimer();
  }
}

export interface ConfirmOptions {
  title: string;
  description: string;
  confirmLabel?: string;
  danger?: boolean;
}

export class ConfirmModal {
  private readonly backdrop: HTMLElement;
  private readonly titleEl: HTMLElement;
  private readonly descEl: HTMLElement;
  private readonly cancelBtn: HTMLButtonElement;
  private readonly okBtn: HTMLButtonElement;
  private resolver: ((confirmed: boolean) => void) | null = null;

  constructor() {
    this.backdrop = document.getElementById('confirmModalBackdrop')!;
    this.titleEl = document.getElementById('confirmModalTitle')!;
    this.descEl = document.getElementById('confirmModalDesc')!;
    this.cancelBtn = document.getElementById('confirmModalCancel') as HTMLButtonElement;
    this.okBtn = document.getElementById('confirmModalOk') as HTMLButtonElement;

    this.cancelBtn.addEventListener('click', () => this.close(false));
    this.okBtn.addEventListener('click', () => this.close(true));
    this.backdrop.addEventListener('click', (e) => {
      if (e.target === this.backdrop) this.close(false);
    });
    window.addEventListener('keydown', (e) => {
      if (e.key === 'Escape' && this.resolver) {
        this.close(false);
      }
    });
  }

  public confirm(opts: ConfirmOptions): Promise<boolean> {
    this.titleEl.textContent = opts.title;
    this.descEl.textContent = opts.description;
    this.okBtn.textContent = opts.confirmLabel ?? 'Confirm';
    this.okBtn.className = opts.danger ? 'btn-primary btn-danger-solid' : 'btn-primary';

    this.backdrop.classList.add('open');
    this.backdrop.setAttribute('aria-hidden', 'false');
    this.okBtn.focus();

    return new Promise<boolean>((resolve) => {
      this.resolver = resolve;
    });
  }

  private close(result: boolean): void {
    this.backdrop.classList.remove('open');
    this.backdrop.setAttribute('aria-hidden', 'true');
    const res = this.resolver;
    this.resolver = null;
    if (res) res(result);
  }
}

export interface SelectOptionItem {
  value: string;
  label: string;
}

export interface SelectModalOptions {
  title: string;
  options: SelectOptionItem[];
  selectedValue: string;
}

export class SelectModal {
  private readonly backdrop: HTMLElement;
  private readonly titleEl: HTMLElement;
  private readonly listEl: HTMLElement;
  private readonly cancelBtn: HTMLButtonElement;
  private resolver: ((value: string | null) => void) | null = null;

  constructor() {
    this.backdrop = document.getElementById('selectModalBackdrop')!;
    this.titleEl = document.getElementById('selectModalTitle')!;
    this.listEl = document.getElementById('selectModalList')!;
    this.cancelBtn = document.getElementById('selectModalCancel') as HTMLButtonElement;

    this.cancelBtn.addEventListener('click', () => this.close(null));
    this.backdrop.addEventListener('click', (e) => {
      if (e.target === this.backdrop) this.close(null);
    });
    window.addEventListener('keydown', (e) => {
      if (e.key === 'Escape' && this.resolver) {
        e.stopPropagation();
        this.close(null);
      }
    });
  }

  public pick(opts: SelectModalOptions): Promise<string | null> {
    this.titleEl.textContent = opts.title;
    this.listEl.innerHTML = opts.options
      .map((opt) => {
        const isSelected = opt.value === opts.selectedValue;
        return `
          <button type="button"
                  class="select-modal-option ${isSelected ? 'selected' : ''}"
                  role="radio"
                  aria-checked="${isSelected ? 'true' : 'false'}"
                  data-select-value="${escapeHtml(opt.value)}">
            <span class="select-modal-radio"><span class="select-modal-radio-dot"></span></span>
            <span>${escapeHtml(opt.label)}</span>
          </button>
        `;
      })
      .join('');

    this.listEl.querySelectorAll<HTMLButtonElement>('[data-select-value]').forEach((btn) => {
      btn.addEventListener('click', () => {
        this.close(btn.dataset.selectValue ?? null);
      });
    });

    this.backdrop.classList.add('open');
    this.backdrop.setAttribute('aria-hidden', 'false');

    return new Promise<string | null>((resolve) => {
      this.resolver = resolve;
    });
  }

  private close(value: string | null): void {
    this.backdrop.classList.remove('open');
    this.backdrop.setAttribute('aria-hidden', 'true');
    const res = this.resolver;
    this.resolver = null;
    if (res) res(value);
  }
}

export interface LightboxSlide {
  url: string;
  isVideo: boolean;
  poster?: string;
}

export interface MediaLightboxOptions {
  slides: LightboxSlide[];
  startIndex?: number;
  onDownload?: (slideIndex: number) => void;
  proxyImage?: (url: string) => Promise<string | null>;
}

export class MediaLightbox {
  private readonly backdrop: HTMLElement;
  private readonly stage: HTMLElement;
  private readonly prevBtn: HTMLButtonElement;
  private readonly nextBtn: HTMLButtonElement;
  private readonly closeBtn: HTMLButtonElement;
  private readonly downloadBtn: HTMLButtonElement;
  private readonly counterEl: HTMLElement;

  private slides: LightboxSlide[] = [];
  private currentIndex = 0;
  private isOpen = false;
  private renderToken = 0;
  private onDownloadCb: ((slideIndex: number) => void) | null = null;
  private proxyImageCb: ((url: string) => Promise<string | null>) | null = null;

  // In-memory decoded image preload cache (capped at 60 entries)
  private readonly preloadCache = new Map<string, HTMLImageElement>();

  // Zoom & Pan state (works for both photo and video)
  private activeMedia: HTMLElement | null = null;
  private scale = 1;
  private panX = 0;
  private panY = 0;
  private isDragging = false;
  private dragMoved = false;
  private dragStartX = 0;
  private dragStartY = 0;
  private panStartX = 0;
  private panStartY = 0;

  constructor() {
    this.backdrop = document.getElementById('mediaLightboxBackdrop')!;
    this.stage = document.getElementById('lightboxStage')!;
    this.prevBtn = document.getElementById('lightboxPrev') as HTMLButtonElement;
    this.nextBtn = document.getElementById('lightboxNext') as HTMLButtonElement;
    this.closeBtn = document.getElementById('lightboxClose') as HTMLButtonElement;
    this.downloadBtn = document.getElementById('lightboxDownload') as HTMLButtonElement;
    this.counterEl = document.getElementById('lightboxCounter')!;

    this.closeBtn.addEventListener('click', () => this.close());
    this.prevBtn.addEventListener('click', (e) => {
      e.stopPropagation();
      this.step(-1);
    });
    this.nextBtn.addEventListener('click', (e) => {
      e.stopPropagation();
      this.step(1);
    });
    this.downloadBtn.addEventListener('click', (e) => {
      e.stopPropagation();
      if (this.onDownloadCb) this.onDownloadCb(this.currentIndex);
    });
    this.backdrop.addEventListener('click', (e) => {
      if (this.dragMoved) {
        this.dragMoved = false;
        return;
      }
      if (e.target === this.backdrop) this.close();
    });

    // Smooth cursor-centered mouse-wheel zoom (1x - 4x) for both images & videos
    this.backdrop.addEventListener(
      'wheel',
      (e: WheelEvent) => {
        if (!this.isOpen || !this.activeMedia) return;
        e.preventDefault();

        const rect = this.activeMedia.getBoundingClientRect();
        const factor = e.deltaY < 0 ? 1.16 : 1 / 1.16;
        const nextScale = Math.max(1, Math.min(4, this.scale * factor));

        if (nextScale <= 1.01) {
          this.resetZoom();
          return;
        }

        const cx = rect.left + rect.width / 2;
        const cy = rect.top + rect.height / 2;
        const ratio = nextScale / this.scale;
        this.panX = this.panX - (e.clientX - cx) * (ratio - 1);
        this.panY = this.panY - (e.clientY - cy) * (ratio - 1);
        this.scale = nextScale;
        this.applyZoomTransform();
      },
      { passive: false }
    );

    // Drag-to-pan while zoomed
    window.addEventListener('mousemove', (e: MouseEvent) => {
      if (!this.isDragging || !this.activeMedia) return;
      const dx = e.clientX - this.dragStartX;
      const dy = e.clientY - this.dragStartY;
      if (Math.abs(dx) > 3 || Math.abs(dy) > 3) {
        this.dragMoved = true;
      }
      this.panX = this.panStartX + dx;
      this.panY = this.panStartY + dy;
      this.applyZoomTransform();
    });

    window.addEventListener('mouseup', () => {
      if (!this.isDragging) return;
      this.isDragging = false;
      this.activeMedia?.classList.remove('is-dragging');
    });

    window.addEventListener('keydown', (e) => {
      if (!this.isOpen) return;
      if (e.key === 'Escape') {
        e.stopPropagation();
        this.close();
      } else if (e.key === 'ArrowLeft') {
        e.preventDefault();
        this.step(-1);
      } else if (e.key === 'ArrowRight') {
        e.preventDefault();
        this.step(1);
      }
    });
  }

  public open(opts: MediaLightboxOptions): void {
    const validSlides = (opts.slides || []).filter((s) => Boolean(s && s.url));
    if (validSlides.length === 0) return;

    this.slides = validSlides;
    this.currentIndex = Math.max(0, Math.min(opts.startIndex ?? 0, validSlides.length - 1));
    this.onDownloadCb = opts.onDownload ?? null;
    this.proxyImageCb = opts.proxyImage ?? null;
    this.downloadBtn.style.display = this.onDownloadCb ? '' : 'none';

    this.isOpen = true;
    this.resetZoom();
    this.renderSlide();
    this.preloadSlides(this.currentIndex);
    this.backdrop.classList.add('open');
    this.backdrop.setAttribute('aria-hidden', 'false');
  }

  public close(): void {
    if (!this.isOpen) return;
    this.isOpen = false;
    this.renderToken++;
    this.backdrop.classList.remove('open');
    this.backdrop.setAttribute('aria-hidden', 'true');
    const vid = this.stage.querySelector('video');
    if (vid) vid.pause();
    this.stage.innerHTML = '';
    this.activeMedia = null;
    this.resetZoom();
    this.slides = [];
    this.onDownloadCb = null;
  }

  private step(delta: number): void {
    if (this.slides.length <= 1) return;
    const nextIdx = this.currentIndex + delta;
    if (nextIdx < 0 || nextIdx >= this.slides.length) return;
    this.currentIndex = nextIdx;
    this.resetZoom();
    this.renderSlide();
    this.preloadSlides(this.currentIndex);
  }

  private resetZoom(): void {
    this.scale = 1;
    this.panX = 0;
    this.panY = 0;
    this.isDragging = false;
    this.dragMoved = false;
    this.applyZoomTransform();
  }

  private applyZoomTransform(): void {
    if (!this.activeMedia) return;
    if (this.scale <= 1.01) {
      this.activeMedia.style.transform = '';
      this.activeMedia.classList.remove('is-zoomed', 'is-dragging');
    } else {
      this.activeMedia.style.transform = `translate3d(${this.panX}px, ${this.panY}px, 0) scale(${this.scale})`;
      this.activeMedia.classList.add('is-zoomed');
    }
  }

  private getOrCreatePreloadImage(url: string, forceFresh = false): HTMLImageElement {
    if (!forceFresh) {
      const existing = this.preloadCache.get(url);
      if (existing && existing.dataset.loadState !== 'error') {
        return existing;
      }
      if (existing) {
        this.preloadCache.delete(url);
      }
    }

    if (this.preloadCache.size >= 60) {
      const oldestKey = this.preloadCache.keys().next().value;
      if (oldestKey) this.preloadCache.delete(oldestKey);
    }

    const img = new Image();
    img.referrerPolicy = 'no-referrer';
    img.decoding = 'async';
    img.alt = '';
    img.dataset.loadState = 'loading';

    img.addEventListener('error', () => {
      if (img.dataset.proxyTried === '1' || !this.proxyImageCb || url.startsWith('data:')) {
        img.dataset.loadState = 'error';
        img.dispatchEvent(new Event('lightbox-failed'));
        return;
      }
      img.dataset.proxyTried = '1';
      void this.proxyImageCb(url)
        .then((dataUrl) => {
          if (dataUrl && dataUrl.startsWith('data:')) {
            img.src = dataUrl;
          } else {
            img.dataset.loadState = 'error';
            img.dispatchEvent(new Event('lightbox-failed'));
          }
        })
        .catch(() => {
          img.dataset.loadState = 'error';
          img.dispatchEvent(new Event('lightbox-failed'));
        });
    });

    img.addEventListener('load', () => {
      img.dataset.loadState = 'loaded';
      void img.decode().catch(() => {});
    });

    img.src = url;
    this.preloadCache.set(url, img);
    return img;
  }

  private preloadSlides(centerIndex: number): void {
    if (this.slides.length <= 1) return;
    // Windowed preload (+1, +2, +3, -1) so we don't congest the CDN/proxy with 15 simultaneous requests
    const candidates = [centerIndex + 1, centerIndex + 2, centerIndex - 1, centerIndex + 3];
    for (const idx of candidates) {
      if (idx < 0 || idx >= this.slides.length) continue;
      const slide = this.slides[idx];
      if (slide && !slide.isVideo && slide.url) {
        this.getOrCreatePreloadImage(slide.url);
      }
    }
  }

  private bindInteractiveMedia(el: HTMLElement): void {
    el.onmousedown = (e: MouseEvent) => {
      if (e.button !== 0 || this.scale <= 1.01) return;
      // Leave the bottom 48px of native <video> controls clickable for play/seek/volume
      if (el.tagName === 'VIDEO') {
        const rect = el.getBoundingClientRect();
        if (e.clientY >= rect.bottom - 48) return;
      }
      e.preventDefault();
      e.stopPropagation();
      this.isDragging = true;
      this.dragMoved = false;
      this.dragStartX = e.clientX;
      this.dragStartY = e.clientY;
      this.panStartX = this.panX;
      this.panStartY = this.panY;
      el.classList.add('is-dragging');
    };
    el.onclick = (e: MouseEvent) => {
      e.stopPropagation();
    };
    el.ondblclick = (e: MouseEvent) => {
      e.stopPropagation();
      if (this.scale > 1.05) {
        this.resetZoom();
      } else {
        const rect = el.getBoundingClientRect();
        const cx = rect.left + rect.width / 2;
        const cy = rect.top + rect.height / 2;
        const targetScale = 2.4;
        this.panX = -(e.clientX - cx) * (targetScale - 1);
        this.panY = -(e.clientY - cy) * (targetScale - 1);
        this.scale = targetScale;
        this.applyZoomTransform();
      }
    };
  }

  private renderSlide(): void {
    const slide = this.slides[this.currentIndex];
    if (!slide) return;
    const token = ++this.renderToken;

    const existingVid = this.stage.querySelector('video');
    if (existingVid) existingVid.pause();
    this.stage.innerHTML = '';
    this.activeMedia = null;

    const isMulti = this.slides.length > 1;
    this.prevBtn.style.display = isMulti ? '' : 'none';
    this.nextBtn.style.display = isMulti ? '' : 'none';
    this.prevBtn.disabled = this.currentIndex <= 0;
    this.nextBtn.disabled = this.currentIndex >= this.slides.length - 1;

    this.counterEl.style.display = isMulti ? '' : 'none';
    if (isMulti) {
      this.counterEl.textContent = `${this.currentIndex + 1} / ${this.slides.length}`;
    }

    if (slide.isVideo) {
      const video = document.createElement('video');
      video.src = slide.url;
      if (slide.poster) video.poster = slide.poster;
      video.controls = true;
      video.autoplay = true;
      video.playsInline = true;
      video.preload = 'auto';
      this.bindInteractiveMedia(video);
      video.addEventListener('error', () => {
        if (token !== this.renderToken || !this.isOpen || !slide.poster) return;
        const fallbackImg = this.getOrCreatePreloadImage(slide.poster);
        this.bindInteractiveMedia(fallbackImg);
        this.stage.innerHTML = '';
        this.activeMedia = fallbackImg;
        this.stage.appendChild(fallbackImg);
      });
      this.activeMedia = video;
      this.stage.appendChild(video);
      return;
    }

    const img = this.getOrCreatePreloadImage(slide.url);
    img.style.transform = '';
    img.classList.remove('is-zoomed', 'is-dragging');
    this.bindInteractiveMedia(img);

    if (img.complete && img.naturalWidth > 0) {
      // Instant 0ms mount from decoded preload cache
      this.activeMedia = img;
      this.stage.appendChild(img);
      return;
    }

    // Show subtle spinner until image finishes loading
    const spinner = document.createElement('div');
    spinner.className = 'lightbox-spinner';
    this.stage.appendChild(spinner);

    const mountWhenReady = (): void => {
      if (token !== this.renderToken || !this.isOpen) return;
      this.stage.innerHTML = '';
      this.activeMedia = img;
      this.stage.appendChild(img);
    };

    const handleFailed = (): void => {
      if (token !== this.renderToken || !this.isOpen) return;
      this.stage.innerHTML = `
        <div style="display:flex; flex-direction:column; align-items:center; gap:10px; color:rgba(255,255,255,0.75); font-size:13px;">
          <span>Unable to load slide</span>
          <button id="btnLightboxRetrySlide" type="button" class="offline-pill-btn" style="height:32px; padding:0 18px; font-size:12px;">Retry</button>
        </div>
      `;
      this.stage.querySelector('#btnLightboxRetrySlide')?.addEventListener('click', (e) => {
        e.stopPropagation();
        this.preloadCache.delete(slide.url);
        this.renderSlide();
      });
    };

    img.addEventListener('load', mountWhenReady, { once: true });
    img.addEventListener('lightbox-failed', handleFailed, { once: true });
  }
}
