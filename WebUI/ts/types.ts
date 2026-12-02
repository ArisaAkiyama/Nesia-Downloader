/* =========================================================================
 * NESIA DOWNLOADER V3 — TYPE-SAFE DOMAIN & IPC CONTRACTS
 * ========================================================================= */

export type PlatformType =
  | 'Instagram'
  | 'TikTok'
  | 'X'
  | 'YouTubeMusic'
  | 'YouTube'
  | 'Unknown';

export type NavRoute =
  | 'platform'
  | 'queue'
  | 'history'
  | 'settings';

export type SettingsTab = 'hub' | 'appearance' | 'general' | 'downloads' | 'accounts' | 'about';

export type ThemeMode = 'light' | 'dark' | 'system';

export type DownloadStatus =
  | 'Waiting'
  | 'Downloading'
  | 'Paused'
  | 'Completed'
  | 'Failed';

export type ProfileMediaCategory = 'Foto' | 'Reels' | 'Story' | 'Highlight';

export interface AppSettings {
  downloadFolderPath: string;
  maxConcurrentDownloads: number;
  defaultQuality: string;
  autoDetectClipboard: boolean;
  showNotifications: boolean;
  themeMode: ThemeMode;
  sidebarCollapsed: boolean;
  instagramSessionId?: string;
  tiktokSessionId?: string;
  xAuthToken?: string;
  xUsername?: string;
}

export interface MediaOption {
  id: string;
  label: string;
  extension: string;
  resolution?: string;
  fileSizeBytes?: number;
  isAudioOnly: boolean;
}

export interface CarouselMediaItem {
  index: number;
  thumbnailUrl: string;
  mediaUrl: string;
  isVideo: boolean;
  isSelected: boolean;
}

export interface MediaMetadata {
  url: string;
  platform: PlatformType;
  title: string;
  author: string;
  duration: string;
  thumbnailUrl: string;
  contentType: string;
  isCarousel: boolean;
  carouselItems: CarouselMediaItem[];
  availableOptions: MediaOption[];
  selectedFormat: string;
  selectedQuality: string;
  withoutWatermark: boolean;
  includeSubtitles: boolean;
  includeAlbumArt: boolean;
  album?: string;
  hasSubtitles: boolean;
  directDownloadUrls: string[];
  audioUrl?: string;
}

export interface ProfileMediaItem {
  id: string;
  shortcode: string;
  title: string;
  thumbnailUrl: string;
  mediaUrl: string;
  category: ProfileMediaCategory;
  categoryName?: string;
  isVideo: boolean;
  isCarousel: boolean;
  carouselCount: number;
  carouselUrls: string[];
  isSelected: boolean;
  createdAt?: string;
  albumTitle?: string;
  albumId?: string;
}

export interface InstagramProfileMetadata {
  username: string;
  userId?: string;
  fullName: string;
  biography: string;
  profilePicUrl: string;
  followersCount: number;
  followingCount: number;
  postsCount: number;
  isPrivate: boolean;
  hasStoriesOrHighlightsAccess: boolean;
  nextCursor?: string | null;
  hasMore?: boolean;
  pendingHighlightIds?: string[];
  highlightTitles?: Record<string, string>;
  items: ProfileMediaItem[];
}

export interface TikTokProfileMetadata {
  username: string;
  nickname: string;
  biography: string;
  avatarUrl: string;
  secUid: string;
  authorId?: string;
  followersCount: number;
  followingCount: number;
  likesCount: number;
  videoCount: number;
  isVerified: boolean;
  isPrivate: boolean;
  hasStoriesOrPinnedAccess: boolean;
  storiesLoaded?: boolean;
  nextCursor?: string;
  hasMore: boolean;
  items: ProfileMediaItem[];
}

export interface YouTubePlaylistItem {
  index: number;
  id: string;
  title: string;
  author: string;
  duration: string;
  thumbnailUrl: string;
  url: string;
  isSelected: boolean;
}

export interface YouTubePlaylistMetadata {
  id: string;
  url: string;
  platform: PlatformType;
  title: string;
  author: string;
  thumbnailUrl: string;
  totalCount: number;
  items: YouTubePlaylistItem[];
}

export interface InspectResult {
  kind: 'media' | 'ig-profile' | 'tt-profile' | 'yt-playlist';
  platform: PlatformType;
  media?: MediaMetadata;
  instagramProfile?: InstagramProfileMetadata;
  instagramInitialCategory?: ProfileMediaCategory | null;
  tikTokProfile?: TikTokProfileMetadata;
  youTubePlaylist?: YouTubePlaylistMetadata;
}

export interface DownloadItemDto {
  id: string;
  url: string;
  platform: PlatformType;
  title: string;
  author: string;
  thumbnailUrl: string;
  formatDescription: string;
  extension: string;
  progressPercentage: number;
  speedText: string;
  etaText: string;
  totalSizeText: string;
  status: DownloadStatus;
  errorMessage?: string;
  outputFilePath?: string;
  isVerified: boolean;
  verifiedSizeText?: string;
}

export interface DownloadEnqueuePayload {
  url: string;
  platform: PlatformType;
  title: string;
  author: string;
  album?: string | null;
  thumbnailUrl: string;
  formatDescription: string;
  extension: string;
  subCategory?: string;
  isCarousel?: boolean;
  includeSubtitles?: boolean;
  includeAlbumArt?: boolean;
  directDownloadUrls?: string[];
}

export interface QueueSnapshot {
  items: DownloadItemDto[];
  activeCount: number;
}

export interface HistoryRecordDto {
  id: string;
  title: string;
  author?: string;
  subCategory?: string;
  platform: PlatformType;
  format: string;
  fileSize: string;
  timestamp: string;
  relativeTime: string;
  formattedDate: string;
  dateGroup: string;
  isSuccess: boolean;
  isVerified: boolean;
  errorMessage?: string;
  filePath?: string;
  resolvedFilePath?: string;
  fileExists: boolean;
  sourceUrl: string;
  thumbnailUrl: string;
}

export interface AuthStatusDto {
  instagramLoggedIn: boolean;
  tikTokLoggedIn: boolean;
  xLoggedIn: boolean;
  xUsername?: string;
  metaShieldCooldown: boolean;
  metaShieldRemainingMinutes: number;
  metaShieldReason?: string;
  tikTokShieldCooldown: boolean;
  tikTokShieldRemainingMinutes: number;
  tikTokShieldReason?: string;
}

export interface SystemInfoDto {
  appVersion: string;
  runtimeFramework: string;
  osDescription: string;
  architecture: string;
  dataDirectory: string;
}

export interface BootstrapPayload {
  settings: AppSettings;
  queue: QueueSnapshot;
  history: HistoryRecordDto[];
  auth: AuthStatusDto;
  systemInfo: SystemInfoDto;
}

export interface IncomingHostMessage {
  type: string;
  requestId?: string;
  ok?: boolean;
  payload?: unknown;
  error?: string;
}

export interface OutgoingWebMessage {
  type: string;
  requestId?: string;
  payload?: unknown;
  mode?: string;
}

declare global {
  interface Window {
    chrome?: {
      webview?: {
        postMessage(message: string): void;
        addEventListener(type: 'message', listener: (ev: { data: unknown }) => void): void;
      };
    };
  }
}
