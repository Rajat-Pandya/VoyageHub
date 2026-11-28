import '@angular/compiler';
import { describe, it, expect, beforeEach, vi } from 'vitest';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { of, throwError } from 'rxjs';

import { Login } from './login';
import { AuthService, PRESET_PERSONAS } from '../services/auth.service';

const TEST_CREDENTIAL = 'test-user-credential';

describe('Login', () => {
  let component: Login;
  let fixture: ComponentFixture<Login>;
  let router: Router;

  const mockAuthService = {
    loginUser: vi.fn().mockReturnValue(of({
      token: 'jwt-mock-token',
      user: PRESET_PERSONAS[0] // Rohan Sharma (Employee)
    })),
    forgotPassword: vi.fn().mockReturnValue(of({
      success: true,
      message: 'Reset token generated successfully',
      resetToken: 'test-token-123'
    }))
  };

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [Login],
      providers: [
        provideRouter([]),
        { provide: AuthService, useValue: mockAuthService }
      ],
    }).compileComponents();

    router = TestBed.inject(Router);
    fixture = TestBed.createComponent(Login);
    component = fixture.componentInstance;
    await fixture.whenStable();
  });

  it('should create', () => {
    expect(component).toBeTruthy();
  });

  it('should toggle password visibility signal', () => {
    expect(component.showPassword()).toBe(false);
    component.togglePasswordVisibility();
    expect(component.showPassword()).toBe(true);
    component.togglePasswordVisibility();
    expect(component.showPassword()).toBe(false);
  });

  it('should switch to forgot password mode and back', () => {
    expect(component.viewMode()).toBe('login');
    component.openForgotPassword();
    expect(component.viewMode()).toBe('forgot');
    component.backToLogin();
    expect(component.viewMode()).toBe('login');
  });

  it('should authenticate user and navigate on submitLogin', () => {
    const navSpy = vi.spyOn(router, 'navigate');
    component.email = 'rohan.sharma@voyagehub.in';
    component.password = TEST_CREDENTIAL;
    component.submitLogin();

    expect(mockAuthService.loginUser).toHaveBeenCalledWith('rohan.sharma@voyagehub.in', TEST_CREDENTIAL);
    expect(navSpy).toHaveBeenCalledWith(['/dashboard']);
  });

  it('should navigate manager to approvals on login', () => {
    mockAuthService.loginUser.mockReturnValueOnce(of({
      token: 'jwt-manager-token',
      user: PRESET_PERSONAS[1] // Priya Nair (Manager)
    }));
    const navSpy = vi.spyOn(router, 'navigate');
    component.email = 'priya.nair@voyagehub.in';
    component.password = TEST_CREDENTIAL;
    component.submitLogin();

    expect(navSpy).toHaveBeenCalledWith(['/approvals']);
  });

  it('should handle login error gracefully', () => {
    mockAuthService.loginUser.mockReturnValueOnce(throwError(() => new Error('Invalid corporate credentials')));
    component.submitLogin();

    expect(component.errorMessage()).toBe('Invalid corporate credentials');
    expect(component.isSubmitting()).toBe(false);
  });

  it('should validate empty email in submitForgotPassword', () => {
    component.forgotEmail = '   ';
    component.submitForgotPassword();

    expect(component.errorMessage()).toBe('Please enter your corporate email address.');
  });

  it('should redirect to /change-password when user has mustChangePassword set', () => {
    mockAuthService.loginUser.mockReturnValueOnce(of({
      token: 'jwt-temp-token',
      user: { ...PRESET_PERSONAS[0], mustChangePassword: true }
    }));
    const navSpy = vi.spyOn(router, 'navigate');
    component.email = 'rohan.sharma@voyagehub.in';
    component.password = TEST_CREDENTIAL;
    component.submitLogin();

    expect(navSpy).toHaveBeenCalledWith(['/change-password']);
  });

  it('should redirect Finance and Admin roles to their respective routes', () => {
    const navSpy = vi.spyOn(router, 'navigate');
    component.email = 'finance@voyagehub.in';
    component.password = TEST_CREDENTIAL;

    mockAuthService.loginUser.mockReturnValueOnce(of({
      token: 'jwt-fin',
      user: { ...PRESET_PERSONAS[0], role: 'Finance' }
    }));
    component.submitLogin();
    expect(navSpy).toHaveBeenCalledWith(['/expenses']);

    mockAuthService.loginUser.mockReturnValueOnce(of({
      token: 'jwt-adm',
      user: { ...PRESET_PERSONAS[0], role: 'Admin' }
    }));
    component.submitLogin();
    expect(navSpy).toHaveBeenCalledWith(['/policies']);
  });

  it('should handle submitForgotPassword success, error, and goToResetPassword', () => {
    const navSpy = vi.spyOn(router, 'navigate');
    component.forgotEmail = 'rohan.sharma@voyagehub.in';
    component.submitForgotPassword();

    expect(mockAuthService.forgotPassword).toHaveBeenCalledWith('rohan.sharma@voyagehub.in');
    expect(component.successMessage()).toBe('Reset token generated successfully');
    expect(component.devResetToken()).toBe('test-token-123');

    component.goToResetPassword(true);
    expect(navSpy).toHaveBeenCalledWith(['/reset-password'], {
      queryParams: { email: 'rohan.sharma@voyagehub.in', token: 'test-token-123' }
    });

    mockAuthService.forgotPassword.mockReturnValueOnce(throwError(() => new Error('Reset service unavailable')));
    component.submitForgotPassword();
    expect(component.errorMessage()).toBe('Reset service unavailable');
  });
});
