import { DatePipe, DOCUMENT } from '@angular/common';
import { Component, computed, DestroyRef, effect, ElementRef, inject, signal, viewChild } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { EMPTY, Observable, of, Subject } from 'rxjs';
import { catchError, debounceTime, distinctUntilChanged, switchMap } from 'rxjs/operators';
import { AdminNav } from '../../layout/admin-nav/admin-nav';
import { AdminAiToolService } from '../../services/admin-ai-tool.service';
import { extractAdminApiError } from '../../services/admin-error';
import type { AdminAiTool, AdminToolQuery } from '../../models/admin-ai-tool';
import type { PagedResponse } from '../../models/paged-response';
import { ModalFocusTrap } from '../../utils/modal-accessibility';

type PublicationAction = 'publish' | 'unpublish';
interface PublicationConfirmation { tool: AdminAiTool; action: PublicationAction }

@Component({
  selector: 'app-admin-publication',
  imports: [AdminNav, DatePipe],
  templateUrl: './admin-publication.html',
  styleUrl: './admin-publication.scss',
})
export class AdminPublication {
  private readonly api = inject(AdminAiToolService);
  private readonly document = inject(DOCUMENT);
  private readonly destroyRef = inject(DestroyRef);
  private readonly dialogElement = viewChild<ElementRef<HTMLElement>>('confirmDialog');
  private readonly modalTrap = new ModalFocusTrap({
    document: this.document,
    getDialogElement: () => this.dialogElement()?.nativeElement ?? null,
    canClose: () => this.busyToolId() === null,
    onClose: () => this.cancelConfirmation(),
  });
  readonly tools = signal<AdminAiTool[]>([]);
  readonly search = signal('');
  readonly loading = signal(false);
  readonly error = signal<string | null>(null);
  readonly notice = signal<string | null>(null);
  readonly busyToolId = signal<number | null>(null);
  readonly confirmation = signal<PublicationConfirmation | null>(null);
  readonly actionError = signal<string | null>(null);

  readonly ready = computed(() => this.tools().filter(tool => this.isEligible(tool) && !tool.isPublished));
  readonly published = computed(() => this.tools().filter(tool => this.isEligible(tool) && tool.isPublished));
  readonly notEligible = computed(() => this.tools().filter(tool => !this.isEligible(tool)));

  private readonly searchInput$ = new Subject<string>();
  private readonly loadRequests$ = new Subject<void>();

  constructor() {
    this.searchInput$
      .pipe(debounceTime(300), distinctUntilChanged(), takeUntilDestroyed())
      .subscribe((value) => {
        this.search.set(value);
        this.load();
      });

    this.loadRequests$
      .pipe(
        switchMap(() => {
          this.loading.set(true);
          this.error.set(null);
          const query: AdminToolQuery = {
            page: 1, pageSize: 100, search: this.search(), verificationStatus: '',
            approvalStatus: '', isPublished: '',
          };
          return this.allPages(query).pipe(
            catchError((err: unknown) => {
              this.error.set(extractAdminApiError(err, 'Publication records could not be loaded.'));
              this.loading.set(false);
              return EMPTY;
            })
          );
        }),
        takeUntilDestroyed()
      )
      .subscribe((tools) => {
        this.tools.set(tools);
        this.loading.set(false);
      });

    effect(() => {
      if (this.confirmation() && this.dialogElement()) {
        this.modalTrap.activate();
      } else {
        this.modalTrap.deactivate();
      }
    });

    this.destroyRef.onDestroy(() => this.modalTrap.deactivate());
    this.load();
  }

  searchFor(value: string): void {
    this.search.set(value);
    this.searchInput$.next(value);
  }

  load(): void {
    this.loadRequests$.next();
  }

  requestPublish(tool: AdminAiTool): void {
    if (!this.isEligible(tool) || tool.isPublished || this.busyToolId() !== null) return;
    this.actionError.set(null);
    this.confirmation.set({ tool, action: 'publish' });
  }

  requestUnpublish(tool: AdminAiTool): void {
    if (!this.isEligible(tool) || !tool.isPublished || this.busyToolId() !== null) return;
    this.actionError.set(null);
    this.confirmation.set({ tool, action: 'unpublish' });
  }

  cancelConfirmation(): void {
    if (this.busyToolId() !== null) return;
    this.confirmation.set(null);
    this.actionError.set(null);
  }

  confirmAction(): void {
    const selected = this.confirmation();
    if (!selected || this.busyToolId() !== null) return;
    this.busyToolId.set(selected.tool.id);
    this.actionError.set(null);
    const action = selected.action === 'publish'
      ? this.api.publish(selected.tool.id)
      : this.api.unpublish(selected.tool.id);
    action.subscribe({
      next: () => {
        this.busyToolId.set(null);
        this.confirmation.set(null);
        this.actionError.set(null);
        this.notice.set(selected.action === 'publish' ? 'Tool published and visible in public discovery.' : 'Tool unpublished and removed from public discovery.');
        this.load();
      },
      error: (response: unknown) => {
        this.busyToolId.set(null);
        this.actionError.set(extractAdminApiError(response, 'Publication could not be changed.'));
      },
    });
  }

  reason(tool: AdminAiTool): string {
    const reasons: string[] = [];
    if (tool.verificationStatus !== 'Verified') reasons.push(`Verification is ${tool.verificationStatus.toLowerCase()}`);
    if (tool.approvalStatus !== 'Approved') reasons.push(`approval is ${tool.approvalStatus.toLowerCase()}`);
    return reasons.join('; ') + '.';
  }

  private isEligible(tool: AdminAiTool): boolean {
    return tool.verificationStatus === 'Verified' && tool.approvalStatus === 'Approved';
  }

  private allPages(query: AdminToolQuery, page = 1, collected: AdminAiTool[] = []): Observable<AdminAiTool[]> {
    return this.api.list({ ...query, page }).pipe(switchMap((response: PagedResponse<AdminAiTool>) => {
      const next = [...collected, ...response.items];
      return page < response.totalPages ? this.allPages(query, page + 1, next) : of(next);
    }));
  }
}
