import { TestBed } from '@angular/core/testing';
import { Component } from '@angular/core';
import { of, throwError } from 'rxjs';
import { vi } from 'vitest';
import { ProofPreviewController } from './proof-preview.helper';
import { VoyageService } from './voyage.service';

@Component({ template: '' })
class TestHostComponent {
  readonly controller = new ProofPreviewController();
}

describe('ProofPreviewController', () => {
  const mockVoyageService = {
    getProofBlob: vi.fn()
  };

  beforeEach(async () => {
    vi.clearAllMocks();
    await TestBed.configureTestingModule({
      imports: [TestHostComponent],
      providers: [{ provide: VoyageService, useValue: mockVoyageService }]
    }).compileComponents();
  });

  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it('loads a blob object URL, opens in new tab, and revokes on clear', () => {
    const createObjUrl = vi.fn().mockReturnValue('blob:test-1');
    const revokeObjUrl = vi.fn();
    const openSpy = vi.fn();
    vi.stubGlobal('URL', { createObjectURL: createObjUrl, revokeObjectURL: revokeObjUrl });
    vi.stubGlobal('open', openSpy);

    mockVoyageService.getProofBlob.mockReturnValue(of(new Blob(['data'], { type: 'image/png' })));

    const fixture = TestBed.createComponent(TestHostComponent);
    const ctrl = fixture.componentInstance.controller;

    ctrl.load(undefined);
    expect(ctrl.objectUrl()).toBeNull();

    ctrl.load('/api/expenses/proof/a.png');
    expect(ctrl.objectUrl()).toBe('blob:test-1');
    expect(ctrl.isLoading()).toBe(false);
    expect(ctrl.error()).toBeNull();

    ctrl.openInNewTab('/api/expenses/proof/a.png');
    expect(openSpy).toHaveBeenCalledWith('blob:test-1', '_blank', 'noopener,noreferrer');

    ctrl.clear();
    expect(revokeObjUrl).toHaveBeenCalledWith('blob:test-1');
    expect(ctrl.objectUrl()).toBeNull();
  });

  it('sets error state on load failure and fetches on openInNewTab when not preloaded', () => {
    const createObjUrl = vi.fn().mockReturnValue('blob:test-2');
    const revokeObjUrl = vi.fn();
    const openSpy = vi.fn();
    vi.stubGlobal('URL', { createObjectURL: createObjUrl, revokeObjectURL: revokeObjUrl });
    vi.stubGlobal('open', openSpy);

    const fixture = TestBed.createComponent(TestHostComponent);
    const ctrl = fixture.componentInstance.controller;

    mockVoyageService.getProofBlob.mockReturnValueOnce(throwError(() => new Error('401')));
    ctrl.load('/api/expenses/proof/fail.png');
    expect(ctrl.error()).toContain('Unable to load receipt');
    expect(ctrl.isLoading()).toBe(false);

    mockVoyageService.getProofBlob.mockReturnValueOnce(of(new Blob(['pdf'], { type: 'application/pdf' })));
    ctrl.openInNewTab('/api/expenses/proof/b.pdf');
    expect(openSpy).toHaveBeenCalledWith('blob:test-2', '_blank', 'noopener,noreferrer');

    mockVoyageService.getProofBlob.mockReturnValueOnce(throwError(() => new Error('403')));
    ctrl.openInNewTab('/api/expenses/proof/forbidden.pdf');
    expect(ctrl.error()).toContain('Unable to open receipt');
  });
});
