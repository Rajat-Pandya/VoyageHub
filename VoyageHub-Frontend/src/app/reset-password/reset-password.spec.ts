import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ActivatedRoute, provideRouter, Router } from '@angular/router';
import { of, throwError } from 'rxjs';
import { vi } from 'vitest';
import { ResetPassword } from './reset-password';
import { AuthService } from '../services/auth.service';

describe('ResetPassword', () => {
  let component: ResetPassword;
  let fixture: ComponentFixture<ResetPassword>;
  let authServiceMock: {
    verifyResetToken: ReturnType<typeof vi.fn>;
    resetPassword: ReturnType<typeof vi.fn>;
  };
  let router: Router;

  const setup = async (queryParams: Record<string, string> = {}) => {
    authServiceMock = {
      verifyResetToken: vi.fn().mockReturnValue(of({ success: true, message: 'Valid' })),
      resetPassword: vi.fn().mockReturnValue(of({ success: true, message: 'Password reset' }))
    };

    await TestBed.configureTestingModule({
      imports: [ResetPassword],
      providers: [
        provideRouter([]),
        { provide: AuthService, useValue: authServiceMock },
        {
          provide: ActivatedRoute,
          useValue: {
            snapshot: {
              queryParamMap: {
                get: (key: string) => queryParams[key] ?? null
              }
            }
          }
        }
      ]
    }).compileComponents();

    fixture = TestBed.createComponent(ResetPassword);
    component = fixture.componentInstance;
    router = TestBed.inject(Router);
    fixture.detectChanges();
  };

  it('verifies token automatically when email and token query params are present', async () => {
    await setup({ email: 'rohan@voyagehub.in', token: 'tok-123' });
    expect(component.hasPrefilledLink()).toBe(true);
    expect(authServiceMock.verifyResetToken).toHaveBeenCalledWith('rohan@voyagehub.in', 'tok-123');
    expect(component.tokenInvalidError()).toBeNull();
  });

  it('sets tokenInvalidError when verifyResetToken fails', async () => {
    await setup();
    authServiceMock.verifyResetToken.mockReturnValueOnce(throwError(() => new Error('Expired token')));
    component.email = 'rohan@voyagehub.in';
    component.token = 'expired';
    (component as unknown as { verifyLinkToken: () => void }).verifyLinkToken();
    expect(component.tokenInvalidError()).toBe('Expired token');
  });

  it('validates email, token, password length, and confirmation mismatch', async () => {
    await setup();

    component.email = '  ';
    component.submitResetPassword();
    expect(component.errorMessage()).toBe('Corporate email address is required.');

    component.email = 'rohan@voyagehub.in';
    component.token = '  ';
    component.submitResetPassword();
    expect(component.errorMessage()).toBe('Recovery token is required.');

    component.token = 'tok-123';
    component.newPassword = '123';
    component.submitResetPassword();
    expect(component.errorMessage()).toBe('New password must be at least 6 characters long.');

    component.newPassword = 'NewPassword1!';
    component.confirmPassword = 'OtherPassword1!';
    component.submitResetPassword();
    expect(component.errorMessage()).toBe('Passwords do not match.');
  });

  it('submits resetPassword successfully and handles errors and navigation', async () => {
    await setup({ email: 'rohan@voyagehub.in', token: 'tok-123' });
    const navSpy = vi.spyOn(router, 'navigate').mockResolvedValue(true);

    component.newPassword = 'NewPassword1!';
    component.confirmPassword = 'NewPassword1!';
    component.submitResetPassword();
    expect(component.resetCompleted()).toBe(true);
    expect(component.successMessage()).toBe('Password reset');

    authServiceMock.resetPassword.mockReturnValueOnce(throwError(() => new Error('Reset failed')));
    component.submitResetPassword();
    expect(component.errorMessage()).toBe('Reset failed');

    component.goToLogin();
    expect(navSpy).toHaveBeenCalledWith(['/login']);
    component.requestNewLink();
    expect(navSpy).toHaveBeenCalledWith(['/forgot-password']);
  });
});
