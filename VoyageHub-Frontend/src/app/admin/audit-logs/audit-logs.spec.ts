import { ComponentFixture, TestBed } from '@angular/core/testing';
import { of, throwError } from 'rxjs';
import { vi } from 'vitest';
import { AuditLogs } from './audit-logs';
import { VoyageService } from '../../services/voyage.service';

describe('AuditLogs', () => {
  let component: AuditLogs;
  let fixture: ComponentFixture<AuditLogs>;
  let voyageServiceMock: { getAuditLogs: ReturnType<typeof vi.fn> };

  beforeEach(async () => {
    voyageServiceMock = {
      getAuditLogs: vi.fn().mockReturnValue(of([
        {
          id: 'log-1',
          timestamp: '2026-01-01T00:00:00Z',
          entityType: 'EMPLOYEE',
          action: 'Create',
          actor: 'Ananya Verma',
          changeDetail: 'Created account',
          severity: 'LOW'
        }
      ]))
    };

    await TestBed.configureTestingModule({
      imports: [AuditLogs],
      providers: [{ provide: VoyageService, useValue: voyageServiceMock }]
    }).compileComponents();

    fixture = TestBed.createComponent(AuditLogs);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });

  it('loads audit logs on init and handles error', () => {
    expect(component.logs().length).toBe(1);
    expect(component.isLoading()).toBe(false);

    voyageServiceMock.getAuditLogs.mockReturnValueOnce(throwError(() => new Error('Network error')));
    component.loadLogs();
    expect(component.isLoading()).toBe(false);
  });

  it('downloads audit logs as CSV', () => {
    const createObjUrl = vi.fn().mockReturnValue('blob:audit');
    vi.stubGlobal('URL', { createObjectURL: createObjUrl, revokeObjectURL: vi.fn() });
    component.downloadLogs();
    expect(createObjUrl).toHaveBeenCalled();
    vi.unstubAllGlobals();
  });
});
