import { ComponentFixture, TestBed } from '@angular/core/testing';
import { signal } from '@angular/core';
import { of, throwError } from 'rxjs';
import { vi } from 'vitest';
import { Support } from './support';
import { AuthService, PRESET_PERSONAS } from '../services/auth.service';
import { VoyageService } from '../services/voyage.service';

describe('Support', () => {
  let component: Support;
  let fixture: ComponentFixture<Support>;
  let voyageServiceMock: {
    getRequests: ReturnType<typeof vi.fn>;
    getSupportTickets: ReturnType<typeof vi.fn>;
    createSupportTicket: ReturnType<typeof vi.fn>;
  };

  beforeEach(async () => {
    voyageServiceMock = {
      getRequests: vi.fn().mockReturnValue(of([{ id: 'req-1', requestCode: 'REQ-1' }])),
      getSupportTickets: vi.fn().mockReturnValue(of([
        { id: 't-1', ticketCode: 'TKT-1', category: 'Travel', priority: 'High', subject: 'Help', description: 'Desc', status: 'Open', createdAt: '2026-01-01' }
      ])),
      createSupportTicket: vi.fn().mockReturnValue(of({
        id: 't-2',
        ticketCode: 'TKT-2',
        category: 'Travel',
        priority: 'High',
        subject: 'New',
        description: 'Desc',
        status: 'Open',
        createdAt: '2026-01-02'
      }))
    };

    await TestBed.configureTestingModule({
      imports: [Support],
      providers: [
        { provide: AuthService, useValue: { currentUser: signal({ ...PRESET_PERSONAS[0], id: 'emp-1', phoneNumber: '999' }) } },
        { provide: VoyageService, useValue: voyageServiceMock }
      ]
    }).compileComponents();

    fixture = TestBed.createComponent(Support);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });

  it('loads tickets and travel requests and filters FAQs and tickets', () => {
    expect(voyageServiceMock.getSupportTickets).toHaveBeenCalledWith(undefined, 'emp-1');
    expect(component.tickets().length).toBe(1);
    expect(component.travelRequests().length).toBe(1);
    expect(component.openTicketCount()).toBe(1);

    component.filterStatus.set('Open');
    expect(component.filteredTickets().length).toBe(1);
    component.filterStatus.set('Resolved');
    expect(component.filteredTickets().length).toBe(0);

    component.faqSearch.set('budget');
    expect(component.filteredFaqs().length).toBeGreaterThan(0);

    const faq = component.faqs()[0];
    const initial = faq.isOpen;
    component.toggleFaq(faq);
    expect(faq.isOpen).toBe(!initial);

    component.viewTicket(component.tickets()[0]);
    expect(component.selectedTicket()).not.toBeNull();
    component.closeTicketModal();
    expect(component.selectedTicket()).toBeNull();
  });

  it('validates and submits support tickets and handles errors', () => {
    component.setTab('submit');
    component.ticketSubject = '  ';
    component.submitTicket();
    expect(component.toastMessage()).toBe('Please enter a ticket subject.');

    component.ticketSubject = 'Flight issue';
    component.ticketDescription = '  ';
    component.submitTicket();
    expect(component.toastMessage()).toBe('Please provide a description of the issue.');

    component.ticketDescription = 'Need reschedule';
    component.submitTicket();
    expect(voyageServiceMock.createSupportTicket).toHaveBeenCalled();
    expect(component.activeTab()).toBe('tickets');
    expect(component.tickets().length).toBe(2);

    voyageServiceMock.createSupportTicket.mockReturnValueOnce(throwError(() => new Error('Fail')));
    component.ticketSubject = 'Another';
    component.ticketDescription = 'Issue';
    component.submitTicket();
    expect(component.toastMessage()).toContain('Failed to submit ticket');

    voyageServiceMock.getRequests.mockReturnValueOnce(throwError(() => new Error('Err')));
    component.loadTravelRequests();
    expect(component.travelRequests()).toEqual([]);

    voyageServiceMock.getSupportTickets.mockReturnValueOnce(throwError(() => new Error('Err')));
    component.loadTickets();
    expect(component.tickets()).toEqual([]);
  });

  it('loads all users tickets when signed in as Admin', () => {
    const authService = TestBed.inject(AuthService) as unknown as { currentUser: ReturnType<typeof signal> };
    authService.currentUser.set({ ...PRESET_PERSONAS[0], id: 'admin-1', role: 'Admin' });
    voyageServiceMock.getSupportTickets.mockClear();

    component.loadTickets();
    expect(component.isAdmin()).toBe(true);
    expect(voyageServiceMock.getSupportTickets).toHaveBeenCalledWith(undefined, undefined);
  });
});
