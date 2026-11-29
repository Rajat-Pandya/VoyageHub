import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { signal } from '@angular/core';
import { of, throwError } from 'rxjs';
import { vi } from 'vitest';
import { Settings } from './settings';
import { AuthService, PRESET_PERSONAS } from '../services/auth.service';

describe('Settings', () => {
  let component: Settings;
  let fixture: ComponentFixture<Settings>;
  let isAdminSig = signal(false);
  let authServiceMock: {
    currentUser: ReturnType<typeof signal>;
    isAdmin: ReturnType<typeof signal<boolean>>;
    updateProfile: ReturnType<typeof vi.fn>;
    changePassword: ReturnType<typeof vi.fn>;
  };

  beforeEach(async () => {
    isAdminSig = signal(false);
    authServiceMock = {
      currentUser: signal({ ...PRESET_PERSONAS[0] }),
      isAdmin: isAdminSig,
      updateProfile: vi.fn().mockReturnValue(of({ success: true, message: 'Profile saved!' })),
      changePassword: vi.fn().mockReturnValue(of({ success: true, message: 'Password updated!' }))
    };

    await TestBed.configureTestingModule({
      imports: [Settings],
      providers: [
        provideRouter([]),
        { provide: AuthService, useValue: authServiceMock }
      ]
    }).compileComponents();

    fixture = TestBed.createComponent(Settings);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });

  it('syncs user fields on init and switches tabs', () => {
    expect(component.fullname).toBe(PRESET_PERSONAS[0].fullname);
    component.setTab('security');
    expect(component.activeTab()).toBe('security');
    component.syncFromUser(null);
  });

  it('blocks non-admin saveProfile, validates name, and saves for admin', () => {
    component.saveProfile();
    expect(component.toastMessage()).toContain('System Administrator');

    isAdminSig.set(true);
    component.fullname = '  ';
    component.saveProfile();
    expect(component.toastMessage()).toBe('Please enter your full name.');

    component.fullname = 'Ananya Verma';
    component.saveProfile();
    expect(authServiceMock.updateProfile).toHaveBeenCalled();
    expect(component.toastMessage()).toBe('Profile saved!');

    authServiceMock.updateProfile.mockReturnValueOnce(throwError(() => new Error('Offline')));
    component.saveProfile();
    expect(component.toastMessage()).toBe('Profile saved locally.');
  });

  it('saves notification preferences and handles fallback', () => {
    component.saveNotifications();
    expect(component.toastMessage()).toBe('Notification preferences updated!');

    authServiceMock.updateProfile.mockReturnValueOnce(throwError(() => new Error('Offline')));
    component.saveNotifications();
    expect(component.toastMessage()).toBe('Notification preferences updated locally.');
  });

  it('validates and submits changePassword', () => {
    component.currentPassword = '';
    component.changePassword();
    expect(component.passwordError).toBe('Please enter your current password.');

    component.currentPassword = 'OldPassword1!';
    component.newPassword = '123';
    component.changePassword();
    expect(component.passwordError).toBe('New password must be at least 6 characters.');

    component.newPassword = 'NewPassword1!';
    component.confirmPassword = 'OtherPassword1!';
    component.changePassword();
    expect(component.passwordError).toBe('New password and confirmation do not match.');

    const router = TestBed.inject(Router);
    const navSpy = vi.spyOn(router, 'navigate').mockResolvedValue(true);
    component.confirmPassword = 'NewPassword1!';
    component.changePassword();
    expect(authServiceMock.changePassword).toHaveBeenCalledWith('OldPassword1!', 'NewPassword1!');
    expect(navSpy).toHaveBeenCalledWith(['/login']);

    authServiceMock.changePassword.mockReturnValueOnce(throwError(() => new Error('Wrong password')));
    component.currentPassword = 'Bad';
    component.newPassword = 'NewPassword1!';
    component.confirmPassword = 'NewPassword1!';
    component.changePassword();
    expect(component.passwordError).toBe('Wrong password');
  });
});
