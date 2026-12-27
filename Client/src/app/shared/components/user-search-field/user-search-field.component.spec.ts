import { Component, signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { FormControl, ReactiveFormsModule } from '@angular/forms';
import { of } from 'rxjs';
import { UserDirectoryEntryDto } from '../../../core/models/account.models';
import { AccountService } from '../../../core/services/account/account.service';
import { UserSearchFieldComponent } from './user-search-field.component';

@Component({
  imports: [ReactiveFormsModule, UserSearchFieldComponent],
  template: `
    <app-user-search-field
      [formControl]="control"
      [valueMode]="valueMode()"
      [clearOnSelect]="clearOnSelect()"
      [excludeUserIds]="excludeUserIds()"
      [excludeUsernames]="excludeUsernames()"
      [priorityUsers]="priorityUsers()"
      [debounceMs]="0"
      inputTestId="test-user-search"
      (userSelected)="lastSelected.set($event)"
    />
  `,
})
class TestHostComponent {
  readonly control = new FormControl('', { nonNullable: true });
  readonly valueMode = signal<'identifier' | 'userId'>('identifier');
  readonly clearOnSelect = signal<boolean>(false);
  readonly excludeUserIds = signal<readonly string[]>([]);
  readonly excludeUsernames = signal<readonly string[]>([]);
  readonly priorityUsers = signal<readonly UserDirectoryEntryDto[]>([]);
  readonly lastSelected = signal<UserDirectoryEntryDto | null>(null);
}

describe('UserSearchFieldComponent', () => {
  let fixture: ComponentFixture<TestHostComponent>;
  let host: TestHostComponent;
  let mockAccountService: { searchUsers: ReturnType<typeof vi.fn> };

  const alice: UserDirectoryEntryDto = {
    id: '11111111-1111-1111-1111-111111111111',
    username: 'alice',
    email: 'alice@example.com',
  };
  const bob: UserDirectoryEntryDto = {
    id: '22222222-2222-2222-2222-222222222222',
    username: 'bob',
    email: 'bob@example.com',
  };
  const charlie: UserDirectoryEntryDto = {
    id: '33333333-3333-3333-3333-333333333333',
    username: 'charlie',
    email: 'charlie@example.com',
  };

  beforeEach(async () => {
    mockAccountService = {
      searchUsers: vi.fn().mockReturnValue(of([alice, bob, charlie])),
    };

    await TestBed.configureTestingModule({
      imports: [TestHostComponent],
      providers: [{ provide: AccountService, useValue: mockAccountService }],
    }).compileComponents();

    fixture = TestBed.createComponent(TestHostComponent);
    host = fixture.componentInstance;
    fixture.detectChanges();
  });

  afterEach(() => {
    fixture.destroy();
  });

  function getInput(): HTMLInputElement {
    return fixture.nativeElement.querySelector(
      '[data-testid="test-user-search"]',
    ) as HTMLInputElement;
  }

  async function waitForDebounce(): Promise<void> {
    await new Promise((resolve) => setTimeout(resolve, 25));
    fixture.detectChanges();
  }

  it('searches immediately on click, excludes configured users, and prioritizes priorityUsers', async () => {
    host.priorityUsers.set([charlie]);
    host.excludeUserIds.set([bob.id]);
    host.excludeUsernames.set(['NonExistent']);
    fixture.detectChanges();

    getInput().click();
    fixture.detectChanges();
    await waitForDebounce();

    expect(mockAccountService.searchUsers).toHaveBeenCalledWith('', {
      limit: 12,
      includeSelf: false,
    });

    const options = Array.from(
      document.querySelectorAll('mat-option[data-testid^="user-search-option-"]'),
    ).map((el) => el.getAttribute('data-testid'));
    expect(options).toEqual(['user-search-option-charlie', 'user-search-option-alice']);
  });

  it('searches on debounced typing and selects username in identifier mode', async () => {
    mockAccountService.searchUsers.mockReturnValue(of([alice]));

    const input = getInput();
    input.value = 'ali';
    input.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    await waitForDebounce();

    expect(host.control.value).toBe('ali');
    expect(mockAccountService.searchUsers).toHaveBeenCalledWith('ali', {
      limit: 10,
      includeSelf: false,
    });

    const aliceOpt = document.querySelector(
      '[data-testid="user-search-option-alice"]',
    ) as HTMLElement | null;
    expect(aliceOpt).not.toBeNull();
    aliceOpt!.click();
    fixture.detectChanges();

    expect(host.control.value).toBe('alice');
    expect(input.value).toBe('alice');
    expect(host.lastSelected()).toEqual(alice);
  });

  it('sets userId as control value and formatted label in userId mode', async () => {
    host.valueMode.set('userId');
    fixture.detectChanges();

    const input = getInput();
    input.click();
    fixture.detectChanges();
    await waitForDebounce();

    const bobOpt = document.querySelector(
      '[data-testid="user-search-option-bob"]',
    ) as HTMLElement | null;
    bobOpt!.click();
    fixture.detectChanges();

    expect(host.control.value).toBe(bob.id);
    expect(input.value).toBe('bob (bob@example.com)');
  });

  it('clears native input and control value when clearOnSelect is enabled', async () => {
    host.clearOnSelect.set(true);
    fixture.detectChanges();

    const input = getInput();
    input.click();
    fixture.detectChanges();
    await waitForDebounce();

    const aliceOpt = document.querySelector(
      '[data-testid="user-search-option-alice"]',
    ) as HTMLElement | null;
    aliceOpt!.click();
    fixture.detectChanges();

    expect(host.control.value).toBe('');
    expect(input.value).toBe('');
    expect(host.lastSelected()).toEqual(alice);
  });

  it('syncs native input value on form reset and shows empty message when no matches found', async () => {
    mockAccountService.searchUsers.mockReturnValue(of([]));
    const input = getInput();
    input.value = 'nobody';
    input.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    await waitForDebounce();

    const empty = document.querySelector('[data-testid="user-search-empty"]');
    expect(empty?.textContent).toContain('No matching users found');

    host.control.reset('');
    fixture.detectChanges();
    expect(input.value).toBe('');
  });
});
