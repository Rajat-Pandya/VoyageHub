import '@angular/compiler';
import { describe, it, expect, beforeEach, afterEach } from 'vitest';
import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';

import { AuthService, PRESET_PERSONAS, getUserInitials } from './auth.service';

const TEST_CREDENTIAL = 'test-user-credential';
import { environment } from '../../environments/environment';

describe('AuthService', () => {
  let service: AuthService;
  let httpMock: HttpTestingController;

  beforeEach(() => {
    sessionStorage.clear();

    TestBed.configureTestingModule({
      providers: [
        AuthService,
        provideHttpClient(),
        provideHttpClientTesting()
      ]
    });

    service = TestBed.inject(AuthService);
    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    httpMock.verify();
    sessionStorage.clear();
  });

  it('should be created and have unauthenticated default state', () => {
    expect(service).toBeTruthy();
    expect(service.currentUser()).toBeNull();
    expect(service.isAuthenticated()).toBe(false);
    expect(service.userRole()).toBe('');
    expect(service.isAdmin()).toBe(false);
    expect(service.isManager()).toBe(false);
    expect(service.isFinance()).toBe(false);
    expect(service.isEmployee()).toBe(false);
  });

  describe('getRoleDefaultRoute', () => {
    it('should return correct route for each persona role', () => {
      expect(service.getRoleDefaultRoute('Manager')).toBe('/approvals');
      expect(service.getRoleDefaultRoute('Finance')).toBe('/expenses');
      expect(service.getRoleDefaultRoute('Admin')).toBe('/policies');
      expect(service.getRoleDefaultRoute('Employee')).toBe('/dashboard');
      expect(service.getRoleDefaultRoute('')).toBe('/dashboard');
    });
  });

  describe('loginUser', () => {
    it('should authenticate user, update signals and store session', () => {
      const mockUser = PRESET_PERSONAS[0];
      const mockResponse = {
        success: true,
        message: 'Login successful',
        token: 'mock-jwt-token-xyz',
        user: mockUser
      };

      service.loginUser('rohan.sharma@voyagehub.in', TEST_CREDENTIAL).subscribe((res) => {
        expect(res.success).toBe(true);
        expect(res.token).toBe('mock-jwt-token-xyz');
        expect(service.currentUser()?.email).toBe('rohan.sharma@voyagehub.in');
        expect(service.isAuthenticated()).toBe(true);
        expect(service.isEmployee()).toBe(true);
      });

      const req = httpMock.expectOne(`${environment.apiUrl}/auth/login`);
      expect(req.request.method).toBe('POST');
      expect(req.request.body).toEqual({
        email: 'rohan.sharma@voyagehub.in',
        password: TEST_CREDENTIAL
      });

      req.flush(mockResponse);
    });

    it('should handle error when login fails', () => {
      let errorMessage = '';

      service.loginUser('unknown@voyagehub.in', 'WrongPwd!').subscribe({
        next: () => {},
        error: (err: Error) => {
          errorMessage = err.message;
        }
      });

      const req = httpMock.expectOne(`${environment.apiUrl}/auth/login`);
      req.flush({ message: 'Invalid email or password.' }, { status: 401, statusText: 'Unauthorized' });

      expect(errorMessage).toBe('Invalid email or password.');
      expect(service.isAuthenticated()).toBe(false);
    });
  });

  describe('logout and session clearing', () => {
    it('should clear currentUser and session on logout', () => {
      const adminUser = PRESET_PERSONAS[3]; // Admin
      service.currentUser.set(adminUser);
      expect(service.isAuthenticated()).toBe(true);
      expect(service.isAdmin()).toBe(true);

      service.logout();

      expect(service.currentUser()).toBeNull();
      expect(service.isAuthenticated()).toBe(false);
      expect(service.isAdmin()).toBe(false);
    });
  });

  describe('updateProfile', () => {
    it('should update current user profile signals and make PUT request', () => {
      const initialUser = PRESET_PERSONAS[0];
      service.currentUser.set(initialUser);

      service.updateProfile({ homeCity: 'Bengaluru (BLR)' }).subscribe((res) => {
        expect(res.success).toBe(true);
      });

      const req = httpMock.expectOne(`${environment.apiUrl}/auth/profile`);
      expect(req.request.method).toBe('PUT');
      expect(req.request.body.homeCity).toBe('Bengaluru (BLR)');

      req.flush({ success: true, message: 'Profile updated' });

      expect(service.currentUser()?.homeCity).toBe('Bengaluru (BLR)');
    });
  });

  describe('changePassword', () => {
    it('should update currentUser and sessionStorage token on success', () => {
      service.currentUser.set({ ...PRESET_PERSONAS[0], id: 'u-1', mustChangePassword: true });

      service.changePassword('TempPass1!', 'NewSecurePass1!').subscribe((res) => {
        expect(res.success).toBe(true);
        expect(res.user?.mustChangePassword).toBe(false);
      });

      const req = httpMock.expectOne(`${environment.apiUrl}/auth/change-password`);
      expect(req.request.method).toBe('POST');
      expect(req.request.body).toEqual({
        userId: 'u-1',
        currentPassword: 'TempPass1!',
        newPassword: 'NewSecurePass1!'
      });

      req.flush({
        success: true,
        message: 'Password updated',
        token: 'new-jwt-token',
        user: { ...PRESET_PERSONAS[0], id: 'u-1', mustChangePassword: false }
      });

      expect(service.currentUser()?.mustChangePassword).toBe(false);
      expect(service.getToken()).toBe('new-jwt-token');
    });

    it('should propagate error message when changePassword fails', () => {
      service.currentUser.set({ ...PRESET_PERSONAS[0], id: 'u-1' });
      let receivedError: Error | undefined;

      service.changePassword('WrongPass', 'NewSecurePass1!').subscribe({
        error: (err: Error) => {
          receivedError = err;
        }
      });

      const req = httpMock.expectOne(`${environment.apiUrl}/auth/change-password`);
      req.flush({ message: 'Current password is incorrect.' }, { status: 400, statusText: 'Bad Request' });

      expect(receivedError?.message).toBe('Current password is incorrect.');
    });
  });

  describe('getToken', () => {
    it('should return null when no token is stored and return stored token when set', () => {
      sessionStorage.removeItem('voyage_token');
      expect(service.getToken()).toBeNull();

      sessionStorage.setItem('voyage_token', 'abc-123');
      expect(service.getToken()).toBe('abc-123');
    });
  });

  describe('forgotPassword, verifyResetToken, resetPassword and helpers', () => {
    it('should call forgotPassword, verifyResetToken and resetPassword endpoints', () => {
      service.forgotPassword('rohan@voyagehub.in').subscribe((res) => expect(res.success).toBe(true));
      const r1 = httpMock.expectOne(`${environment.apiUrl}/auth/forgot-password`);
      expect(r1.request.method).toBe('POST');
      r1.flush({ success: true, message: 'Sent' });

      service.verifyResetToken('rohan@voyagehub.in', 'tok-1').subscribe((res) => expect(res.success).toBe(true));
      const r2 = httpMock.expectOne(`${environment.apiUrl}/auth/verify-reset-token`);
      expect(r2.request.method).toBe('POST');
      r2.flush({ success: true, message: 'Valid' });

      service.resetPassword('rohan@voyagehub.in', 'tok-1', 'NewPass!99').subscribe((res) => expect(res.success).toBe(true));
      const r3 = httpMock.expectOne(`${environment.apiUrl}/auth/reset-password`);
      expect(r3.request.method).toBe('POST');
      r3.flush({ success: true, message: 'Reset' });
    });

    it('should map errors for forgotPassword, verifyResetToken and resetPassword', () => {
      let err1 = '';
      service.forgotPassword('a@b.c').subscribe({ error: (e: Error) => { err1 = e.message; } });
      httpMock.expectOne(`${environment.apiUrl}/auth/forgot-password`).flush({ message: 'Bad request' }, { status: 400, statusText: 'Bad Request' });
      expect(err1).toBe('Bad request');

      let err2 = '';
      service.verifyResetToken('a@b.c', 'bad').subscribe({ error: (e: Error) => { err2 = e.message; } });
      httpMock.expectOne(`${environment.apiUrl}/auth/verify-reset-token`).flush({ message: 'Expired' }, { status: 400, statusText: 'Bad Request' });
      expect(err2).toBe('Expired');

      let err3 = '';
      service.resetPassword('a@b.c', 'bad', '123456').subscribe({ error: (e: Error) => { err3 = e.message; } });
      httpMock.expectOne(`${environment.apiUrl}/auth/reset-password`).flush({ message: 'Invalid token' }, { status: 400, statusText: 'Bad Request' });
      expect(err3).toBe('Invalid token');
    });

    it('should handle updateProfile when unauthenticated and on HTTP fallback', () => {
      service.currentUser.set(null);
      let unauthErr = '';
      service.updateProfile({ homeCity: 'Delhi' }).subscribe({ error: (e: Error) => { unauthErr = e.message; } });
      expect(unauthErr).toBe('No user is currently logged in.');

      service.currentUser.set(PRESET_PERSONAS[0]);
      service.updateProfile({ homeCity: 'Pune' }).subscribe((res) => {
        expect(res.success).toBe(true);
        expect(res.user?.homeCity).toBe('Pune');
      });
      httpMock.expectOne(`${environment.apiUrl}/auth/profile`).flush('Server error', { status: 500, statusText: 'Error' });
    });

    it('should handle getUserInitials edge cases and network status 0 errors', () => {
      expect(getUserInitials('')).toBe('U');
      expect(getUserInitials('Rohan')).toBe('RO');

      let netErr1 = '';
      service.loginUser('a@b.c', 'p').subscribe({ error: (e: Error) => { netErr1 = e.message; } });
      httpMock.expectOne(`${environment.apiUrl}/auth/login`).error(new ProgressEvent('error'), { status: 0, statusText: 'Unknown Error' });
      expect(netErr1).toContain('Unable to connect');

      let netErr2 = '';
      service.changePassword('a', 'b').subscribe({ error: (e: Error) => { netErr2 = e.message; } });
      httpMock.expectOne(`${environment.apiUrl}/auth/change-password`).error(new ProgressEvent('error'), { status: 0, statusText: 'Unknown Error' });
      expect(netErr2).toContain('Unable to reach');

      let netErr3 = '';
      service.forgotPassword('a@b.c').subscribe({ error: (e: Error) => { netErr3 = e.message; } });
      httpMock.expectOne(`${environment.apiUrl}/auth/forgot-password`).error(new ProgressEvent('error'), { status: 0, statusText: 'Unknown Error' });
      expect(netErr3).toContain('Unable to reach');

      let netErr4 = '';
      service.verifyResetToken('a@b.c', 't').subscribe({ error: (e: Error) => { netErr4 = e.message; } });
      httpMock.expectOne(`${environment.apiUrl}/auth/verify-reset-token`).error(new ProgressEvent('error'), { status: 0, statusText: 'Unknown Error' });
      expect(netErr4).toContain('Unable to reach');

      let netErr5 = '';
      service.resetPassword('a@b.c', 't', '123456').subscribe({ error: (e: Error) => { netErr5 = e.message; } });
      httpMock.expectOne(`${environment.apiUrl}/auth/reset-password`).error(new ProgressEvent('error'), { status: 0, statusText: 'Unknown Error' });
      expect(netErr5).toContain('Unable to reach');
    });
  });
});
