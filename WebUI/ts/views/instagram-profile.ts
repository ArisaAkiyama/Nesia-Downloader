/* =========================================================================
 * NESIA DOWNLOADER V3 — INSTAGRAM PROFILE WORKSPACE
 * ========================================================================= */

import type { NesiaApp } from '../app.js';
import { icon } from '../icons.js';
import {
  DownloadEnqueuePayload,
  InstagramProfileMetadata,
  ProfileMediaCategory,
  ProfileMediaItem
} from '../types.js';
import { escapeHtml, formatCompactNumber, sanitizeMediaUrl } from '../utils.js';

export interface InstagramProfileUiState {
  activeCategory: ProfileMediaCategory | null;
  activeHighlightAlbum: string | null;
  isLoggingIn: boolean;
  isLoadingMore: boolean;
  isBulkLoadingAll: boolean;
  isLoadingHighlights: boolean;
}

let activeIgObserver: IntersectionObserver | null = null;

export function disconnectInstagramObserver(): void {
  if (activeIgObserver) {
    activeIgObserver.disconnect();
    activeIgObserver = null;
  }
}

export function renderInstagramProfileView(
  app: NesiaApp,
  host: HTMLElement,
  profile: InstagramProfileMetadata,
  ui: InstagramProfileUiState
): void {
  disconnectInstagramObserver();

  const countFoto = profile.items.filter((i) => i.category === 'Foto').length;
  const countReels = profile.items.filter((i) => i.category === 'Reels').length;
  const countStory = profile.items.filter((i) => i.category === 'Story').length;
  const countHighlight = profile.items.filter((i) => i.category === 'Highlight').length;
  const feedLoadedCount = countFoto + countReels;
  const isFeedTab = ui.activeCategory === null || ui.activeCategory === 'Foto' || ui.activeCategory === 'Reels';
  const showGuestLimitHint =
    isFeedTab &&
    !profile.hasMore &&
    !profile.hasStoriesOrHighlightsAccess &&
    profile.postsCount > feedLoadedCount &&
    feedLoadedCount > 0;

  const highlightAlbumsMap = new Map<string, number>();
  for (const item of profile.items) {
    if (item.category === 'Highlight' && item.albumTitle) {
      highlightAlbumsMap.set(item.albumTitle, (highlightAlbumsMap.get(item.albumTitle) ?? 0) + 1);
    }
  }
  const highlightAlbums = Array.from(highlightAlbumsMap.entries()).map(([title, count]) => ({ title, count }));

  const filtered = profile.items.filter((item) => {
    if (ui.activeCategory && item.category !== ui.activeCategory) return false;
    if (ui.activeCategory === 'Highlight' && ui.activeHighlightAlbum && item.albumTitle !== ui.activeHighlightAlbum) {
      return false;
    }
    return true;
  });

  const selectedInView = filtered.filter((i) => i.isSelected);
  const totalSelected = profile.items.filter((i) => i.isSelected);

  const wrapper = document.createElement('div');
  wrapper.style.display = 'flex';
  wrapper.style.flexDirection = 'column';
  wrapper.style.gap = '14px';

  const handle = profile.username.startsWith('@') ? profile.username : `@${profile.username}`;
  const avatarUrl = sanitizeMediaUrl(profile.profilePicUrl);

  wrapper.innerHTML = `
    <!-- Flat Editorial Profile Header -->
    <section class="profile-banner">
      <div class="profile-banner-left">
        <div class="profile-avatar">
          ${icon('user', 24)}
          ${avatarUrl ? `<img src="${escapeHtml(avatarUrl)}" alt="${escapeHtml(handle)}" referrerpolicy="no-referrer" />` : ''}
        </div>
        <div class="profile-info">
          <div class="profile-handle-row">
            <span class="profile-handle">${escapeHtml(handle)}</span>
            ${profile.isPrivate ? `<span class="status-pill amber">${icon('lock', 11)}Private</span>` : ''}
          </div>
          ${profile.fullName && profile.fullName.toLowerCase() !== profile.username.replace(/^@/, '').toLowerCase()
            ? `<span class="profile-fullname">${escapeHtml(profile.fullName)}</span>` : ''}
          <div class="profile-stats tabular-nums">
            <span><strong>${formatCompactNumber(Math.max(profile.postsCount, feedLoadedCount))}</strong> posts</span>
            ${profile.followersCount > 0 ? `<span>·</span><span><strong>${formatCompactNumber(profile.followersCount)}</strong> followers</span>` : ''}
          </div>
          ${profile.biography ? `<p class="profile-bio">${escapeHtml(profile.biography)}</p>` : ''}
        </div>
      </div>

      ${!profile.hasStoriesOrHighlightsAccess ? `
        <button id="btnIgProfileAuth" class="btn-ghost btn-sm" type="button" ${ui.isLoggingIn ? 'disabled' : ''}>
          ${icon('key', 14)}
          <span>${app.auth.instagramLoggedIn ? 'Verify Account' : 'Connect Account'}</span>
        </button>
      ` : ''}
    </section>

    <!-- Yomic Underline Sub-Nav Tabs -->
    <section class="subnav-bar">
      <div class="subnav-tabs">
        <button type="button" class="subnav-tab ${ui.activeCategory === null ? 'active' : ''}" data-ig-cat="">
          <span>All</span><span class="subnav-count tabular-nums">${profile.items.length}</span>
        </button>
        <button type="button" class="subnav-tab ${ui.activeCategory === 'Foto' ? 'active' : ''}" data-ig-cat="Foto">
          <span>Photos</span><span class="subnav-count tabular-nums">${countFoto}</span>
        </button>
        <button type="button" class="subnav-tab ${ui.activeCategory === 'Reels' ? 'active' : ''}" data-ig-cat="Reels">
          <span>Reels</span><span class="subnav-count tabular-nums">${countReels}</span>
        </button>
        <button type="button" class="subnav-tab ${ui.activeCategory === 'Story' ? 'active' : ''}" data-ig-cat="Story">
          <span>Stories</span><span class="subnav-count tabular-nums">${countStory}</span>
        </button>
        <button type="button" class="subnav-tab ${ui.activeCategory === 'Highlight' ? 'active' : ''}" data-ig-cat="Highlight">
          <span>Highlights</span><span class="subnav-count tabular-nums">${ui.isLoadingHighlights ? '…' : countHighlight > 0 ? countHighlight : (profile.pendingHighlightIds && profile.pendingHighlightIds.length > 0 ? `${profile.pendingHighlightIds.length} albums` : 0)}</span>
        </button>
      </div>

      <div class="subnav-actions">
        <button id="btnIgSelectAll" class="btn-ghost btn-sm" type="button">
          ${ui.activeHighlightAlbum ? 'Select Album' : ui.activeCategory ? 'Select Category' : 'Select All'}
        </button>
        <button id="btnIgClearSel" class="btn-ghost btn-sm" type="button" style="${selectedInView.length > 0 ? '' : 'display:none;'}">Clear</button>
      </div>
    </section>

    <!-- Highlight Album Strip -->
    ${ui.activeCategory === 'Highlight' && highlightAlbums.length > 0 ? `
      <div class="album-strip">
        <span class="album-strip-label">Albums:</span>
        <button type="button" class="filter-pill ${ui.activeHighlightAlbum === null ? 'active' : ''}" data-ig-album="">
          <span>All Albums</span><span class="pill-count tabular-nums">${countHighlight}</span>
        </button>
        ${highlightAlbums.map((alb) => `
          <button type="button" class="filter-pill ${ui.activeHighlightAlbum === alb.title ? 'active' : ''}" data-ig-album="${escapeHtml(alb.title)}">
            <span>${escapeHtml(alb.title)}</span><span class="pill-count tabular-nums">${alb.count}</span>
          </button>
        `).join('')}
      </div>
    ` : ''}

    <!-- Grid or Session Gate / Empty -->
    ${filtered.length === 0 ? renderInstagramEmptyOrGate(app, profile, ui) : `
      <div class="media-grid ${totalSelected.length > 0 ? 'has-selection' : ''}">
        ${filtered.map((item) => renderInstagramTileHtml(item)).join('')}
      </div>
    `}

    <!-- Infinite Scroll Sentinel & Load Controls -->
    ${isFeedTab && (profile.hasMore || ui.isBulkLoadingAll) ? `
      <div id="igScrollSentinel" class="load-more-footer">
        ${ui.isBulkLoadingAll ? `
          <button id="btnIgStopLoadAll" class="btn-danger btn-sm" type="button">
            ${icon('spinner', 14)}
            <span>Stop Loading (${feedLoadedCount}${profile.postsCount > 0 ? ` / ${profile.postsCount}` : ''})</span>
          </button>
        ` : ui.isLoadingMore ? `
          <span class="batch-action-summary tabular-nums" style="display:inline-flex; align-items:center; gap:8px; color:var(--ink-muted); font-size:12.5px;">
            ${icon('spinner', 14)}
            <span>Loading more posts...</span>
          </span>
        ` : `
          <button id="btnIgLoadMore" class="btn-ghost btn-sm" type="button">
            <span>Load More (${feedLoadedCount}${profile.postsCount > 0 ? ` / ${profile.postsCount}` : ''})</span>
          </button>
          <button id="btnIgLoadAll" class="btn-ghost btn-sm" type="button">
            <span>Load All</span>
          </button>
        `}
      </div>
    ` : ''}

    <!-- Guest Mode 12-Post Limit Hint -->
    ${showGuestLimitHint ? `
      <div class="load-more-footer">
        <span class="batch-action-summary tabular-nums" style="color:var(--ink-muted); font-size:12.5px;">
          Showing ${feedLoadedCount} of ${profile.postsCount} posts — Sign in to load all posts
        </span>
        <button id="btnIgFooterAuth" class="btn-secondary btn-sm" type="button" ${ui.isLoggingIn ? 'disabled' : ''}>
          ${icon(ui.isLoggingIn ? 'spinner' : 'key', 13)}
          <span>${ui.isLoggingIn ? 'Opening...' : 'Connect Account'}</span>
        </button>
      </div>
    ` : ''}

    <!-- Sticky Batch Action Bar -->
    <div id="igBatchBar" class="batch-action-bar" style="${totalSelected.length > 0 ? '' : 'display:none;'}">
      <span id="igBatchSummary" class="batch-action-summary tabular-nums">
        <strong>${totalSelected.length}</strong> ${totalSelected.length === 1 ? 'item' : 'items'} selected across profile
      </span>
      <div class="profile-selection-actions">
        <button id="btnIgDeselectEvery" class="btn-ghost btn-sm" type="button">Deselect All</button>
        <button id="btnIgBatchDownload" class="btn-primary" type="button">
          ${icon('download', 15)}
          <span id="igBatchBtnLabel">Download ${totalSelected.length} ${totalSelected.length === 1 ? 'Item' : 'Items'}</span>
        </button>
      </div>
    </div>
  `;

  host.appendChild(wrapper);

  // Resilient image loading with 1-time backend proxy fallback
  wrapper.querySelectorAll<HTMLImageElement>('img').forEach((img) => {
    const origSrc = img.getAttribute('src') || '';
    img.addEventListener('error', () => {
      if (img.dataset.proxyTried === '1' || !origSrc || origSrc.startsWith('data:')) {
        img.style.display = 'none';
        return;
      }
      img.dataset.proxyTried = '1';
      void app.bridge
        .invoke<{ dataUrl?: string }>('media:proxy-image', { url: origSrc })
        .then((res) => {
          if (res && res.dataUrl) {
            img.src = res.dataUrl;
            img.style.display = '';
          } else {
            img.style.display = 'none';
          }
        })
        .catch(() => {
          img.style.display = 'none';
        });
    });
  });

  // Category filter buttons (on-demand Highlights fetch only when Highlights tab is explicitly clicked)
  wrapper.querySelectorAll<HTMLButtonElement>('[data-ig-cat]').forEach((btn) => {
    btn.addEventListener('click', () => {
      const cat = btn.dataset.igCat || '';
      ui.activeCategory = cat ? (cat as ProfileMediaCategory) : null;
      ui.activeHighlightAlbum = null;
      if (ui.activeCategory === 'Highlight' && profile.pendingHighlightIds && profile.pendingHighlightIds.length > 0) {
        void app.loadInstagramHighlights();
      } else {
        app.renderCurrentView();
      }
    });
  });

  // Highlight album filter
  wrapper.querySelectorAll<HTMLButtonElement>('[data-ig-album]').forEach((btn) => {
    btn.addEventListener('click', () => {
      ui.activeHighlightAlbum = btn.dataset.igAlbum || null;
      app.renderCurrentView();
    });
  });

  // In-place selection sync (zero DOM teardown, zero thumbnail flash)
  const syncSelectionDom = (): void => {
    const selVisible = filtered.filter((i) => i.isSelected).length;
    const selAll = profile.items.filter((i) => i.isSelected);
    const grid = wrapper.querySelector('.media-grid');
    grid?.classList.toggle('has-selection', selAll.length > 0);

    wrapper.querySelectorAll<HTMLElement>('[data-ig-item-id]').forEach((tile) => {
      const id = tile.dataset.igItemId;
      const item = profile.items.find((i) => i.id === id);
      tile.classList.toggle('selected', Boolean(item?.isSelected));
    });

    const clearBtn = wrapper.querySelector<HTMLElement>('#btnIgClearSel');
    if (clearBtn) clearBtn.style.display = selVisible > 0 ? '' : 'none';

    const batchBar = wrapper.querySelector<HTMLElement>('#igBatchBar');
    if (batchBar) batchBar.style.display = selAll.length > 0 ? '' : 'none';

    const summary = wrapper.querySelector<HTMLElement>('#igBatchSummary');
    if (summary) {
      summary.innerHTML = `<strong>${selAll.length}</strong> ${selAll.length === 1 ? 'item' : 'items'} selected across profile`;
    }
    const btnLabel = wrapper.querySelector<HTMLElement>('#igBatchBtnLabel');
    if (btnLabel) {
      btnLabel.textContent = `Download ${selAll.length} ${selAll.length === 1 ? 'Item' : 'Items'}`;
    }
  };

  // Select / Clear visible
  wrapper.querySelector('#btnIgSelectAll')?.addEventListener('click', () => {
    filtered.forEach((i) => (i.isSelected = true));
    syncSelectionDom();
  });
  wrapper.querySelector('#btnIgClearSel')?.addEventListener('click', () => {
    filtered.forEach((i) => (i.isSelected = false));
    syncSelectionDom();
  });
  wrapper.querySelector('#btnIgDeselectEvery')?.addEventListener('click', () => {
    profile.items.forEach((i) => (i.isSelected = false));
    syncSelectionDom();
  });

  const proxyLightboxImage = async (url: string): Promise<string | null> => {
    try {
      const res = await app.bridge.invoke<{ dataUrl?: string }>('media:proxy-image', { url });
      return res?.dataUrl || null;
    } catch {
      return null;
    }
  };

  // Checkbox click toggles selection in-place; clicking photo opens fullscreen lightbox
  wrapper.querySelectorAll<HTMLElement>('[data-ig-item-id]').forEach((tile) => {
    const id = tile.dataset.igItemId;
    const item = profile.items.find((i) => i.id === id);
    if (!item) return;

    tile.querySelector<HTMLElement>('.media-tile-check')?.addEventListener('click', (e) => {
      e.stopPropagation();
      item.isSelected = !item.isSelected;
      syncSelectionDom();
    });

    tile.addEventListener('click', () => {
      // If selection mode is already active (>= 1 selected), clicking any tile toggles selection instead of opening lightbox
      if (profile.items.some((i) => i.isSelected)) {
        item.isSelected = !item.isSelected;
        syncSelectionDom();
        return;
      }

      const rawUrls = (item.carouselUrls && item.carouselUrls.length > 0)
        ? item.carouselUrls
        : [item.mediaUrl || item.thumbnailUrl].filter(Boolean);
      const posterUrl = sanitizeMediaUrl(item.thumbnailUrl);
      const looksLikeImage = (u: string): boolean => /\.(jpe?g|png|webp|gif)(\?|$)/i.test(u) || /\/t51\./i.test(u);
      const slides = rawUrls
        .map((u) => sanitizeMediaUrl(u))
        .filter(Boolean)
        .map((url) => ({
          url,
          poster: posterUrl || undefined,
          isVideo: !looksLikeImage(url) && (/\.(mp4|webm|m3u8)(\?|$)/i.test(url) || (item.isVideo && !item.isCarousel))
        }));
      if (slides.length === 0) return;

      app.lightbox.open({
        slides,
        startIndex: 0,
        proxyImage: proxyLightboxImage,
        onDownload: (activeSlideIdx) => {
          if (slides.length > 1 && slides[activeSlideIdx]) {
            const active = slides[activeSlideIdx];
            void enqueueSingleInstagramSlide(app, profile, item, active.url, active.isVideo, activeSlideIdx + 1);
          } else {
            void enqueueInstagramItems(app, profile, [item]);
          }
        }
      });
    });
  });
  wrapper.querySelectorAll<HTMLButtonElement>('[data-ig-quick-dl]').forEach((btn) => {
    btn.addEventListener('click', (e) => {
      e.stopPropagation();
      const id = btn.dataset.igQuickDl;
      const item = profile.items.find((i) => i.id === id);
      if (item) {
        void enqueueInstagramItems(app, profile, [item]);
      }
    });
  });

  // Batch download
  wrapper.querySelector('#btnIgBatchDownload')?.addEventListener('click', () => {
    const selected = profile.items.filter((i) => i.isSelected);
    if (selected.length > 0) {
      void enqueueInstagramItems(app, profile, selected);
    }
  });

  // Auth buttons (banner + gate)
  const triggerAuth = async (): Promise<void> => {
    ui.isLoggingIn = true;
    app.renderCurrentView();
    try {
      const res = await app.loginInstagram();
      if (res.success) {
        await app.reloadInstagramProfileWithSession(res.sessionId);
      }
    } finally {
      ui.isLoggingIn = false;
      app.renderCurrentView();
    }
  };

  wrapper.querySelector('#btnIgProfileAuth')?.addEventListener('click', () => void triggerAuth());
  wrapper.querySelector('#btnIgGateAuth')?.addEventListener('click', () => void triggerAuth());
  wrapper.querySelector('#btnIgFooterAuth')?.addEventListener('click', () => void triggerAuth());
  wrapper.querySelector('#btnIgGateReload')?.addEventListener('click', () => {
    void app.reloadInstagramProfileWithSession('');
  });

  // Infinite scroll & manual Load More / Load All
  wrapper.querySelector('#btnIgLoadMore')?.addEventListener('click', () => {
    void app.loadMoreInstagramProfileItems();
  });
  wrapper.querySelector('#btnIgLoadAll')?.addEventListener('click', () => {
    void app.startInstagramLoadAll();
  });
  wrapper.querySelector('#btnIgStopLoadAll')?.addEventListener('click', () => {
    app.stopInstagramLoadAll();
  });

  const sentinel = wrapper.querySelector('#igScrollSentinel');
  const canAutoObserve =
    (ui.activeCategory === null || ui.activeCategory === 'Foto') &&
    filtered.length >= 6;
  if (sentinel && canAutoObserve && profile.hasMore && !ui.isLoadingMore && !ui.isBulkLoadingAll) {
    const scroller = document.getElementById('viewContainer');
    activeIgObserver = new IntersectionObserver(
      (entries) => {
        if (entries.some((entry) => entry.isIntersecting)) {
          disconnectInstagramObserver();
          void app.loadMoreInstagramProfileItems();
        }
      },
      {
        root: scroller,
        rootMargin: '320px'
      }
    );
    activeIgObserver.observe(sentinel);
  }
}

function renderInstagramTileHtml(item: ProfileMediaItem): string {
  const thumb = sanitizeMediaUrl(item.thumbnailUrl);
  const badge = item.isCarousel
    ? `${item.carouselCount > 0 ? item.carouselCount : ''} Slides`.trim()
    : item.category === 'Reels'
      ? 'Reel'
      : item.category === 'Story'
        ? 'Story'
        : item.category === 'Highlight'
          ? item.albumTitle || 'Highlight'
          : 'Photo';

  const label = item.albumTitle || item.title || item.shortcode || badge;
  const carouselIconSvg = `<svg width="20" height="20" viewBox="0 0 24 24" fill="none" aria-hidden="true"><rect x="3" y="3" width="13.5" height="13.5" rx="3.2" fill="currentColor"/><path d="M19.5 8.5V16.8C19.5 18.2912 18.2912 19.5 16.8 19.5H8.5" stroke="currentColor" stroke-width="2" stroke-linecap="round"/></svg>`;
  const indicatorHtml = item.isCarousel
    ? `<span class="media-tile-indicator" title="${escapeHtml(badge)}">${carouselIconSvg}</span>`
    : badge !== 'Photo'
      ? `<span class="media-tile-badge" title="${escapeHtml(badge)}">${escapeHtml(badge)}</span>`
      : '';

  return `
    <div class="media-tile ${item.isSelected ? 'selected' : ''}" data-ig-item-id="${escapeHtml(item.id)}" title="${escapeHtml(label)} (${item.isVideo ? 'MP4' : 'JPG'})">
      <div class="media-tile-thumb">
        <span style="color:var(--ink-muted);">${icon(item.isVideo ? 'video' : 'photo', 24)}</span>
        ${thumb ? `<img src="${escapeHtml(thumb)}" alt="" loading="lazy" referrerpolicy="no-referrer" />` : ''}
        <div class="media-tile-check">${icon('check', 12)}</div>
        ${indicatorHtml}
        <button type="button" class="media-tile-quickdl" data-ig-quick-dl="${escapeHtml(item.id)}" title="Download this item">
          ${icon('download', 14)}
        </button>
      </div>
    </div>
  `;
}

function renderInstagramEmptyOrGate(
  app: NesiaApp,
  profile: InstagramProfileMetadata,
  ui: InstagramProfileUiState
): string {
  if (ui.activeCategory === 'Highlight' && ui.isLoadingHighlights) {
    return `
      <div class="empty-state-box">
        <div class="empty-state-icon">${icon('spinner', 32)}</div>
        <div class="empty-state-title">Loading highlights...</div>
        <div class="empty-state-desc">Fetching ${profile.pendingHighlightIds?.length ?? 0} highlight albums safely.</div>
      </div>
    `;
  }

  if ((ui.activeCategory === 'Story' || ui.activeCategory === 'Highlight') && !profile.hasStoriesOrHighlightsAccess) {
    const tabName = ui.activeCategory === 'Story' ? 'Stories' : 'Highlights';
    const loggedIn = app.auth.instagramLoggedIn;
    return `
      <div class="session-gate-card">
        <div class="empty-state-icon">${icon('key', 22)}</div>
        <div class="empty-state-title">
          ${loggedIn ? `Session Verification Needed for ${tabName}` : `Connect Instagram to Unlock ${tabName}`}
        </div>
        <p class="empty-state-desc">
          ${loggedIn
            ? 'Meta requires re-verification or a fresh login for this session. Open the mini-browser below to verify or switch accounts.'
            : 'Instagram restricts Stories and Highlights to signed-in accounts. Connect once via the built-in mini-browser (a secondary account is recommended).'}
        </p>
        <div class="empty-state-actions">
          <button id="btnIgGateAuth" class="btn-primary" type="button" ${ui.isLoggingIn ? 'disabled' : ''}>
            ${icon(ui.isLoggingIn ? 'spinner' : 'login', 15)}
            <span>${ui.isLoggingIn ? 'Opening Browser...' : loggedIn ? 'Open Mini-Browser' : 'Connect Instagram Account'}</span>
          </button>
          ${loggedIn ? `<button id="btnIgGateReload" class="btn-secondary" type="button">${icon('refresh', 14)}<span>Reload</span></button>` : ''}
        </div>
      </div>
    `;
  }

  return `
    <div class="empty-state-box">
      <div class="empty-state-icon">${icon('photo', 22)}</div>
      <div class="empty-state-title">
        ${ui.activeCategory === 'Story' ? 'No Active Stories Found' : 'No Media in This Category'}
      </div>
      <div class="empty-state-desc">
        ${ui.activeCategory === 'Story'
          ? 'This account has not posted any active Stories in the last 24 hours.'
          : 'Try selecting another category or album tab above.'}
      </div>
    </div>
  `;
}

async function enqueueSingleInstagramSlide(
  app: NesiaApp,
  profile: InstagramProfileMetadata,
  item: ProfileMediaItem,
  slideUrl: string,
  isVideo: boolean,
  slideNumber: number
): Promise<void> {
  const ext = isVideo ? 'mp4' : 'jpg';
  const rawShortcode = item.shortcode && !/^\d{12,}$/.test(item.shortcode) ? item.shortcode : '';
  const suffix = rawShortcode ? `${rawShortcode} - Slide ${slideNumber}` : `Slide ${slideNumber}`;
  const subCat =
    item.category === 'Highlight' && item.albumTitle
      ? `Highlight\\${item.albumTitle}`
      : item.category === 'Highlight'
        ? 'Highlight'
        : item.category === 'Story'
          ? 'Story'
          : item.category === 'Reels'
            ? 'Reels'
            : 'Photos';
  const payload: DownloadEnqueuePayload = {
    url: slideUrl,
    platform: 'Instagram',
    title: `${profile.username} - ${suffix}`,
    author: profile.username,
    thumbnailUrl: item.thumbnailUrl,
    formatDescription: `Instagram · ${isVideo ? 'Video' : 'Photo'} · Slide ${slideNumber}`,
    extension: ext,
    subCategory: subCat,
    directDownloadUrls: [slideUrl],
    isCarousel: false
  };
  await app.enqueueSingle(payload);
}

async function enqueueInstagramItems(
  app: NesiaApp,
  profile: InstagramProfileMetadata,
  items: ProfileMediaItem[]
): Promise<void> {
  const payloads: DownloadEnqueuePayload[] = items.map((item) => {
    const ext = item.isVideo ? 'mp4' : 'jpg';
    const rawShortcode = item.shortcode && !/^\d{12,}$/.test(item.shortcode) ? item.shortcode : '';
    const suffix = rawShortcode || item.id.slice(0, 8);
    const directUrls =
      item.isCarousel && item.carouselUrls?.length > 0
        ? item.carouselUrls
        : item.mediaUrl
          ? [item.mediaUrl]
          : [];

    const subCat =
      item.category === 'Highlight' && item.albumTitle
        ? `Highlight\\${item.albumTitle}`
        : item.category === 'Highlight'
          ? 'Highlight'
          : item.category === 'Story'
            ? 'Story'
            : item.category === 'Reels'
              ? 'Reels'
              : 'Photos';

    const catLabel = item.category === 'Foto' ? 'Photo' : item.category;
    const formatDesc = item.isCarousel
      ? `Instagram · Carousel (${directUrls.length} Files)`
      : item.category === 'Highlight' && item.albumTitle
        ? `Instagram · Highlight (${item.albumTitle}) · ${item.isVideo ? 'MP4' : 'JPG'}`
        : `Instagram · ${catLabel} · ${item.isVideo ? 'MP4' : 'JPG'}`;

    const title =
      item.category === 'Highlight' && item.albumTitle
        ? `${profile.username} - Highlight - ${item.albumTitle} - ${suffix}`
        : `${profile.username} - ${catLabel} - ${suffix}`;

    return {
      url: item.mediaUrl || `https://www.instagram.com/p/${item.shortcode}/`,
      platform: 'Instagram',
      title,
      author: profile.username,
      thumbnailUrl: item.thumbnailUrl,
      formatDescription: formatDesc,
      extension: ext,
      subCategory: subCat,
      directDownloadUrls: directUrls,
      isCarousel: item.isCarousel
    };
  });

  await app.enqueueBatch(payloads);
}
