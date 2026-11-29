import '@angular/compiler';
import { describe, it, expect, beforeEach, afterEach } from 'vitest';
import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { VoyageService } from './voyage.service';

describe('VoyageService', () => {
  let service: VoyageService;
  let httpMock: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting(), VoyageService]
    });
    service = TestBed.inject(VoyageService);
    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    httpMock.verify();
  });

  it('calls my-policy and available policy departments endpoints', () => {
    service.getMyPolicy().subscribe();
    const r1 = httpMock.expectOne((req) => req.url.endsWith('/policies/my-policy'));
    expect(r1.request.method).toBe('GET');
    r1.flush({ id: '1' });

    service.getAvailablePolicyDepartments().subscribe();
    const r2 = httpMock.expectOne((req) => req.url.endsWith('/policies/departments'));
    expect(r2.request.method).toBe('GET');
    r2.flush(['IT']);
  });

  it('calls expense review and my-expenses endpoints with query params', () => {
    service.getPendingExpenses('Meals', true, 'Reimbursed').subscribe();
    const r1 = httpMock.expectOne((req) => req.url.endsWith('/expenses/pending'));
    expect(r1.request.params.get('category')).toBe('Meals');
    expect(r1.request.params.get('highPriorityOnly')).toBe('true');
    expect(r1.request.params.get('status')).toBe('Reimbursed');
    r1.flush({ totalPendingAmount: 0, pendingClaims: [] });

    service.getMyExpenses().subscribe();
    const r2 = httpMock.expectOne((req) => req.url.endsWith('/expenses/my-expenses'));
    expect(r2.request.method).toBe('GET');
    r2.flush([]);
  });

  it('calls createRequest, addSegment, addStay, submitExpense, and closeRequest', () => {
    service.createRequest({ destination: 'Pune', isInternational: false }).subscribe();
    const r1 = httpMock.expectOne((req) => req.url.endsWith('/travelrequests'));
    expect(r1.request.method).toBe('POST');
    r1.flush({ id: 'req-1' });

    service.addSegment('req-1', { mode: 'Flight' }).subscribe();
    const r2 = httpMock.expectOne((req) => req.url.endsWith('/travelrequests/req-1/segments'));
    expect(r2.request.method).toBe('POST');
    r2.flush({});

    service.addStay('req-1', { hotelName: 'Taj' }).subscribe();
    const r3 = httpMock.expectOne((req) => req.url.endsWith('/travelrequests/req-1/stays'));
    expect(r3.request.method).toBe('POST');
    r3.flush({});

    service.submitExpense({ requestId: 'req-1', category: 'Meals', amount: 500 }).subscribe();
    const r4 = httpMock.expectOne((req) => req.url.endsWith('/expenses'));
    expect(r4.request.method).toBe('POST');
    r4.flush({});

    service.closeRequest('req-1').subscribe();
    const r5 = httpMock.expectOne((req) => req.url.endsWith('/travelrequests/req-1/close'));
    expect(r5.request.method).toBe('POST');
    r5.flush({});
  });

  it('should call employee credential resend, batch CSV upload, and template download endpoints', () => {
    service.resendEmployeeCredentials('emp-1').subscribe((res) => {
      expect(res.id).toBe('emp-1');
    });
    const r1 = httpMock.expectOne((req) => req.url.endsWith('/employees/emp-1/resend-credentials'));
    expect(r1.request.method).toBe('POST');
    r1.flush({ id: 'emp-1', name: 'Rohan', email: 'rohan@voyagehub.in', role: 'Employee', createdAt: '2026-01-01' });

    const csvFile = new File(['Name,Email,Role\nA,a@voyagehub.in,Employee'], 'employees.csv', { type: 'text/csv' });
    service.batchUploadEmployees(csvFile).subscribe((res) => {
      expect(res.successCount).toBe(1);
    });
    const r2 = httpMock.expectOne((req) => req.url.endsWith('/employees/batch-upload'));
    expect(r2.request.method).toBe('POST');
    expect(r2.request.body instanceof FormData).toBe(true);
    r2.flush({ totalRows: 1, successCount: 1, failureCount: 0, errors: [] });

    service.downloadEmployeeCsvTemplate().subscribe((blob) => {
      expect(blob.size).toBeGreaterThan(0);
    });
    const r3 = httpMock.expectOne((req) => req.url.endsWith('/employees/csv-template'));
    expect(r3.request.method).toBe('GET');
    expect(r3.request.responseType).toBe('blob');
    r3.flush(new Blob(['Name,Email,Role\n'], { type: 'text/csv' }));
  });

  it('should cover request, approval, expense, policy, employee, analytics, audit, support, and proof helpers', () => {
    service.getRequests('Pending', 'BLR', 10, 'emp-1').subscribe();
    httpMock.expectOne((r) => r.url.endsWith('/travelrequests') && r.params.get('status') === 'Pending').flush([]);

    service.getDashboardStats('emp-1').subscribe();
    httpMock.expectOne((r) => r.url.endsWith('/travelrequests/stats') && r.params.get('employeeId') === 'emp-1').flush({});

    service.getRequestDetail('req-1').subscribe();
    httpMock.expectOne((r) => r.url.endsWith('/travelrequests/req-1')).flush({});

    service.cancelRequest('req-1').subscribe();
    httpMock.expectOne((r) => r.url.endsWith('/travelrequests/req-1') && r.method === 'DELETE').flush({});

    service.submitDraft('req-1').subscribe();
    httpMock.expectOne((r) => r.url.endsWith('/travelrequests/req-1/submit')).flush({});

    service.getApprovalQueue().subscribe();
    httpMock.expectOne((r) => r.url.endsWith('/approvals/queue')).flush({ items: [] });

    service.takeApprovalAction('step-1', 'Approve', 'OK').subscribe();
    httpMock.expectOne((r) => r.url.endsWith('/approvals/step-1/action')).flush({});

    service.resubmitExpense('exp-1', { requestId: 'req-1', category: 'Meals', amount: 100 }).subscribe();
    httpMock.expectOne((r) => r.url.endsWith('/expenses/exp-1/resubmit')).flush({});

    service.getPendingExpenses('Meals', true, 'Pending').subscribe();
    httpMock.expectOne((r) => r.url.endsWith('/expenses/pending') && r.params.get('category') === 'Meals').flush({ pendingClaims: [] });

    service.getMyReimbursementReports().subscribe();
    httpMock.expectOne((r) => r.url.endsWith('/expenses/my-reports')).flush([]);

    service.takeExpenseAction('exp-1', 'Reject', 'No receipt').subscribe();
    httpMock.expectOne((r) => r.url.endsWith('/expenses/exp-1/action')).flush({});

    service.batchPayout(['exp-1']).subscribe();
    httpMock.expectOne((r) => r.url.endsWith('/expenses/batch-payout')).flush({});

    service.exportPayoutCsv('Reimbursed').subscribe();
    httpMock.expectOne((r) => r.url.endsWith('/expenses/export-payout')).flush(new Blob(['a']));

    const file = new File(['x'], 'receipt.png', { type: 'image/png' });
    service.uploadExpenseProof(file).subscribe();
    httpMock.expectOne((r) => r.url.endsWith('/expenses/upload-proof')).flush({ success: true });

    service.attachExpenseProof('exp-1', file).subscribe();
    httpMock.expectOne((r) => r.url.endsWith('/expenses/exp-1/proof')).flush({ success: true });

    service.getPolicies().subscribe();
    httpMock.expectOne((r) => r.url.endsWith('/policies')).flush([]);

    service.createPolicy({ departmentName: 'IT' }).subscribe();
    httpMock.expectOne((r) => r.url.endsWith('/policies') && r.method === 'POST').flush({});

    service.updatePolicy('pol-1', { departmentName: 'IT' }).subscribe();
    httpMock.expectOne((r) => r.url.endsWith('/policies/pol-1') && r.method === 'PUT').flush({});

    service.deletePolicy('pol-1').subscribe();
    httpMock.expectOne((r) => r.url.endsWith('/policies/pol-1') && r.method === 'DELETE').flush({});

    service.getEmployees('rohan', 'Engineering', 'Employee').subscribe();
    httpMock.expectOne((r) => r.url.endsWith('/employees') && r.params.get('search') === 'rohan').flush([]);

    service.getEmployee('emp-1').subscribe();
    httpMock.expectOne((r) => r.url.endsWith('/employees/emp-1') && r.method === 'GET').flush({});

    service.createEmployee({ name: 'A', email: 'a@b.c', role: 'Employee' }).subscribe();
    httpMock.expectOne((r) => r.url.endsWith('/employees') && r.method === 'POST').flush({});

    service.updateEmployee('emp-1', { name: 'A', email: 'a@b.c', role: 'Employee' }).subscribe();
    httpMock.expectOne((r) => r.url.endsWith('/employees/emp-1') && r.method === 'PUT').flush({});

    service.deleteEmployee('emp-1').subscribe();
    httpMock.expectOne((r) => r.url.endsWith('/employees/emp-1') && r.method === 'DELETE').flush({});

    service.getAnalytics().subscribe();
    httpMock.expectOne((r) => r.url.endsWith('/analytics/overview')).flush({});

    service.getAuditLogs('HIGH', 'ACCESS').subscribe();
    httpMock.expectOne((r) => r.url.endsWith('/auditlogs') && r.params.get('severity') === 'HIGH').flush([]);

    service.getSupportTickets('Open', 'u-1', 'help').subscribe();
    httpMock.expectOne((r) => r.url.endsWith('/support/tickets') && r.params.get('status') === 'Open').flush([]);

    service.createSupportTicket({ category: 'Travel', priority: 'Low', subject: 'Hi', description: 'Desc' }).subscribe();
    httpMock.expectOne((r) => r.url.endsWith('/support/tickets') && r.method === 'POST').flush({});

    expect(service.getProofUrl(undefined)).toBe('');
    expect(service.getProofUrl('https://cdn.test/a.png')).toBe('https://cdn.test/a.png');
    expect(service.getProofUrl('/api/expenses/proof/a.png')).toContain('/api/expenses/proof/a.png');
    expect(service.getProofUrl('api/expenses/proof/a.png')).toContain('/api/expenses/proof/a.png');
    expect(service.getProofUrl('receipt.png')).toContain('/expenses/proof/receipt.png');
    expect(service.isImageProof('photo.jpeg?v=1')).toBe(true);
    expect(service.isImageProof(undefined)).toBe(false);
    expect(service.isPdfProof('bill.PDF?v=1')).toBe(true);
    expect(service.isPdfProof(undefined)).toBe(false);

    service.getProofBlob('receipt.png').subscribe((blob) => {
      expect(blob).toBeInstanceOf(Blob);
    });
    const proofReq = httpMock.expectOne((r) => r.url.endsWith('/expenses/proof/receipt.png'));
    expect(proofReq.request.responseType).toBe('blob');
    proofReq.flush(new Blob(['img'], { type: 'image/png' }));

    let emptyErr: Error | undefined;
    service.getProofBlob(undefined).subscribe({ error: (e) => (emptyErr = e) });
    expect(emptyErr?.message).toContain('No receipt proof path');
  });
});
