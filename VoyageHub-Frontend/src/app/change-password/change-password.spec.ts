import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { of, throwError } from 'rxjs';
import { vi } from 'vitest';
import { ChangePassword } from './change-password';
import { AuthService } from '../services/auth.service';

describe('ChangePassword', () => {
  let component: ChangePassword;
  let fixture: ComponentFixture<ChangePassword>;
  let authServiceMock: {
    changePassword: ReturnType<typeof vi.fn>;
    getRoleDefaultRoute: ReturnType<typeof vi.fn>;
  };
  let router: Router;

  beforeEach(async () => {
    authServiceMock = {
      changePassword: vi.fn().mockReturnValue(of({ success: true, message: 'OK' })),
      getRoleDefaultRoute: vi.fn().mockReturnValue('/dashboard')
    };

    await TestBed.configureTestingModule({
      imports: [ChangePassword],
      providers: [
        provideRouter([]),
        { provide: AuthService, useValue: authServiceMock }
      ]
    }).compileComponents();

    fixture = TestBed.createComponent(ChangePassword);
    component = fixture.componentInstance;
    router = TestBed.inject(Router);
    fixture.detectChanges();
  });

  it('rejects missing or short passwords without calling API', () => {
    component.currentPassword = '';
    component.newPassword = '';
    component.submit();
    expect(component.errorMessage()).toBe('Current and new passwords are required.');

    component.currentPassword = 'TempPassword1!';
    component.newPassword = '123';
    component.confirmPassword = '123';
    component.submit();
    expect(component.errorMessage()).toBe('New password must be at least 6 characters long.');
    expect(authServiceMock.changePassword).not.toHaveBeenCalled();
  });

  it('rejects mismatched passwords without calling API', () => {
    component.currentPassword = 'TempPassword1!';
    component.newPassword = 'NewPassword1!';
    component.confirmPassword = 'DifferentPassword1!';
    component.submit();

    expect(component.errorMessage()).toContain('do not match');
    expect(authServiceMock.changePassword).not.toHaveBeenCalled();
  });

  it('submits valid password change and navigates to default route', () => {
    const navSpy = vi.spyOn(router, 'navigate').mockResolvedValue(true);
    component.currentPassword = 'TempPassword1!';
    component.newPassword = 'NewPassword1!';
    component.confirmPassword = 'NewPassword1!';
    component.submit();

    expect(authServiceMock.changePassword).toHaveBeenCalledWith('TempPassword1!', 'NewPassword1!');
    expect(navSpy).toHaveBeenCalledWith(['/dashboard']);
  });

  it('shows backend error on failure', () => {
    authServiceMock.changePassword.mockReturnValue(throwError(() => new Error('New password must be different from your temporary password.')));
    component.currentPassword = 'TempPassword1!';
    component.newPassword = 'TempPassword1!';
    component.confirmPassword = 'TempPassword1!';
    component.submit();

    expect(component.errorMessage()).toContain('different from your temporary password');
  });
});
