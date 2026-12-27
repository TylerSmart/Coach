export interface AccountDto {
  id: string;
  email: string;
  username: string;
  hasPassword: boolean;
  externalProvider: string | null;
  themeSettings?: string | null;
  isAdmin?: boolean;
  role?: string;
}

export interface UpdateProfileRequest {
  username: string;
  email: string;
  currentPassword?: string | null;
}

export interface ChangePasswordRequest {
  currentPassword?: string | null;
  newPassword: string;
}

export interface UserDirectoryEntryDto {
  id: string;
  username: string;
  email: string;
}
