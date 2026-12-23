import { DestroyRef, Service, effect, inject, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import {
  OfflineCheckInMutationRequest,
  RecordHabitLogRequest,
  UpsertDailyCheckInRequest,
} from '../../models/coach.models';
import { AuthService } from '../auth/auth.service';
import { TodayService } from '../today/today.service';

const DB_NAME = 'coach-offline-outbox';
const STORE_NAME = 'mutations';

@Service()
export class OfflineCheckInQueueService {
  private readonly todayService = inject(TodayService);
  private readonly authService = inject(AuthService);
  private readonly destroyRef = inject(DestroyRef);

  private memoryFallback: OfflineCheckInMutationRequest[] = [];
  private isFlushing = false;

  readonly pendingCount = signal(0);
  readonly isSyncing = signal(false);
  readonly lastSyncError = signal<string | null>(null);

  private readonly onlineHandler = () => {
    void this.flushPending();
  };

  constructor() {
    if (typeof window !== 'undefined') {
      window.addEventListener('online', this.onlineHandler);
    }

    effect(() => {
      if (this.authService.isAuthenticated()) {
        void this.refreshCount().then(() => {
          if (typeof navigator === 'undefined' || navigator.onLine !== false) {
            void this.flushPending();
          }
        });
      }
    });

    this.authService.backendRecovered$.subscribe(() => {
      void this.flushPending();
    });

    this.destroyRef.onDestroy(() => {
      if (typeof window !== 'undefined') {
        window.removeEventListener('online', this.onlineHandler);
      }
    });
  }

  static generateMutationId(): string {
    if (typeof crypto !== 'undefined' && typeof crypto.randomUUID === 'function') {
      return `mut_${crypto.randomUUID()}`;
    }
    return `mut_${Date.now()}_${Math.random().toString(36).slice(2, 10)}`;
  }

  async enqueueHabitLog(habitId: string, request: RecordHabitLogRequest): Promise<string> {
    const mutationId = request.clientMutationId ?? OfflineCheckInQueueService.generateMutationId();
    const mutation: OfflineCheckInMutationRequest = {
      clientMutationId: mutationId,
      mutationType: 'HabitLog',
      habitId,
      habitLog: { ...request, clientMutationId: mutationId },
    };
    await this.putMutation(mutation);
    await this.refreshCount();
    return mutationId;
  }

  async enqueueDailyCheckIn(request: UpsertDailyCheckInRequest): Promise<string> {
    const mutationId = request.clientMutationId ?? OfflineCheckInQueueService.generateMutationId();
    const mutation: OfflineCheckInMutationRequest = {
      clientMutationId: mutationId,
      mutationType: 'DailyCheckIn',
      dailyCheckIn: { ...request, clientMutationId: mutationId },
    };
    await this.putMutation(mutation);
    await this.refreshCount();
    return mutationId;
  }

  async flushPending(): Promise<number> {
    if (this.isFlushing || !this.authService.isAuthenticated()) {
      return 0;
    }

    const items = await this.getAllMutations();
    if (items.length === 0) {
      this.pendingCount.set(0);
      return 0;
    }

    this.isFlushing = true;
    this.isSyncing.set(true);
    this.lastSyncError.set(null);
    let syncedCount = 0;

    try {
      const response = await firstValueFrom(
        this.todayService.syncOfflineBatch({ mutations: items }),
      );
      for (const result of response.results) {
        if (result.succeeded) {
          await this.deleteMutation(result.clientMutationId);
          syncedCount++;
        } else if (result.error) {
          this.lastSyncError.set(result.error);
        }
      }
      if (syncedCount > 0) {
        this.todayService.requestRefresh();
      }
    } catch {
      this.lastSyncError.set('Still offline — check-ins remain queued locally.');
    } finally {
      this.isFlushing = false;
      this.isSyncing.set(false);
      await this.refreshCount();
    }

    return syncedCount;
  }

  async refreshCount(): Promise<void> {
    const items = await this.getAllMutations();
    this.pendingCount.set(items.length);
  }

  private openDb(): Promise<IDBDatabase | null> {
    if (typeof indexedDB === 'undefined') {
      return Promise.resolve(null);
    }

    return new Promise((resolve) => {
      try {
        const req = indexedDB.open(DB_NAME, 1);
        req.onupgradeneeded = () => {
          const db = req.result;
          if (!db.objectStoreNames.contains(STORE_NAME)) {
            db.createObjectStore(STORE_NAME, { keyPath: 'clientMutationId' });
          }
        };
        req.onsuccess = () => resolve(req.result);
        req.onerror = () => resolve(null);
      } catch {
        resolve(null);
      }
    });
  }

  private async putMutation(item: OfflineCheckInMutationRequest): Promise<void> {
    const db = await this.openDb();
    if (!db) {
      this.memoryFallback = [
        ...this.memoryFallback.filter((m) => m.clientMutationId !== item.clientMutationId),
        item,
      ];
      return;
    }

    await new Promise<void>((resolve) => {
      const tx = db.transaction(STORE_NAME, 'readwrite');
      tx.objectStore(STORE_NAME).put(item);
      tx.oncomplete = () => {
        db.close();
        resolve();
      };
      tx.onerror = () => {
        db.close();
        resolve();
      };
    });
  }

  private async deleteMutation(id: string): Promise<void> {
    const db = await this.openDb();
    if (!db) {
      this.memoryFallback = this.memoryFallback.filter((m) => m.clientMutationId !== id);
      return;
    }

    await new Promise<void>((resolve) => {
      const tx = db.transaction(STORE_NAME, 'readwrite');
      tx.objectStore(STORE_NAME).delete(id);
      tx.oncomplete = () => {
        db.close();
        resolve();
      };
      tx.onerror = () => {
        db.close();
        resolve();
      };
    });
  }

  private async getAllMutations(): Promise<OfflineCheckInMutationRequest[]> {
    const db = await this.openDb();
    if (!db) {
      return [...this.memoryFallback];
    }

    return new Promise((resolve) => {
      const tx = db.transaction(STORE_NAME, 'readonly');
      const req = tx.objectStore(STORE_NAME).getAll();
      req.onsuccess = () => {
        const result = (req.result as OfflineCheckInMutationRequest[] | undefined) ?? [];
        db.close();
        resolve(result);
      };
      req.onerror = () => {
        db.close();
        resolve([]);
      };
    });
  }
}
