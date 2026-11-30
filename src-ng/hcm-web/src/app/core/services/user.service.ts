import { Injectable } from '@angular/core';
import { HttpClient, HttpParams } from '@angular/common/http';
import { Observable } from 'rxjs';
import { environment } from '../../../environments/environment';

export interface AssignableUser {
  id: string;
  fullName: string;
  email: string;
  roles: string[];
}

// ----- Admin user management models -----
export type UserStatusFilter = '' | 'active' | 'locked' | 'inactive';

export interface AdminUser {
  id: string;
  username: string;
  email: string;
  firstName: string;
  lastName: string;
  fullName: string;
  isActive: boolean;
  isLockedOut: boolean;
  isLockedByAdmin: boolean;   // locked by hand (no expiry) vs. timed lockout after failed sign-ins
  lockoutEnd: string | null;
  lastLoginAt: string | null;
  roles: string[];
  createdAt: string;
}

export interface AdminUserPage {
  totalCount: number;
  page: number;
  pageSize: number;
  items: AdminUser[];
}

export interface UserListFilter {
  search?: string;
  role?: string;
  status?: UserStatusFilter;
  page: number;
  pageSize: number;
}

export interface CreateUserRequest {
  username: string;
  email: string;
  firstName: string;
  lastName: string;
  password: string;
  roles: string[];
}

export interface UpdateUserRequest {
  email: string;
  firstName: string;
  lastName: string;
}

@Injectable({ providedIn: 'root' })
export class UserService {
  private readonly base = `${environment.apiUrl}/users`;

  constructor(private http: HttpClient) {}

  // Active users for assignment dropdowns (any signed-in role)
  getAssignable(): Observable<AssignableUser[]> {
    return this.http.get<AssignableUser[]>(`${this.base}/assignable`);
  }

  // ----- Admin only -----

  // One page of users; empty filters are left out of the query string
  list(filter: UserListFilter): Observable<AdminUserPage> {
    let params = new HttpParams().set('page', filter.page).set('pageSize', filter.pageSize);
    if (filter.search?.trim()) params = params.set('search', filter.search.trim());
    if (filter.role) params = params.set('role', filter.role);
    if (filter.status) params = params.set('status', filter.status);
    return this.http.get<AdminUserPage>(this.base, { params });
  }

  create(request: CreateUserRequest): Observable<AdminUser> {
    return this.http.post<AdminUser>(this.base, request);
  }

  update(id: string, request: UpdateUserRequest): Observable<AdminUser> {
    return this.http.put<AdminUser>(`${this.base}/${id}`, request);
  }

  setRoles(id: string, roles: string[]): Observable<AdminUser> {
    return this.http.post<AdminUser>(`${this.base}/${id}/roles`, { roles });
  }

  setActive(id: string, isActive: boolean): Observable<AdminUser> {
    return this.http.put<AdminUser>(`${this.base}/${id}/status`, { isActive });
  }

  lock(id: string): Observable<AdminUser> {
    return this.http.post<AdminUser>(`${this.base}/${id}/lock`, {});
  }

  unlock(id: string): Observable<AdminUser> {
    return this.http.post<AdminUser>(`${this.base}/${id}/unlock`, {});
  }

  resetPassword(id: string, newPassword: string): Observable<void> {
    return this.http.post<void>(`${this.base}/${id}/reset-password`, { newPassword });
  }
}
