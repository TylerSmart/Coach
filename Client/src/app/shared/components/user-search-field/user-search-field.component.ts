import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  ElementRef,
  OnInit,
  computed,
  forwardRef,
  inject,
  input,
  output,
  signal,
  viewChild,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ControlValueAccessor, NG_VALUE_ACCESSOR } from '@angular/forms';
import {
  MatAutocompleteModule,
  MatAutocompleteSelectedEvent,
  MatAutocompleteTrigger,
} from '@angular/material/autocomplete';
import { MatButtonModule } from '@angular/material/button';
import { ErrorStateMatcher } from '@angular/material/core';
import {
  MatFormFieldAppearance,
  MatFormFieldModule,
  SubscriptSizing,
} from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { Subject, catchError, defer, map, of, switchMap, timer } from 'rxjs';
import { UserDirectoryEntryDto } from '../../../core/models/account.models';
import { AccountService } from '../../../core/services/account/account.service';

const UUID_REGEX = /^[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}$/;

interface SearchRequest {
  query: string;
  immediate: boolean;
}

@Component({
  selector: 'app-user-search-field',
  templateUrl: './user-search-field.component.html',
  styleUrl: './user-search-field.component.scss',
  host: {
    '(click)': 'onHostClick($event)',
  },
  providers: [
    {
      provide: NG_VALUE_ACCESSOR,
      useExisting: forwardRef(() => UserSearchFieldComponent),
      multi: true,
    },
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    MatFormFieldModule,
    MatInputModule,
    MatAutocompleteModule,
    MatButtonModule,
    MatIconModule,
    MatProgressSpinnerModule,
  ],
})
export class UserSearchFieldComponent implements OnInit, ControlValueAccessor {
  private readonly accountService = inject(AccountService);
  private readonly destroyRef = inject(DestroyRef);

  readonly label = input<string>('Username or email');
  readonly placeholder = input<string>('Search by username or email...');
  readonly hint = input<string>('');
  readonly errorMessage = input<string>('');
  readonly showError = input<boolean>(false);
  readonly appearance = input<MatFormFieldAppearance>('outline');
  readonly subscriptSizing = input<SubscriptSizing>('dynamic');
  readonly compact = input<boolean>(false);
  readonly required = input<boolean>(false);
  readonly disabledInput = input<boolean>(false);
  readonly includeSelf = input<boolean>(false);
  readonly limit = input<number>(10);
  readonly debounceMs = input<number>(180);
  readonly valueMode = input<'identifier' | 'userId'>('identifier');
  readonly clearOnSelect = input<boolean>(false);
  readonly excludeUserIds = input<readonly string[]>([]);
  readonly excludeUsernames = input<readonly string[]>([]);
  readonly priorityUsers = input<readonly UserDirectoryEntryDto[]>([]);
  readonly inputTestId = input<string>('');
  readonly ariaLabel = input<string>('');
  readonly emptyMessage = input<string>('No matching users found');

  readonly userSelected = output<UserDirectoryEntryDto>();

  readonly inputRef = viewChild<ElementRef<HTMLInputElement>>('inputRef');
  readonly trigger = viewChild<MatAutocompleteTrigger>('autoTrigger');

  protected readonly searchInputText = signal<string>('');
  protected readonly selectedUser = signal<UserDirectoryEntryDto | null>(null);
  protected readonly results = signal<readonly UserDirectoryEntryDto[]>([]);
  protected readonly isLoading = signal<boolean>(false);
  protected readonly hasSearched = signal<boolean>(false);
  private readonly isControlDisabled = signal<boolean>(false);

  private readonly searchTrigger$ = new Subject<SearchRequest>();
  private onChange: (value: string) => void = () => undefined;
  private onTouched: () => void = () => undefined;

  protected readonly disabled = computed(() => this.disabledInput() || this.isControlDisabled());

  protected readonly errorStateMatcher: ErrorStateMatcher = {
    isErrorState: () => this.showError(),
  };

  protected readonly displayUser = (value: UserDirectoryEntryDto | string | null): string => {
    if (!value) {
      return '';
    }
    if (typeof value === 'string') {
      return value;
    }
    if (this.clearOnSelect()) {
      return '';
    }
    return this.formatUserLabel(value);
  };

  protected readonly filteredOptions = computed(() => {
    const query = this.searchInputText().trim().toLowerCase();
    const excludedIds = new Set(this.excludeUserIds().map((id) => id.toLowerCase()));
    const excludedNames = new Set(this.excludeUsernames().map((name) => name.trim().toLowerCase()));
    const maxItems = Math.max(1, this.limit());

    const merged: UserDirectoryEntryDto[] = [];
    const seenIds = new Set<string>();

    const matchesExclusion = (user: UserDirectoryEntryDto): boolean =>
      excludedIds.has(user.id.toLowerCase()) ||
      excludedNames.has(user.username.trim().toLowerCase());

    for (const user of this.priorityUsers()) {
      if (merged.length >= maxItems) {
        break;
      }
      if (matchesExclusion(user) || seenIds.has(user.id)) {
        continue;
      }
      if (
        query.length > 0 &&
        !user.username.toLowerCase().includes(query) &&
        !user.email.toLowerCase().includes(query)
      ) {
        continue;
      }
      seenIds.add(user.id);
      merged.push(user);
    }

    for (const user of this.results()) {
      if (merged.length >= maxItems) {
        break;
      }
      if (matchesExclusion(user) || seenIds.has(user.id)) {
        continue;
      }
      seenIds.add(user.id);
      merged.push(user);
    }

    return merged;
  });

  ngOnInit(): void {
    this.searchTrigger$
      .pipe(
        switchMap(({ query, immediate }) =>
          (immediate ? of(query) : timer(this.debounceMs()).pipe(map(() => query))).pipe(
            switchMap((resolvedQuery) =>
              defer(() => {
                this.isLoading.set(true);
                const fetchLimit = Math.min(
                  25,
                  Math.max(1, this.limit()) +
                    this.excludeUserIds().length +
                    this.excludeUsernames().length,
                );
                return this.accountService
                  .searchUsers(resolvedQuery, {
                    limit: fetchLimit,
                    includeSelf: this.includeSelf(),
                  })
                  .pipe(catchError(() => of([] as readonly UserDirectoryEntryDto[])));
              }),
            ),
          ),
        ),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((users) => {
        this.results.set(users);
        this.isLoading.set(false);
        this.hasSearched.set(true);
      });
  }

  writeValue(value: string | null): void {
    const raw = value ?? '';
    if (!raw) {
      this.selectedUser.set(null);
      this.searchInputText.set('');
      this.syncNativeInput('');
      return;
    }

    if (this.valueMode() === 'userId') {
      const known =
        this.priorityUsers().find((u) => u.id === raw) ??
        this.results().find((u) => u.id === raw) ??
        (this.selectedUser()?.id === raw ? this.selectedUser() : null);

      if (known) {
        this.selectedUser.set(known);
        const formatted = this.formatUserLabel(known);
        this.searchInputText.set(formatted);
        this.syncNativeInput(formatted);
      } else {
        this.selectedUser.set(null);
        this.searchInputText.set(raw);
        this.syncNativeInput(raw);
      }
      return;
    }

    const existing = this.selectedUser();
    if (existing && existing.username !== raw) {
      this.selectedUser.set(null);
    }
    this.searchInputText.set(raw);
    this.syncNativeInput(raw);
  }

  registerOnChange(fn: (value: string) => void): void {
    this.onChange = fn;
  }

  registerOnTouched(fn: () => void): void {
    this.onTouched = fn;
  }

  setDisabledState(isDisabled: boolean): void {
    this.isControlDisabled.set(isDisabled);
  }

  protected onHostClick(event: MouseEvent): void {
    const target = event.target as HTMLElement | null;
    if (
      target?.closest(
        '.user-search-clear-btn, mat-option, .mat-mdc-autocomplete-panel, .cdk-overlay-pane',
      )
    ) {
      return;
    }
    if (this.disabled()) {
      return;
    }
    this.inputRef()?.nativeElement.focus();
    this.openAndSearch(this.selectedUser() ? '' : this.searchInputText(), true);
  }

  protected onInputKeydownArrowDown(): void {
    if (this.disabled()) {
      return;
    }
    const trig = this.trigger();
    if (trig && !trig.panelOpen) {
      this.openAndSearch(this.selectedUser() ? '' : this.searchInputText(), true);
    }
  }

  protected onInput(event: Event): void {
    if (this.disabled()) {
      return;
    }
    const text = (event.target as HTMLInputElement).value;
    this.searchInputText.set(text);
    this.selectedUser.set(null);

    if (this.valueMode() === 'userId') {
      const trimmed = text.trim();
      this.onChange(UUID_REGEX.test(trimmed) ? trimmed : '');
    } else {
      this.onChange(text);
    }

    this.openAndSearch(text, false);
  }

  protected onBlur(): void {
    this.onTouched();
  }

  protected onOptionSelected(event: MatAutocompleteSelectedEvent): void {
    const user = event.option.value as UserDirectoryEntryDto | null;
    if (!user || typeof user === 'string') {
      return;
    }

    if (this.clearOnSelect()) {
      this.selectedUser.set(null);
      this.searchInputText.set('');
      this.syncNativeInput('');
      this.onChange('');
      this.onTouched();
      this.userSelected.emit(user);
      return;
    }

    this.selectedUser.set(user);
    const formatted = this.formatUserLabel(user);
    this.searchInputText.set(formatted);
    this.syncNativeInput(formatted);
    this.onChange(this.valueMode() === 'userId' ? user.id : user.username);
    this.onTouched();
    this.userSelected.emit(user);
  }

  protected clearInput(event: MouseEvent): void {
    event.stopPropagation();
    if (this.disabled()) {
      return;
    }
    this.selectedUser.set(null);
    this.searchInputText.set('');
    this.syncNativeInput('');
    this.onChange('');
    this.onTouched();
    this.inputRef()?.nativeElement.focus();
  }

  private openAndSearch(query: string, immediate: boolean): void {
    const trig = this.trigger();
    if (trig && !trig.panelOpen) {
      trig.openPanel();
    }
    this.searchTrigger$.next({ query, immediate });
  }

  private formatUserLabel(user: UserDirectoryEntryDto): string {
    return this.valueMode() === 'userId' ? `${user.username} (${user.email})` : user.username;
  }

  private syncNativeInput(value: string): void {
    const native = this.inputRef()?.nativeElement;
    if (native && native.value !== value) {
      native.value = value;
    }
  }
}
