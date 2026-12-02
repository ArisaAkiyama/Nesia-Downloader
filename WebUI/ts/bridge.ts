/* =========================================================================
 * NESIA DOWNLOADER V3 — TYPE-SAFE WEBVIEW2 <-> C# IPC BRIDGE
 * ========================================================================= */

import { IncomingHostMessage, OutgoingWebMessage } from './types.js';

interface PendingRequest {
  resolve: (value: unknown) => void;
  reject: (reason?: unknown) => void;
  timer: number;
}

export class HostBridge {
  private readonly eventHandlers = new Map<string, Array<(payload: unknown) => void>>();
  private readonly pendingRequests = new Map<string, PendingRequest>();
  private reqCounter = 0;

  constructor() {
    const handleIncoming = (raw: unknown): void => {
      if (!raw) return;
      let msg: IncomingHostMessage;
      if (typeof raw === 'string') {
        try {
          msg = JSON.parse(raw) as IncomingHostMessage;
        } catch {
          return;
        }
      } else {
        msg = raw as IncomingHostMessage;
      }

      if (!msg || typeof msg.type !== 'string') return;

      if (msg.requestId && this.pendingRequests.has(msg.requestId)) {
        const pending = this.pendingRequests.get(msg.requestId)!;
        this.pendingRequests.delete(msg.requestId);
        window.clearTimeout(pending.timer);
        if (msg.ok === false) {
          pending.reject(new Error(msg.error || 'Backend request failed.'));
        } else {
          pending.resolve(msg.payload);
        }
        return;
      }

      const handlers = this.eventHandlers.get(msg.type);
      if (handlers) {
        for (const fn of handlers) {
          try {
            fn(msg.payload);
          } catch {
            // Isolate listener errors
          }
        }
      }
    };

    if (window.chrome?.webview?.addEventListener) {
      window.chrome.webview.addEventListener('message', (ev) => {
        handleIncoming(ev.data);
      });
    }
  }

  public get isWebViewHost(): boolean {
    return typeof window.chrome?.webview?.postMessage === 'function';
  }

  public on<T = unknown>(eventType: string, callback: (payload: T) => void): void {
    const list = this.eventHandlers.get(eventType) ?? [];
    list.push(callback as (payload: unknown) => void);
    this.eventHandlers.set(eventType, list);
  }

  public send(message: OutgoingWebMessage): void {
    try {
      window.chrome?.webview?.postMessage(JSON.stringify(message));
    } catch {
      // Ignore outside WebView2 host
    }
  }

  public invoke<T = unknown>(type: string, payload?: unknown, timeoutMs = 120000): Promise<T> {
    if (!this.isWebViewHost) {
      return Promise.reject(new Error('Desktop host bridge is unavailable.'));
    }

    const requestId = `req-${Date.now()}-${++this.reqCounter}`;
    return new Promise<T>((resolve, reject) => {
      const timer = window.setTimeout(() => {
        if (this.pendingRequests.has(requestId)) {
          this.pendingRequests.delete(requestId);
          reject(new Error(`Request "${type}" timed out.`));
        }
      }, timeoutMs);

      this.pendingRequests.set(requestId, {
        resolve: resolve as (v: unknown) => void,
        reject,
        timer
      });

      this.send({ type, requestId, payload });
    });
  }

  public setWindowTheme(mode: 'light' | 'dark'): void {
    this.send({ type: 'ui:theme-changed', mode });
  }
}
