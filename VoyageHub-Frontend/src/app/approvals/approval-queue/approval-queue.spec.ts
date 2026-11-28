import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { of, throwError } from 'rxjs';
import { vi } from 'vitest';
import { ApprovalQueue } from './approval-queue';
import { VoyageService, ApprovalQueueItem } from '../../services/voyage.service';
import { AuthService } from '../../services/auth.service';

describe('ApprovalQueue', () => {
  let component: ApprovalQueue;
  let fixture: ComponentFixture<ApprovalQueue>;
  let voyageServiceMock: {
    getApprovalQueue: ReturnType<typeof vi.fn>;
    takeApprovalAction: ReturnType<typeof vi.fn>;
  };
  let router: Router;

  const sampleItem: ApprovalQueueItem = {
    stepId: 'step-1',
    requestId: 'req-1',
    requestCode: 'REQ-101',
    employeeName: 'Rohan Sharma',
    departmentName: 'Engineering',
    destination: 'Mumbai',
    purpose: 'Client meeting',
    travelDates: '2026-02-01 - 2026-02-03',
    budget: 12000,
    policyStatus: 'Compliant',
    status: 'Pending'
  };

  beforeEach(async () => {
    voyageServiceMock = {
      getApprovalQueue: vi.fn().mockReturnValue(of({
        items: [sampleItem],
        pendingTotal: 12000,
        avgResponseTimeHours: 4,
        policyCompliancePercent: 98
      })),
      takeApprovalAction: vi.fn().mockReturnValue(of({ success: true }))
    };

    await TestBed.configureTestingModule({
      imports: [ApprovalQueue],
      providers: [
        provideRouter([]),
        { provide: VoyageService, useValue: voyageServiceMock },
        { provide: AuthService, useValue: {} }
      ]
    }).compileComponents();

    fixture = TestBed.createComponent(ApprovalQueue);
    component = fixture.componentInstance;
    router = TestBed.inject(Router);
    fixture.detectChanges();
  });

  it('loads approval queue on init and handles error fallback', () => {
    expect(component.items().length).toBe(1);
    expect(component.pendingTotal()).toBe(12000);
    expect(component.policyCompliance()).toBe(98);

    voyageServiceMock.getApprovalQueue.mockReturnValueOnce(throwError(() => new Error('Fail')));
    component.loadQueue();
    expect(component.items()).toEqual([]);
    expect(component.isLoading()).toBe(false);
  });

  it('navigates to detail and handles approve/reject modal actions', () => {
    const navSpy = vi.spyOn(router, 'navigate').mockResolvedValue(true);
    component.viewDetail(sampleItem);
    expect(navSpy).toHaveBeenCalledWith(['/requests', 'req-1']);

    component.openActionModal(sampleItem, 'Approve');
    expect(component.selectedItem()).toBe(sampleItem);
    expect(component.actionComment).toContain('Approved');

    component.confirmAction();
    expect(voyageServiceMock.takeApprovalAction).toHaveBeenCalledWith('step-1', 'Approve', 'Approved for business needs.');
    expect(component.selectedItem()).toBeNull();

    voyageServiceMock.takeApprovalAction.mockReturnValueOnce(throwError(() => new Error('Err')));
    component.openActionModal(sampleItem, 'Reject');
    component.confirmAction();
    expect(component.selectedItem()).toBeNull();
  });
});
