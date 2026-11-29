import { DestroyRef, inject, signal } from '@angular/core';
import { Subscription } from 'rxjs';
import { VoyageService } from './voyage.service';

/**
 * Manages authenticated receipt blob fetching, temporary object URL lifecycle,
 * and automatic revocation on modal close or component destruction.
 */
export class ProofPreviewController {
  private readonly voyageService = inject(VoyageService);
  private activeSub: Subscription | null = null;
  private rawObjectUrl: string | null = null;

  readonly objectUrl = signal<string | null>(null);
  readonly isLoading = signal(false);
  readonly error = signal<string | null>(null);

  constructor() {
    inject(DestroyRef).onDestroy(() => this.clear());
  }

  load(proofPath?: string): void {
    this.clear();
    if (!proofPath) return;

    this.isLoading.set(true);
    this.activeSub = this.voyageService.getProofBlob(proofPath).subscribe({
      next: (blob) => {
        this.rawObjectUrl = URL.createObjectURL(blob);
        this.objectUrl.set(this.rawObjectUrl);
        this.isLoading.set(false);
      },
      error: () => {
        this.error.set('Unable to load receipt document. Please try again.');
        this.isLoading.set(false);
      }
    });
  }

  openInNewTab(proofPath?: string): void {
    if (this.rawObjectUrl) {
      window.open(this.rawObjectUrl, '_blank', 'noopener,noreferrer');
      return;
    }
    if (!proofPath) return;

    this.voyageService.getProofBlob(proofPath).subscribe({
      next: (blob) => {
        const tempUrl = URL.createObjectURL(blob);
        window.open(tempUrl, '_blank', 'noopener,noreferrer');
        setTimeout(() => URL.revokeObjectURL(tempUrl), 60_000);
      },
      error: () => {
        this.error.set('Unable to open receipt document. Please try again.');
      }
    });
  }

  clear(): void {
    this.activeSub?.unsubscribe();
    this.activeSub = null;
    if (this.rawObjectUrl) {
      URL.revokeObjectURL(this.rawObjectUrl);
      this.rawObjectUrl = null;
    }
    this.objectUrl.set(null);
    this.isLoading.set(false);
    this.error.set(null);
  }
}
