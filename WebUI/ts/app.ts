/* =========================================================================
 * NESIA DOWNLOADER V3 — MAIN APPLICATION SHELL & STATE ORCHESTRATOR
 * ========================================================================= */

import { HostBridge } from './bridge.js';
import { getPlatformIconSvg, icon } from './icons.js';
import {
  AppSettings,
  AuthStatusDto,
  BootstrapPayload,
  DownloadEnqueuePayload,
  DownloadItemDto,
  HistoryRecordDto,
  InspectResult,
  NavRoute,
  PlatformType,
  ProfileMediaItem,
  QueueSnapshot,
  SystemInfoDto,
  ThemeMode
} from './types.js';
import { platformDisplayName } from './utils.js';
import {
  disconnectInstagramObserver,
  InstagramProfileUiState,
  renderInstagramProfileView
} from './views/instagram-profile.js';
import { HistoryUiState, renderHistoryView } from './views/history.js';
import { ConfirmModal, MediaLightbox, SelectModal, ToastManager } from './views/modals.js';
import {
  createInitialPreviewState,
  PreviewSelectionState,
  renderLinkBarHtml,
  renderOfflineStateHtml,
  renderPlatformEmptyStateHtml,
  renderSingleMediaPreview,
  renderSkeletonPreviewHtml
} from './views/platform.js';
import { renderQueueView, updateQueueInPlace } from './views/queue.js';
import { renderSettingsView, SettingsUiState } from './views/settings.js';
import {
  disconnectTikTokObserver,
  renderTikTokProfileView,
  TikTokProfileUiState
} from './views/tiktok-profile.js';
import {
  createInitialPlaylistState,
  PlaylistUiState,
  renderYouTubePlaylistView
} from './views/youtube-playlist.js';

export class NesiaApp {
  public readonly bridge = new HostBridge();
  public readonly toast = new ToastManager();
  public readonly modal = new ConfirmModal();
  public readonly selectModal = new SelectModal();
  public readonly lightbox = new MediaLightbox();

  // Application State
  public route: NavRoute = 'platform';
  public currentPlatform: PlatformType = 'Instagram';
  public settings: AppSettings = {
    downloadFolderPath: '',
    maxConcurrentDownloads: 3,
    defaultQuality: 'Best',
    autoDetectClipboard: true,
    showNotifications: true,
    themeMode: 'light',
    sidebarCollapsed: false
  };
  public queue: QueueSnapshot = { items: [], activeCount: 0 };
  public history: HistoryRecordDto[] = [];
  public auth: AuthStatusDto = {
    instagramLoggedIn: false,
    tikTokLoggedIn: false,
    xLoggedIn: false,
    metaShieldCooldown: false,
    metaShieldRemainingMinutes: 0,
    tikTokShieldCooldown: false,
    tikTokShieldRemainingMinutes: 0
  };
  public systemInfo: SystemInfoDto = {
    appVersion: '3.0.0',
    runtimeFramework: '.NET 8.0',
    osDescription: 'Windows',
    architecture: 'X64',
    dataDirectory: ''
  };

  // Platform Workspace State
  private currentUrl = '';
  private detectedPlatform: PlatformType | null = null;
  private isInspecting = false;
  private errorMessage: string | null = null;
  private isOffline = typeof navigator !== 'undefined' ? !navigator.onLine : false;
  private isCheckingNetwork = false;
  private lastRenderedRouteKey = '';
  private readonly savedPlatformUrls = new Map<PlatformType, string>();
  private readonly cachedResults = new Map<PlatformType, InspectResult>();

  // Per-view persistent UI sub-states
  private previewState: PreviewSelectionState | null = null;
  private igProfileUi: InstagramProfileUiState = {
    activeCategory: null,
    activeHighlightAlbum: null,
    isLoggingIn: false,
    isLoadingMore: false,
    isBulkLoadingAll: false,
    isLoadingHighlights: false
  };
  private ttProfileUi: TikTokProfileUiState = {
    activeCategory: null,
    isLoadingMore: false,
    isBulkLoadingAll: false,
    isLoggingIn: false,
    isLoadingStories: false
  };
  private playlistUi: PlaylistUiState | null = null;
  private readonly historyUi: HistoryUiState = {
    searchQuery: '',
    platformFilter: 'All',
    statusFilter: 'All'
  };
  private readonly settingsUi: SettingsUiState = {
    activeTab: 'hub',
    igBusy: false,
    ttBusy: false,
    xBusy: false,
    checkingUpdates: false,
    updateMessage: null,
    copiedSysInfo: false,
    showChangelog: false
  };

  // DOM References
  private readonly sidebarEl = document.getElementById('appSidebar')!;
  private readonly viewContainer = document.getElementById('viewContainer')!;
  private readonly topbarEl = document.querySelector<HTMLElement>('.topbar')!;
  private readonly topbarTitleEl = document.getElementById('topbarTitle')!;
  private readonly topbarMetaEl = document.getElementById('topbarMeta')!;
  private readonly topbarActionsEl = document.getElementById('topbarActions')!;
  private readonly queueBadgeEl = document.getElementById('sidebarQueueBadge')!;

  private readonly systemDarkQuery = window.matchMedia('(prefers-color-scheme: dark)');
  private detectDebounceTimer: number | null = null;

  public async init(): Promise<void> {
    this.mountSidebarIcons();
    this.bindShellEvents();
    this.bindBridgeEvents();

    // Sync initial theme from preload before bootstrap returns
    const initialTheme = (localStorage.getItem('nesia.theme') as ThemeMode) || 'light';
    this.applyThemeVisuals(initialTheme);
    this.applySidebarCollapsed(localStorage.getItem('nesia.sidebarCollapsed') === '1');

    // Render immediate shell before async bootstrap completes
    this.renderCurrentView();

    if (this.bridge.isWebViewHost) {
      try {
        const data = await this.bridge.invoke<BootstrapPayload>('app:bootstrap');
        this.settings = data.settings;
        this.queue = data.queue;
        this.history = data.history;
        this.auth = data.auth;
        this.systemInfo = data.systemInfo;

        this.applyThemeVisuals(this.settings.themeMode || 'light');
        this.applySidebarCollapsed(Boolean(this.settings.sidebarCollapsed));
        this.updateQueueBadge();
        this.renderCurrentView();
      } catch (err) {
        this.toast.show({
          title: 'Initialization Notice',
          subtitle: err instanceof Error ? err.message : 'Unable to reach desktop backend.',
          tone: 'error'
        });
      }
    }
  }

  private mountSidebarIcons(): void {
    document.querySelectorAll<HTMLElement>('[data-platform-icon]').forEach((slot) => {
      const p = slot.dataset.platformIcon as PlatformType;
      slot.innerHTML = getPlatformIconSvg(p, 17, 'nav-icon');
    });
  }

  private bindShellEvents(): void {
    document.getElementById('btnToggleSidebar')?.addEventListener('click', () => this.toggleSidebar());

    document.querySelectorAll<HTMLButtonElement>('[data-nav]').forEach((btn) => {
      btn.addEventListener('click', () => {
        const target = btn.dataset.nav || '';
        if (target.startsWith('platform:')) {
          const plat = target.slice('platform:'.length) as PlatformType;
          this.navigateToPlatform(plat);
        } else if (target === 'queue' || target === 'history' || target === 'settings') {
          if (target === 'settings') {
            this.settingsUi.activeTab = 'hub';
          }
          this.route = target;
          this.syncSidebarActiveState();
          this.renderCurrentView();
        }
      });
    });

    this.systemDarkQuery.addEventListener('change', () => {
      if (this.settings.themeMode === 'system') {
        this.applyThemeVisuals('system');
      }
    });

    window.addEventListener('offline', () => {
      this.isOffline = true;
      if (this.route === 'platform') {
        this.renderCurrentView();
      }
    });

    window.addEventListener('online', () => {
      if (this.isOffline) {
        this.isOffline = false;
        this.errorMessage = null;
        if (this.route === 'platform') {
          this.renderCurrentView();
        }
      }
    });

    window.addEventListener('keydown', (e) => {
      if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'b') {
        e.preventDefault();
        this.toggleSidebar();
        return;
      }

      if (e.key === 'Escape' && this.route === 'settings' && this.settingsUi.activeTab !== 'hub') {
        const confirmOpen = document.getElementById('confirmModalBackdrop')?.classList.contains('open');
        const selectOpen = document.getElementById('selectModalBackdrop')?.classList.contains('open');
        if (!confirmOpen && !selectOpen) {
          this.settingsUi.activeTab = 'hub';
          this.renderCurrentView();
        }
      }
    });
  }

  private bindBridgeEvents(): void {
    this.bridge.on<void>('event:toggle-sidebar', () => this.toggleSidebar());

    this.bridge.on<QueueSnapshot>('event:queue-updated', (snapshot) => {
      this.queue = snapshot;
      this.updateQueueBadge();
      if (this.route === 'queue') {
        const updatedInPlace = updateQueueInPlace(this.viewContainer, this.queue.items);
        if (!updatedInPlace) {
          this.renderCurrentView();
        } else {
          const countEl = document.getElementById('queueHeaderCount');
          if (countEl) {
            countEl.textContent =
              this.queue.activeCount > 0
                ? `${this.queue.activeCount} active · ${this.queue.items.length} total`
                : this.queue.items.length > 0
                  ? `${this.queue.items.length} total`
                  : '';
          }
        }
      }
    });

    this.bridge.on<DownloadItemDto>('event:download-completed', (item) => {
      this.toast.show({
        id: `done-${item.id}`,
        title: 'Download Completed',
        subtitle: item.title,
        tone: 'success',
        durationMs: 6000,
        actions: item.outputFilePath
          ? [
              {
                label: 'Show in Folder',
                variant: 'primary',
                onClick: () => {
                  void this.bridge.invoke('history:show-in-folder', { path: item.outputFilePath });
                }
              }
            ]
          : undefined
      });
    });

    this.bridge.on<HistoryRecordDto[]>('event:history-updated', (records) => {
      this.history = records;
      if (this.route === 'history') {
        this.renderCurrentView();
      }
    });

    this.bridge.on<AuthStatusDto>('event:auth-updated', (auth) => {
      this.auth = auth;
      if (this.route === 'settings' || this.route === 'platform') {
        this.renderCurrentView();
      }
    });

    this.bridge.on<{ url: string; platform: PlatformType; platformName: string }>(
      'event:clipboard-detected',
      (info) => {
        if (!info.url || info.url === this.currentUrl) return;
        this.toast.show({
          id: 'clipboard-detect',
          title: `${info.platformName} Link Detected`,
          subtitle: info.url,
          durationMs: 6000,
          actions: [
            {
              label: 'Inspect Link',
              variant: 'primary',
              onClick: () => {
                this.currentPlatform = info.platform;
                this.route = 'platform';
                this.currentUrl = info.url;
                this.detectedPlatform = info.platform;
                this.syncSidebarActiveState();
                void this.inspectUrl(info.url);
              }
            },
            {
              label: 'Dismiss',
              variant: 'secondary',
              onClick: () => {}
            }
          ]
        });
      }
    );

    this.bridge.on<{ username: string; items: ProfileMediaItem[] }>(
      'event:tiktok-stream-batch',
      (batch) => {
        const cached = this.cachedResults.get('TikTok');
        if (!cached?.tikTokProfile || cached.tikTokProfile.username !== batch.username) return;

        const existingIds = new Set(cached.tikTokProfile.items.map((i) => i.id));
        let added = 0;
        for (const item of batch.items) {
          if (!existingIds.has(item.id)) {
            existingIds.add(item.id);
            item.isSelected = false;
            cached.tikTokProfile.items.push(item);
            added++;
          }
        }
        if (added > 0 && this.route === 'platform' && this.currentPlatform === 'TikTok') {
          const savedScroll = this.viewContainer.scrollTop;
          this.renderCurrentView();
          this.viewContainer.scrollTop = savedScroll;
        }
      }
    );

    this.bridge.on<{ username: string; cancelled: boolean; error?: string }>(
      'event:tiktok-stream-done',
      (done) => {
        this.ttProfileUi.isBulkLoadingAll = false;
        const cached = this.cachedResults.get('TikTok');
        if (cached?.tikTokProfile && cached.tikTokProfile.username === done.username && !done.cancelled && !done.error) {
          cached.tikTokProfile.hasMore = false;
        }
        if (done.error) {
          this.toast.show({ title: 'TikTok Load Notice', subtitle: done.error, tone: 'error' });
        }
        if (this.route === 'platform' && this.currentPlatform === 'TikTok') {
          this.renderCurrentView();
        }
      }
    );
  }

  // ---------------------------------------------------------------------------
  // Theme & Sidebar Helpers
  // ---------------------------------------------------------------------------

  public async setThemeMode(mode: ThemeMode): Promise<void> {
    this.settings.themeMode = mode;
    this.applyThemeVisuals(mode);
    await this.updateSettings({ themeMode: mode });
  }

  private applyThemeVisuals(mode: ThemeMode): void {
    const isDark = mode === 'dark' || (mode === 'system' && this.systemDarkQuery.matches);
    if (isDark) {
      document.documentElement.dataset.theme = 'dark';
    } else {
      delete document.documentElement.dataset.theme;
    }

    try {
      localStorage.setItem('nesia.theme', mode);
    } catch {}

    this.bridge.setWindowTheme(isDark ? 'dark' : 'light');
  }

  public toggleSidebar(): void {
    const next = !this.settings.sidebarCollapsed;
    this.settings.sidebarCollapsed = next;
    this.applySidebarCollapsed(next);
    void this.updateSettings({ sidebarCollapsed: next });
  }

  private applySidebarCollapsed(collapsed: boolean): void {
    if (collapsed) {
      this.sidebarEl.classList.add('collapsed');
      document.documentElement.dataset.sidebarCollapsed = '1';
    } else {
      this.sidebarEl.classList.remove('collapsed');
      delete document.documentElement.dataset.sidebarCollapsed;
    }
    try {
      localStorage.setItem('nesia.sidebarCollapsed', collapsed ? '1' : '0');
    } catch {}
  }

  private updateQueueBadge(): void {
    const count = this.queue.activeCount;
    if (count > 0) {
      this.queueBadgeEl.textContent = String(count);
      this.queueBadgeEl.style.display = 'inline-flex';
    } else {
      this.queueBadgeEl.style.display = 'none';
    }
  }

  private syncSidebarActiveState(): void {
    document.querySelectorAll<HTMLButtonElement>('[data-nav]').forEach((btn) => {
      const target = btn.dataset.nav || '';
      const isActive =
        (this.route === 'platform' && target === `platform:${this.currentPlatform}`) ||
        target === this.route;
      btn.classList.toggle('active', isActive);
    });
  }

  public setTopbar(title: string, meta: string, actionsHtml: string, visible = true): void {
    this.topbarEl.style.display = visible ? '' : 'none';
    this.topbarTitleEl.textContent = title;
    this.topbarMetaEl.textContent = meta;
    this.topbarMetaEl.style.display = meta ? '' : 'none';
    this.topbarActionsEl.innerHTML = actionsHtml;
  }

  // ---------------------------------------------------------------------------
  // Navigation & Rendering
  // ---------------------------------------------------------------------------

  public navigateToPlatform(platform: PlatformType): void {
    if (this.route === 'platform' && this.currentPlatform === platform) {
      return;
    }

    if (this.currentUrl.trim()) {
      this.savedPlatformUrls.set(this.currentPlatform, this.currentUrl);
    }

    this.currentPlatform = platform;
    this.route = 'platform';
    this.errorMessage = null;
    this.currentUrl = this.savedPlatformUrls.get(platform) || '';
    this.detectedPlatform = this.currentUrl ? platform : null;

    this.syncSidebarActiveState();
    this.renderCurrentView();
  }

  public renderCurrentView(): void {
    disconnectTikTokObserver();
    disconnectInstagramObserver();

    const routeKey =
      this.route === 'platform'
        ? `platform:${this.currentPlatform}:${this.isOffline ? 'offline' : 'online'}`
        : this.route === 'settings'
          ? `settings:${this.settingsUi.activeTab}`
          : this.route;
    const shouldAnimate = routeKey !== this.lastRenderedRouteKey;
    this.lastRenderedRouteKey = routeKey;

    const applyRouteTransition = (): void => {
      if (shouldAnimate) {
        this.viewContainer.firstElementChild?.classList.add('view-transition-in');
      }
    };

    this.viewContainer.innerHTML = '';

    if (this.route === 'queue') {
      renderQueueView(this, this.viewContainer);
      applyRouteTransition();
      return;
    }

    if (this.route === 'history') {
      renderHistoryView(this, this.viewContainer, this.historyUi);
      applyRouteTransition();
      return;
    }

    if (this.route === 'settings') {
      renderSettingsView(this, this.viewContainer, this.settingsUi);
      applyRouteTransition();
      return;
    }

    // Platform View — Offline State Check
    if (this.isOffline) {
      this.setTopbar(platformDisplayName(this.currentPlatform), '', '', false);
      const offlineWrap = document.createElement('div');
      offlineWrap.className = 'view-container-inner';
      offlineWrap.innerHTML = renderOfflineStateHtml(this.isCheckingNetwork);
      this.viewContainer.appendChild(offlineWrap);
      applyRouteTransition();

      offlineWrap.querySelector('#btnOfflineRefresh')?.addEventListener('click', () => {
        void this.checkNetworkAndRetry(false);
      });
      offlineWrap.querySelector('#btnOfflineRetry')?.addEventListener('click', () => {
        void this.checkNetworkAndRetry(true);
      });
      return;
    }

    // Platform View — Clean inline header (no redundant global topbar)
    this.setTopbar(platformDisplayName(this.currentPlatform), '', '', false);

    const inner = document.createElement('div');
    inner.className = 'view-container-inner';

    const headerEl = document.createElement('div');
    headerEl.className = 'page-inline-header';
    headerEl.innerHTML = `
      <div class="page-inline-title-group">
        <h1 class="page-inline-title" id="platformInlineTitle">${platformDisplayName(this.currentPlatform)}</h1>
      </div>
    `;
    inner.appendChild(headerEl);

    const barContainer = document.createElement('div');
    barContainer.innerHTML = renderLinkBarHtml(
      this.currentPlatform,
      this.currentUrl,
      this.isInspecting,
      this.errorMessage,
      this.detectedPlatform
    );
    inner.appendChild(barContainer);

    const contentHost = document.createElement('div');
    contentHost.style.display = 'flex';
    contentHost.style.flexDirection = 'column';
    contentHost.style.gap = '14px';
    inner.appendChild(contentHost);

    const cached = this.cachedResults.get(this.currentPlatform);

    if (this.isInspecting) {
      contentHost.innerHTML = renderSkeletonPreviewHtml();
    } else if (cached) {
      if (cached.kind === 'ig-profile' && cached.instagramProfile) {
        renderInstagramProfileView(this, contentHost, cached.instagramProfile, this.igProfileUi);
      } else if (cached.kind === 'tt-profile' && cached.tikTokProfile) {
        renderTikTokProfileView(this, contentHost, cached.tikTokProfile, this.ttProfileUi);
      } else if (cached.kind === 'yt-playlist' && cached.youTubePlaylist) {
        if (!this.playlistUi || this.playlistUi.playlistId !== (cached.youTubePlaylist.id || cached.youTubePlaylist.url)) {
          this.playlistUi = createInitialPlaylistState(cached.youTubePlaylist);
        }
        renderYouTubePlaylistView(this, contentHost, cached.youTubePlaylist, this.playlistUi);
      } else if (cached.kind === 'media' && cached.media) {
        if (!this.previewState || this.previewState.mediaUrl !== cached.media.url) {
          this.previewState = createInitialPreviewState(cached.media, this.settings.defaultQuality);
        }
        renderSingleMediaPreview(this, contentHost, cached.media, this.previewState);
      }
    } else {
      contentHost.innerHTML = renderPlatformEmptyStateHtml(this.currentPlatform);
      contentHost.querySelector('#btnEmptyPaste')?.addEventListener('click', () => {
        void this.pasteAndInspect();
      });
    }

    this.viewContainer.appendChild(inner);
    applyRouteTransition();
    this.bindLinkBarEvents(barContainer);
  }

  private bindLinkBarEvents(barContainer: HTMLElement): void {
    const input = barContainer.querySelector<HTMLInputElement>('#linkUrlInput');
    const btnClear = barContainer.querySelector<HTMLButtonElement>('#btnClearUrl');
    const btnPaste = barContainer.querySelector<HTMLButtonElement>('#btnPasteUrl');
    const btnInspect = barContainer.querySelector<HTMLButtonElement>('#btnInspectUrl');

    input?.addEventListener('input', () => {
      this.currentUrl = input.value;
      this.errorMessage = null;
      if (this.currentUrl.trim()) {
        this.savedPlatformUrls.set(this.currentPlatform, this.currentUrl);
      }
      this.scheduleUrlAutoDetect(this.currentUrl);
    });

    input?.addEventListener('keydown', (e) => {
      if (e.key === 'Enter' && this.currentUrl.trim()) {
        void this.inspectUrl(this.currentUrl);
      }
    });

    btnClear?.addEventListener('click', () => {
      this.currentUrl = '';
      this.detectedPlatform = null;
      this.errorMessage = null;
      this.savedPlatformUrls.delete(this.currentPlatform);
      this.cachedResults.delete(this.currentPlatform);
      this.renderCurrentView();
      document.getElementById('linkUrlInput')?.focus();
    });

    btnPaste?.addEventListener('click', () => void this.pasteAndInspect());
    btnInspect?.addEventListener('click', () => {
      if (this.currentUrl.trim()) {
        void this.inspectUrl(this.currentUrl);
      }
    });
  }

  private scheduleUrlAutoDetect(url: string): void {
    if (this.detectDebounceTimer !== null) {
      window.clearTimeout(this.detectDebounceTimer);
    }
    if (!url.trim()) {
      this.detectedPlatform = null;
      return;
    }

    this.detectDebounceTimer = window.setTimeout(async () => {
      if (!this.bridge.isWebViewHost) return;
      try {
        const res = await this.bridge.invoke<{ platform: PlatformType }>('media:detect-url', {
          url,
          preferredPlatform: this.currentPlatform
        });
        if (res.platform && res.platform !== 'Unknown') {
          this.detectedPlatform = res.platform;
          if (res.platform !== this.currentPlatform) {
            this.currentPlatform = res.platform;
            this.savedPlatformUrls.set(res.platform, url);
            this.syncSidebarActiveState();
            const titleEl = document.getElementById('platformInlineTitle');
            if (titleEl) titleEl.textContent = platformDisplayName(res.platform);
          }
        }
      } catch {
        // Ignore transient detection error while typing
      }
    }, 180);
  }

  // ---------------------------------------------------------------------------
  // Backend Actions
  // ---------------------------------------------------------------------------

  public async pasteAndInspect(): Promise<void> {
    try {
      const res = await this.bridge.invoke<{ text: string }>('system:get-clipboard');
      const text = (res.text || '').trim();
      if (!text) {
        this.toast.show({ title: 'Clipboard Empty', subtitle: 'Copy a supported media link first.' });
        return;
      }
      this.currentUrl = text;
      await this.inspectUrl(text);
    } catch (err) {
      this.errorMessage = err instanceof Error ? err.message : 'Unable to read clipboard.';
      this.renderCurrentView();
    }
  }

  public async inspectUrl(url: string): Promise<void> {
    const trimmed = url.trim();
    if (!trimmed) return;

    this.isInspecting = true;
    this.errorMessage = null;
    this.currentUrl = trimmed;
    this.renderCurrentView();

    try {
      const result = await this.bridge.invoke<InspectResult>('media:inspect-url', {
        url: trimmed,
        preferredPlatform: this.currentPlatform
      });

      this.currentPlatform = result.platform;
      this.detectedPlatform = result.platform;
      this.savedPlatformUrls.set(result.platform, trimmed);
      this.cachedResults.set(result.platform, result);

      if (result.kind === 'ig-profile') {
        this.igProfileUi = {
          activeCategory: result.instagramInitialCategory ?? null,
          activeHighlightAlbum: null,
          isLoggingIn: false,
          isLoadingMore: false,
          isBulkLoadingAll: false,
          isLoadingHighlights: false
        };
      } else if (result.kind === 'tt-profile') {
        this.ttProfileUi = {
          activeCategory: null,
          isLoadingMore: false,
          isBulkLoadingAll: false,
          isLoggingIn: false,
          isLoadingStories: false
        };
      } else if (result.kind === 'yt-playlist' && result.youTubePlaylist) {
        this.playlistUi = createInitialPlaylistState(result.youTubePlaylist);
      } else if (result.kind === 'media' && result.media) {
        this.previewState = createInitialPreviewState(result.media, this.settings.defaultQuality);
      }

      this.syncSidebarActiveState();
    } catch (err) {
      const msg = err instanceof Error ? err.message : 'Failed to inspect this link.';
      const looksNetworkDown =
        !navigator.onLine ||
        /no such host|name or service not known|network is unreachable|err_internet_disconnected|unable to connect|socketexception|offline/i.test(msg);
      if (looksNetworkDown) {
        try {
          const net = await this.bridge.invoke<{ online: boolean }>('system:check-network');
          if (!net.online) {
            this.isOffline = true;
            this.errorMessage = null;
          } else {
            this.errorMessage = msg;
          }
        } catch {
          this.isOffline = !navigator.onLine;
          this.errorMessage = this.isOffline ? null : msg;
        }
      } else {
        this.errorMessage = msg;
      }
    } finally {
      this.isInspecting = false;
      this.renderCurrentView();
    }
  }

  public async checkNetworkAndRetry(retryInspect: boolean): Promise<void> {
    if (this.isCheckingNetwork) return;
    this.isCheckingNetwork = true;
    this.renderCurrentView();
    try {
      const res = await this.bridge.invoke<{ online: boolean }>('system:check-network');
      this.isOffline = !res.online;
      if (!this.isOffline) {
        this.errorMessage = null;
      }
    } catch {
      this.isOffline = !navigator.onLine;
    } finally {
      this.isCheckingNetwork = false;
      this.renderCurrentView();
    }

    if (!this.isOffline && retryInspect && this.currentUrl.trim()) {
      await this.inspectUrl(this.currentUrl);
    }
  }

  public async reloadInstagramProfileWithSession(sessionId: string): Promise<void> {
    if (!this.currentUrl.trim()) return;
    this.isInspecting = true;
    this.errorMessage = null;
    this.renderCurrentView();
    try {
      const result = await this.bridge.invoke<InspectResult>('media:reload-ig-session', {
        url: this.currentUrl,
        sessionId
      });
      this.cachedResults.set('Instagram', result);
    } catch (err) {
      this.errorMessage = err instanceof Error ? err.message : 'Failed to reload Instagram profile.';
    } finally {
      this.isInspecting = false;
      this.renderCurrentView();
    }
  }

  public async reloadTikTokProfileWithSession(sessionId: string): Promise<void> {
    if (!this.currentUrl.trim()) return;
    this.isInspecting = true;
    this.errorMessage = null;
    this.renderCurrentView();
    try {
      const result = await this.bridge.invoke<InspectResult>('media:reload-tt-session', {
        url: this.currentUrl,
        sessionId
      });
      this.cachedResults.set('TikTok', result);
    } catch (err) {
      this.errorMessage = err instanceof Error ? err.message : 'Failed to reload TikTok profile.';
    } finally {
      this.isInspecting = false;
      this.renderCurrentView();
    }
  }

  public async loadMoreInstagramProfileItems(): Promise<void> {
    const cached = this.cachedResults.get('Instagram');
    const profile = cached?.instagramProfile;
    if (!profile || !profile.hasMore || !profile.nextCursor || this.igProfileUi.isLoadingMore) return;

    this.igProfileUi.isLoadingMore = true;
    this.renderCurrentView();
    try {
      const res = await this.bridge.invoke<{
        items: ProfileMediaItem[];
        nextCursor?: string;
        hasMore?: boolean;
      }>('media:instagram-load-more', {
        username: profile.username,
        userId: profile.userId ?? '',
        nextCursor: profile.nextCursor,
        count: 33
      });

      const existing = new Set(profile.items.map((i) => i.id));
      let added = 0;
      for (const item of res.items || []) {
        if (!existing.has(item.id)) {
          existing.add(item.id);
          item.isSelected = false;
          profile.items.push(item);
          added++;
        }
      }

      profile.nextCursor = res.nextCursor || '';
      profile.hasMore = Boolean(res.hasMore && profile.nextCursor && added > 0);
    } catch (err) {
      this.toast.show({
        title: 'Failed to Load More Posts',
        subtitle: err instanceof Error ? err.message : 'Network error.',
        tone: 'error'
      });
      profile.hasMore = false;
    } finally {
      this.igProfileUi.isLoadingMore = false;
      const savedScroll = this.viewContainer.scrollTop;
      this.renderCurrentView();
      this.viewContainer.scrollTop = savedScroll;
    }
  }

  public async loadInstagramHighlights(): Promise<void> {
    const cached = this.cachedResults.get('Instagram');
    const profile = cached?.instagramProfile;
    if (!profile || !profile.pendingHighlightIds || profile.pendingHighlightIds.length === 0 || this.igProfileUi.isLoadingHighlights) {
      return;
    }

    this.igProfileUi.isLoadingHighlights = true;
    this.renderCurrentView();
    try {
      const res = await this.bridge.invoke<{ items: ProfileMediaItem[] }>('media:instagram-load-highlights', {
        username: profile.username,
        highlightIds: profile.pendingHighlightIds,
        highlightTitles: profile.highlightTitles ?? {}
      });

      const existing = new Set(profile.items.map((i) => `${i.category}:${i.id}`));
      for (const item of res.items || []) {
        const key = `${item.category}:${item.id}`;
        if (!existing.has(key)) {
          existing.add(key);
          item.isSelected = false;
          profile.items.push(item);
        }
      }
      profile.pendingHighlightIds = [];
    } catch (err) {
      this.toast.show({
        title: 'Failed to Load Highlights',
        subtitle: err instanceof Error ? err.message : 'Network error.',
        tone: 'error'
      });
    } finally {
      this.igProfileUi.isLoadingHighlights = false;
      this.renderCurrentView();
    }
  }

  public async startInstagramLoadAll(): Promise<void> {
    const profile = this.cachedResults.get('Instagram')?.instagramProfile;
    if (!profile || !profile.hasMore || this.igProfileUi.isBulkLoadingAll) return;

    this.igProfileUi.isBulkLoadingAll = true;
    this.renderCurrentView();
    try {
      let guard = 0;
      while (this.igProfileUi.isBulkLoadingAll && profile.hasMore && profile.nextCursor && guard < 12) {
        if (guard > 0) {
          // Human-like jitter between bulk pages for Meta account safety
          await new Promise((r) => setTimeout(r, 900 + Math.floor(Math.random() * 550)));
        }
        if (!this.igProfileUi.isBulkLoadingAll) break;
        guard++;
        await this.loadMoreInstagramProfileItems();
      }
    } finally {
      this.igProfileUi.isBulkLoadingAll = false;
      this.renderCurrentView();
    }
  }

  public stopInstagramLoadAll(): void {
    this.igProfileUi.isBulkLoadingAll = false;
    this.renderCurrentView();
  }

  public async loadMoreTikTokProfileItems(): Promise<void> {
    const cached = this.cachedResults.get('TikTok');
    const profile = cached?.tikTokProfile;
    if (!profile || !profile.hasMore || this.ttProfileUi.isLoadingMore) return;

    this.ttProfileUi.isLoadingMore = true;
    const savedBefore = this.viewContainer.scrollTop;
    this.renderCurrentView();
    this.viewContainer.scrollTop = savedBefore;
    try {
      const nonStoryCount = profile.items.filter((i) => i.category !== 'Story').length;
      const res = await this.bridge.invoke<{ items: ProfileMediaItem[]; nextCursor?: string; hasMore?: boolean }>('media:tiktok-load-more', {
        username: profile.username,
        secUid: profile.secUid,
        nextCursor: profile.nextCursor ?? '',
        startIndex: nonStoryCount + 1,
        count: 30
      });

      const existing = new Set(profile.items.map((i) => i.id));
      let added = 0;
      for (const item of res.items || []) {
        if (!existing.has(item.id)) {
          existing.add(item.id);
          item.isSelected = false;
          profile.items.push(item);
          added++;
        }
      }

      if (typeof res.nextCursor === 'string') {
        profile.nextCursor = res.nextCursor;
      }

      if (typeof res.hasMore === 'boolean') {
        profile.hasMore = res.hasMore && added > 0;
      } else if (added === 0 || (res.items?.length ?? 0) < 30 || (profile.videoCount > 0 && profile.items.length >= profile.videoCount)) {
        profile.hasMore = false;
      }
    } catch (err) {
      this.toast.show({
        title: 'Failed to Load More Posts',
        subtitle: err instanceof Error ? err.message : 'Network error.',
        tone: 'error'
      });
      profile.hasMore = false;
    } finally {
      this.ttProfileUi.isLoadingMore = false;
      const savedScroll = this.viewContainer.scrollTop;
      this.renderCurrentView();
      this.viewContainer.scrollTop = savedScroll;
    }
  }

  public async loadTikTokStories(): Promise<void> {
    const cached = this.cachedResults.get('TikTok');
    const profile = cached?.tikTokProfile;
    if (!profile || profile.storiesLoaded || this.ttProfileUi.isLoadingStories) return;

    this.ttProfileUi.isLoadingStories = true;
    this.renderCurrentView();
    try {
      const res = await this.bridge.invoke<{ items: ProfileMediaItem[] }>('media:tiktok-load-stories', {
        username: profile.username,
        authorId: profile.authorId ?? ''
      });

      const existing = new Set(profile.items.map((i) => `${i.category}:${i.id}`));
      for (const item of res.items || []) {
        const key = `${item.category}:${item.id}`;
        if (!existing.has(key)) {
          existing.add(key);
          item.isSelected = false;
          profile.items.push(item);
        }
      }
      profile.storiesLoaded = true;
    } catch (err) {
      this.toast.show({
        title: 'Failed to Load Stories',
        subtitle: err instanceof Error ? err.message : 'Network error.',
        tone: 'error'
      });
    } finally {
      this.ttProfileUi.isLoadingStories = false;
      this.renderCurrentView();
    }
  }

  public async resolveTikTokItemForLightbox(item: ProfileMediaItem): Promise<void> {
    const targetUrl = item.mediaUrl || '';
    if (!targetUrl) return;
    try {
      const res = await this.bridge.invoke<{
        resolved: boolean;
        mediaUrl?: string;
        thumbnailUrl?: string;
        isVideo?: boolean;
        isCarousel?: boolean;
        carouselUrls?: string[];
      }>('media:tiktok-resolve-item', { url: targetUrl });

      if (res && res.resolved) {
        if (res.mediaUrl) item.mediaUrl = res.mediaUrl;
        if (res.thumbnailUrl && !item.thumbnailUrl) item.thumbnailUrl = res.thumbnailUrl;
        if (typeof res.isVideo === 'boolean') item.isVideo = res.isVideo;
        if (typeof res.isCarousel === 'boolean') item.isCarousel = res.isCarousel;
        if (Array.isArray(res.carouselUrls) && res.carouselUrls.length > 0) {
          item.carouselUrls = res.carouselUrls;
          item.carouselCount = res.carouselUrls.length;
        }
      }
    } catch {
      // Fallback gracefully to existing thumbnail
    }
  }

  public async startTikTokLoadAll(): Promise<void> {
    const profile = this.cachedResults.get('TikTok')?.tikTokProfile;
    if (!profile || !profile.hasMore || this.ttProfileUi.isBulkLoadingAll) return;

    this.ttProfileUi.isBulkLoadingAll = true;
    this.renderCurrentView();

    // If Warm Worker cursor pagination is active, use safe human-jittered batch loop (1:1 Instagram parity)
    if (profile.nextCursor) {
      try {
        let guard = 0;
        while (this.ttProfileUi.isBulkLoadingAll && profile.hasMore && profile.nextCursor && guard < 12) {
          if (guard > 0) {
            await new Promise((r) => setTimeout(r, 900 + Math.floor(Math.random() * 550)));
          }
          if (!this.ttProfileUi.isBulkLoadingAll) break;
          guard++;
          await this.loadMoreTikTokProfileItems();
        }
      } finally {
        this.ttProfileUi.isBulkLoadingAll = false;
        const savedScroll = this.viewContainer.scrollTop;
        this.renderCurrentView();
        this.viewContainer.scrollTop = savedScroll;
      }
      return;
    }

    const nonStoryCount = profile.items.filter((i) => i.category !== 'Story').length;
    await this.bridge.invoke('media:tiktok-load-all', {
      username: profile.username,
      secUid: profile.secUid,
      startIndex: nonStoryCount + 1
    });
  }

  public async cancelTikTokLoadAll(): Promise<void> {
    this.ttProfileUi.isBulkLoadingAll = false;
    try {
      await this.bridge.invoke('media:tiktok-cancel-load-all');
    } catch {}
    const savedScroll = this.viewContainer.scrollTop;
    this.renderCurrentView();
    this.viewContainer.scrollTop = savedScroll;
  }

  public async enqueueSingle(payload: DownloadEnqueuePayload): Promise<void> {
    const snapshot = await this.bridge.invoke<QueueSnapshot>('queue:enqueue-single', payload);
    this.queue = snapshot;
    this.updateQueueBadge();
    this.route = 'queue';
    this.syncSidebarActiveState();
    this.renderCurrentView();
  }

  public async enqueueBatch(items: DownloadEnqueuePayload[]): Promise<void> {
    if (items.length === 0) return;
    const snapshot = await this.bridge.invoke<QueueSnapshot>('queue:enqueue-batch', { items });
    this.queue = snapshot;
    this.updateQueueBadge();
    this.route = 'queue';
    this.syncSidebarActiveState();
    this.renderCurrentView();
  }

  public async queueAction(command: string, payload?: unknown): Promise<void> {
    const snapshot = await this.bridge.invoke<QueueSnapshot>(command, payload);
    this.queue = snapshot;
    this.updateQueueBadge();
    if (this.route === 'queue') {
      this.renderCurrentView();
    }
  }

  public async deleteHistory(id: string): Promise<void> {
    this.history = await this.bridge.invoke<HistoryRecordDto[]>('history:delete', { id });
    this.renderCurrentView();
  }

  public async clearFailedHistory(): Promise<void> {
    this.history = await this.bridge.invoke<HistoryRecordDto[]>('history:clear-failed');
    this.renderCurrentView();
  }

  public async clearAllHistory(): Promise<void> {
    this.history = await this.bridge.invoke<HistoryRecordDto[]>('history:clear-all');
    this.renderCurrentView();
  }

  public async redownloadHistory(id: string): Promise<void> {
    const snapshot = await this.bridge.invoke<QueueSnapshot>('history:redownload', { id });
    this.queue = snapshot;
    this.updateQueueBadge();
    this.route = 'queue';
    this.syncSidebarActiveState();
    this.renderCurrentView();
  }

  public async updateSettings(patch: Partial<AppSettings>): Promise<void> {
    this.settings = { ...this.settings, ...patch };
    if (this.bridge.isWebViewHost) {
      this.settings = await this.bridge.invoke<AppSettings>('settings:update', patch);
    }
    if (this.route === 'settings') {
      this.renderCurrentView();
    }
  }

  public async loginInstagram(): Promise<{ success: boolean; sessionId: string }> {
    const res = await this.bridge.invoke<{ success: boolean; sessionId: string; auth: AuthStatusDto }>('auth:ig-login');
    this.auth = res.auth;
    if (res.success) {
      this.toast.show({ title: 'Instagram Connected', subtitle: 'Session saved locally with Windows DPAPI.', tone: 'success' });
    }
    return { success: res.success, sessionId: res.sessionId };
  }

  public async logoutInstagram(): Promise<void> {
    const res = await this.bridge.invoke<{ auth: AuthStatusDto }>('auth:ig-logout');
    this.auth = res.auth;
    this.toast.show({ title: 'Instagram Disconnected' });
    this.renderCurrentView();
  }

  public async resetInstagramShield(): Promise<void> {
    const res = await this.bridge.invoke<{ auth: AuthStatusDto }>('auth:ig-reset-shield');
    this.auth = res.auth;
    this.toast.show({ title: 'Meta Shield Cooldown Reset', tone: 'success' });
    this.renderCurrentView();
  }

  public async loginTikTok(): Promise<{ success: boolean; sessionId: string }> {
    const res = await this.bridge.invoke<{ success: boolean; sessionId: string; auth: AuthStatusDto }>('auth:tt-login');
    this.auth = res.auth;
    if (res.success) {
      this.toast.show({ title: 'TikTok Connected', subtitle: 'Session cookies exported automatically.', tone: 'success' });
    }
    return { success: res.success, sessionId: res.sessionId };
  }

  public async logoutTikTok(): Promise<void> {
    const res = await this.bridge.invoke<{ auth: AuthStatusDto }>('auth:tt-logout');
    this.auth = res.auth;
    this.toast.show({ title: 'TikTok Disconnected' });
    this.renderCurrentView();
  }

  public async resetTikTokShield(): Promise<void> {
    const res = await this.bridge.invoke<{ auth: AuthStatusDto }>('auth:tt-reset-shield');
    this.auth = res.auth;
    this.toast.show({ title: 'TikTok Shield Cooldown Reset', tone: 'success' });
    this.renderCurrentView();
  }

  public async loginX(): Promise<void> {
    const res = await this.bridge.invoke<{ success: boolean; auth: AuthStatusDto }>('auth:x-login');
    this.auth = res.auth;
    if (res.success) {
      this.toast.show({ title: 'X (Twitter) Connected', tone: 'success' });
    }
  }

  public async logoutX(): Promise<void> {
    const res = await this.bridge.invoke<{ auth: AuthStatusDto }>('auth:x-logout');
    this.auth = res.auth;
    this.toast.show({ title: 'X (Twitter) Disconnected' });
    this.renderCurrentView();
  }
}

const app = new NesiaApp();
void app.init();
