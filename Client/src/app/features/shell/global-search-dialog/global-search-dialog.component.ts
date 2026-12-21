import { A11yModule } from '@angular/cdk/a11y';
import {
  Component,
  ElementRef,
  OnInit,
  afterNextRender,
  computed,
  inject,
  signal,
  viewChild,
} from '@angular/core';
import { FormControl, ReactiveFormsModule } from '@angular/forms';
import { toSignal } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { MatDialog, MatDialogRef } from '@angular/material/dialog';
import { MatIconModule } from '@angular/material/icon';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatSnackBar } from '@angular/material/snack-bar';
import { Router } from '@angular/router';
import { startWith } from 'rxjs';
import { TodoItemDto } from '../../../core/models/todo.models';
import { AccountService } from '../../../core/services/account/account.service';
import { ThemeService } from '../../../core/services/theme/theme.service';
import { TodoService } from '../../../core/services/todo/todo.service';
import {
  TodoDialogComponent,
  TodoDialogData,
  TodoDialogResult,
} from '../../dashboard/todo-dialog/todo-dialog.component';

export interface SearchResultItem {
  readonly id: string;
  readonly type: 'action' | 'task';
  readonly title: string;
  readonly subtitle: string;
  readonly icon: string;
  readonly actionId?: 'new-task' | 'dashboard' | 'theme' | 'account';
  readonly todo?: TodoItemDto;
}

@Component({
  imports: [
    A11yModule,
    ReactiveFormsModule,
    MatButtonModule,
    MatIconModule,
    MatProgressSpinnerModule,
  ],
  selector: 'app-global-search-dialog',
  templateUrl: './global-search-dialog.component.html',
  styleUrl: './global-search-dialog.component.scss',
  host: {
    '(keydown.arrowdown)': 'onArrowDown($event)',
    '(keydown.arrowup)': 'onArrowUp($event)',
    '(keydown.enter)': 'onEnter($event)',
  },
})
export class GlobalSearchDialogComponent implements OnInit {
  protected readonly dialogRef = inject(MatDialogRef<GlobalSearchDialogComponent>);
  private readonly hostRef = inject(ElementRef<HTMLElement>);
  private readonly router = inject(Router);
  private readonly dialog = inject(MatDialog);
  private readonly snackBar = inject(MatSnackBar);
  private readonly todoService = inject(TodoService);
  private readonly themeService = inject(ThemeService);
  private readonly accountService = inject(AccountService);

  private readonly searchInputRef = viewChild<ElementRef<HTMLInputElement>>('searchInput');

  protected readonly searchControl = new FormControl<string>('', { nonNullable: true });
  protected readonly searchQuery = toSignal(
    this.searchControl.valueChanges.pipe(startWith(this.searchControl.value)),
    { initialValue: '' },
  );

  protected readonly isLoading = signal<boolean>(true);
  protected readonly activeIndex = signal<number>(0);
  protected readonly todos = signal<TodoItemDto[]>([]);

  protected readonly quickActions: readonly SearchResultItem[] = [
    {
      id: 'action-new-task',
      type: 'action',
      actionId: 'new-task',
      title: 'New Task',
      subtitle: 'Create a new task item',
      icon: 'add_task',
    },
    {
      id: 'action-dashboard',
      type: 'action',
      actionId: 'dashboard',
      title: 'My Tasks',
      subtitle: 'View and filter your task board',
      icon: 'checklist',
    },
    {
      id: 'action-theme',
      type: 'action',
      actionId: 'theme',
      title: 'Customize Theme...',
      subtitle: 'Switch palette, color scheme, and font',
      icon: 'palette',
    },
    {
      id: 'action-account',
      type: 'action',
      actionId: 'account',
      title: 'Account Settings',
      subtitle: 'Manage profile, tokens, notifications, and users',
      icon: 'manage_accounts',
    },
  ];

  protected readonly matchedActions = computed<readonly SearchResultItem[]>(() => {
    const query = this.searchQuery().trim().toLowerCase();
    if (!query) {
      return this.quickActions;
    }
    return this.quickActions.filter(
      (action) =>
        action.title.toLowerCase().includes(query) || action.subtitle.toLowerCase().includes(query),
    );
  });

  protected readonly matchedTasks = computed<readonly SearchResultItem[]>(() => {
    const query = this.searchQuery().trim().toLowerCase();
    const items = this.todos();
    const filtered = !query
      ? items.slice(0, 6)
      : items.filter((todo) => {
          const statusLabel = todo.isCompleted ? 'completed' : 'active';
          return (
            todo.title.toLowerCase().includes(query) ||
            (todo.description?.toLowerCase().includes(query) ?? false) ||
            statusLabel.includes(query)
          );
        });

    return filtered.map((todo) => ({
      id: `task-${todo.id}`,
      type: 'task' as const,
      title: todo.title,
      subtitle: todo.description?.trim()
        ? `${todo.isCompleted ? 'Completed' : 'Active'} • ${todo.description}`
        : todo.isCompleted
          ? 'Completed task'
          : 'Active task',
      icon: todo.isCompleted ? 'task_alt' : 'radio_button_unchecked',
      todo,
    }));
  });

  protected readonly searchResults = computed<readonly SearchResultItem[]>(() => [
    ...this.matchedActions(),
    ...this.matchedTasks(),
  ]);

  constructor() {
    afterNextRender(() => {
      this.searchInputRef()?.nativeElement.focus();
    });
  }

  ngOnInit(): void {
    this.loadTodos();
  }

  private loadTodos(): void {
    this.isLoading.set(true);
    this.todoService.getTodos().subscribe({
      next: (list) => {
        this.todos.set(list);
        this.isLoading.set(false);
        this.clampActiveIndex();
      },
      error: () => {
        this.isLoading.set(false);
      },
    });
  }

  onArrowDown(event: Event): void {
    event.preventDefault();
    const count = this.searchResults().length;
    if (count > 0) {
      this.activeIndex.update((i) => (i + 1) % count);
      this.scrollActiveIntoView();
    }
  }

  onArrowUp(event: Event): void {
    event.preventDefault();
    const count = this.searchResults().length;
    if (count > 0) {
      this.activeIndex.update((i) => (i - 1 + count) % count);
      this.scrollActiveIntoView();
    }
  }

  clearSearch(): void {
    this.searchControl.setValue('');
    this.activeIndex.set(0);
    this.searchInputRef()?.nativeElement.focus();
  }

  onEnter(event: Event): void {
    const target = event.target as HTMLElement | null;
    if (target?.tagName === 'BUTTON') {
      return;
    }
    const results = this.searchResults();
    const index = this.activeIndex();
    if (index >= 0 && index < results.length) {
      event.preventDefault();
      this.selectResult(results[index]);
    }
  }

  selectResult(item: SearchResultItem): void {
    this.dialogRef.close();

    if (item.type === 'action') {
      switch (item.actionId) {
        case 'new-task':
          this.openCreateTodoDialog();
          break;
        case 'dashboard':
          void this.router.navigate(['/dashboard']);
          break;
        case 'theme':
          this.themeService.openThemeSettingsDialog();
          break;
        case 'account':
          this.accountService.openAccountSettingsDialog();
          break;
      }
      return;
    }

    if (item.todo) {
      this.openEditTodoDialog(item.todo);
    }
  }

  private openCreateTodoDialog(): void {
    const createRef = this.dialog.open<TodoDialogComponent, TodoDialogData, TodoDialogResult>(
      TodoDialogComponent,
      {
        width: '480px',
        maxWidth: '95vw',
      },
    );

    createRef.afterClosed().subscribe((result) => {
      if (!result) {
        return;
      }
      this.todoService.createTodo(result).subscribe({
        next: (created) => {
          this.todoService.notifyTodosChanged();
          this.snackBar.open(`Task "${created.title}" created`, 'Close', { duration: 3000 });
          void this.router.navigate(['/dashboard']);
        },
        error: (err) => {
          this.snackBar.open(err?.error?.detail || 'Failed to create task', 'Close', {
            duration: 4000,
          });
        },
      });
    });
  }

  private openEditTodoDialog(todo: TodoItemDto): void {
    const editRef = this.dialog.open<TodoDialogComponent, TodoDialogData, TodoDialogResult>(
      TodoDialogComponent,
      {
        width: '480px',
        maxWidth: '95vw',
        data: { todo },
      },
    );

    editRef.afterClosed().subscribe((result) => {
      if (!result) {
        return;
      }
      this.todoService
        .updateTodo(todo.id, {
          title: result.title,
          description: result.description,
          isCompleted: todo.isCompleted,
        })
        .subscribe({
          next: (updated) => {
            this.todoService.notifyTodosChanged();
            this.snackBar.open(`Task "${updated.title}" updated`, 'Close', { duration: 3000 });
            void this.router.navigate(['/dashboard']);
          },
          error: (err) => {
            this.snackBar.open(err?.error?.detail || 'Failed to update task', 'Close', {
              duration: 4000,
            });
          },
        });
    });
  }

  private clampActiveIndex(): void {
    const total = this.searchResults().length;
    if (total === 0) {
      this.activeIndex.set(0);
    } else if (this.activeIndex() >= total) {
      this.activeIndex.set(0);
    }
  }

  private scrollActiveIntoView(): void {
    setTimeout(() => {
      const el = this.hostRef.nativeElement.querySelector(
        '.result-item.active',
      ) as HTMLElement | null;
      if (typeof el?.scrollIntoView === 'function') {
        el.scrollIntoView({ block: 'nearest' });
      }
    }, 0);
  }
}
