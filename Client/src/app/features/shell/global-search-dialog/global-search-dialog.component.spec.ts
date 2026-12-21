import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MatDialog, MatDialogRef } from '@angular/material/dialog';
import { MatSnackBar } from '@angular/material/snack-bar';
import { provideRouter, Router } from '@angular/router';
import { of } from 'rxjs';
import { TodoItemDto } from '../../../core/models/todo.models';
import { AccountService } from '../../../core/services/account/account.service';
import { ThemeService } from '../../../core/services/theme/theme.service';
import { TodoService } from '../../../core/services/todo/todo.service';
import { GlobalSearchDialogComponent } from './global-search-dialog.component';

describe('GlobalSearchDialogComponent', () => {
  let component: GlobalSearchDialogComponent;
  let fixture: ComponentFixture<GlobalSearchDialogComponent>;
  let mockDialogRef: { close: ReturnType<typeof vi.fn> };
  let mockDialog: { open: ReturnType<typeof vi.fn> };
  let mockTodoService: {
    getTodos: ReturnType<typeof vi.fn>;
    createTodo: ReturnType<typeof vi.fn>;
    updateTodo: ReturnType<typeof vi.fn>;
    notifyTodosChanged: ReturnType<typeof vi.fn>;
  };
  let mockThemeService: { openThemeSettingsDialog: ReturnType<typeof vi.fn> };
  let mockAccountService: { openAccountSettingsDialog: ReturnType<typeof vi.fn> };

  const sampleTodos: TodoItemDto[] = [
    {
      id: 't-1',
      title: 'Prepare Release Checklist',
      description: 'Audit UI consistency across apps',
      isCompleted: false,
      createdAt: '2026-12-01T00:00:00Z',
      modifiedAt: '2026-12-01T00:00:00Z',
    },
    {
      id: 't-2',
      title: 'Verify SQL Migrations',
      description: 'Run EF Core update',
      isCompleted: true,
      createdAt: '2026-12-02T00:00:00Z',
      modifiedAt: '2026-12-02T00:00:00Z',
    },
  ];

  beforeEach(async () => {
    mockDialogRef = { close: vi.fn() };
    mockDialog = {
      open: vi.fn().mockReturnValue({ afterClosed: () => of(undefined) }),
    };
    mockTodoService = {
      getTodos: vi.fn().mockReturnValue(of(sampleTodos)),
      createTodo: vi.fn(),
      updateTodo: vi.fn(),
      notifyTodosChanged: vi.fn(),
    };
    mockThemeService = { openThemeSettingsDialog: vi.fn() };
    mockAccountService = { openAccountSettingsDialog: vi.fn() };

    await TestBed.configureTestingModule({
      imports: [GlobalSearchDialogComponent],
      providers: [
        provideRouter([]),
        { provide: MatDialogRef, useValue: mockDialogRef },
        { provide: MatDialog, useValue: mockDialog },
        { provide: MatSnackBar, useValue: { open: vi.fn() } },
        { provide: TodoService, useValue: mockTodoService },
        { provide: ThemeService, useValue: mockThemeService },
        { provide: AccountService, useValue: mockAccountService },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(GlobalSearchDialogComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });

  it('loads tasks and displays quick actions and task results', () => {
    expect(component).toBeTruthy();
    expect(mockTodoService.getTodos).toHaveBeenCalled();

    const text = fixture.nativeElement.textContent;
    expect(text).toContain('New Task');
    expect(text).toContain('Prepare Release Checklist');
    expect(text).toContain('Verify SQL Migrations');
  });

  it('filters quick actions and tasks by query and shows empty state when unmatched', () => {
    component['searchControl'].setValue('Release');
    fixture.detectChanges();

    const hits = fixture.nativeElement.querySelectorAll('[data-testid="global-search-hit"]');
    expect(hits.length).toBe(1);
    expect(hits[0].textContent).toContain('Prepare Release Checklist');
    expect(
      fixture.nativeElement.querySelectorAll('[data-testid="global-search-quick-action"]').length,
    ).toBe(0);

    component['searchControl'].setValue('NonexistentTokenXYZ');
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('.empty-state')?.textContent).toContain(
      'NonexistentTokenXYZ',
    );
  });

  it('supports keyboard arrow navigation and activating theme/account quick actions', () => {
    const router = TestBed.inject(Router);
    vi.spyOn(router, 'navigate').mockResolvedValue(true);

    component.onArrowDown(new KeyboardEvent('keydown', { key: 'ArrowDown' }));
    expect(component['activeIndex']()).toBe(1);

    component.onEnter(new KeyboardEvent('keydown', { key: 'Enter' }));
    expect(mockDialogRef.close).toHaveBeenCalled();
    expect(router.navigate).toHaveBeenCalledWith(['/dashboard']);
  });
});
