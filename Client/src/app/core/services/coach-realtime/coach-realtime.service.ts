import { DestroyRef, Service, effect, inject, signal } from '@angular/core';
import type * as signalR from '@microsoft/signalr';
import { Subject } from 'rxjs';
import { apiUrl } from '../../api/api-url';
import { AuthService } from '../auth/auth.service';

export interface CoachRealtimeNotification {
  eventType: string;
  timestampUtc: string;
  payload: unknown;
}

@Service()
export class CoachRealtimeService {
  private readonly authService = inject(AuthService);
  private readonly destroyRef = inject(DestroyRef);

  private hubConnection: signalR.HubConnection | null = null;
  private isDisconnecting = false;

  readonly isConnected = signal(false);
  readonly lastEvent = signal<CoachRealtimeNotification | null>(null);
  private readonly eventSubject = new Subject<CoachRealtimeNotification>();
  readonly events$ = this.eventSubject.asObservable();

  constructor() {
    effect(() => {
      const authenticated = this.authService.isAuthenticated();
      if (authenticated) {
        void this.ensureConnected();
      } else {
        void this.disconnect();
      }
    });

    this.destroyRef.onDestroy(() => {
      void this.disconnect();
    });
  }

  async ensureConnected(): Promise<void> {
    if (typeof window === 'undefined' || !this.authService.isAuthenticated()) {
      return;
    }

    if (this.hubConnection) {
      return;
    }

    const signalRModule = await import('@microsoft/signalr');
    const connection = new signalRModule.HubConnectionBuilder()
      .withUrl(apiUrl('/hubs/coach'), {
        accessTokenFactory: () => this.authService.token() ?? '',
      })
      .withAutomaticReconnect([0, 2000, 5000, 10000, 30000])
      .configureLogging(signalRModule.LogLevel.Warning)
      .build();

    connection.on('CoachEvent', (notification: CoachRealtimeNotification) => {
      this.lastEvent.set(notification);
      this.eventSubject.next(notification);
    });

    connection.onreconnected(() => {
      this.isConnected.set(true);
    });

    connection.onreconnecting(() => {
      this.isConnected.set(false);
    });

    connection.onclose(() => {
      this.isConnected.set(false);
      if (!this.isDisconnecting) {
        this.hubConnection = null;
      }
    });

    this.hubConnection = connection;
    try {
      await connection.start();
      this.isConnected.set(true);
    } catch {
      this.isConnected.set(false);
    }
  }

  async disconnect(): Promise<void> {
    const conn = this.hubConnection;
    if (!conn) {
      return;
    }

    this.isDisconnecting = true;
    this.hubConnection = null;
    this.isConnected.set(false);
    try {
      await conn.stop();
    } catch {
      // Ignore stop failures during teardown
    } finally {
      this.isDisconnecting = false;
    }
  }
}
