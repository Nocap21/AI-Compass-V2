import { Component, inject, signal } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { CollectionService } from '../../services/collection.service';
import type { CollectionSummary } from '../../models/collection';

@Component({
  imports: [ReactiveFormsModule, RouterLink],
  selector: 'app-collections',
  styleUrl: './collections.scss',
  templateUrl: './collections.html',
})
export class Collections {
  readonly collectionService = inject(CollectionService);
  private readonly formBuilder = inject(NonNullableFormBuilder);

  readonly showCreateForm = signal(false);
  readonly creating = signal(false);
  readonly createError = signal<string | null>(null);
  readonly statusMessage = signal<string | null>(null);

  readonly editingId = signal<number | null>(null);
  readonly updating = signal(false);
  readonly editError = signal<string | null>(null);

  readonly confirmingDeleteId = signal<number | null>(null);
  readonly deletingId = signal<number | null>(null);
  readonly actionError = signal<string | null>(null);

  readonly createForm = this.formBuilder.group({
    name: ['', [Validators.required, Validators.maxLength(120)]],
    description: ['', [Validators.maxLength(1000)]],
  });

  readonly editForm = this.formBuilder.group({
    name: ['', [Validators.required, Validators.maxLength(120)]],
    description: ['', [Validators.maxLength(1000)]],
  });

  toggleCreateForm(): void {
    const next = !this.showCreateForm();
    this.showCreateForm.set(next);
    this.createError.set(null);
    if (!next) {
      this.createForm.reset();
    }
  }

  async submitCreate(): Promise<void> {
    this.createError.set(null);
    this.statusMessage.set(null);
    const trimmedName = this.createForm.controls.name.value.trim();
    if (!trimmedName || this.createForm.invalid) {
      this.createForm.markAllAsTouched();
      if (!trimmedName) this.createError.set('Collection name is required.');
      return;
    }

    this.creating.set(true);
    try {
      const description = this.createForm.controls.description.value.trim() || null;
      const created = await this.collectionService.createCollection({ name: trimmedName, description });
      this.createForm.reset();
      this.showCreateForm.set(false);
      this.statusMessage.set(`Created collection "${created.name}".`);
    } catch {
      this.createError.set('Could not create collection. Please check your input and try again.');
    } finally {
      this.creating.set(false);
    }
  }

  startEdit(collection: CollectionSummary): void {
    this.editingId.set(collection.id);
    this.editError.set(null);
    this.confirmingDeleteId.set(null);
    this.editForm.setValue({
      name: collection.name,
      description: collection.description ?? '',
    });
  }

  cancelEdit(): void {
    this.editingId.set(null);
    this.editError.set(null);
    this.editForm.reset();
  }

  async submitEdit(id: number): Promise<void> {
    this.editError.set(null);
    this.statusMessage.set(null);
    const trimmedName = this.editForm.controls.name.value.trim();
    if (!trimmedName || this.editForm.invalid) {
      this.editForm.markAllAsTouched();
      if (!trimmedName) this.editError.set('Collection name is required.');
      return;
    }

    this.updating.set(true);
    try {
      const description = this.editForm.controls.description.value.trim() || null;
      const updated = await this.collectionService.updateCollection(id, { name: trimmedName, description });
      this.editingId.set(null);
      this.editForm.reset();
      this.statusMessage.set(`Updated collection "${updated.name}".`);
    } catch {
      this.editError.set('Could not update collection. Please try again.');
    } finally {
      this.updating.set(false);
    }
  }

  requestDelete(id: number): void {
    this.confirmingDeleteId.set(id);
    this.actionError.set(null);
    if (this.editingId() === id) {
      this.cancelEdit();
    }
  }

  cancelDelete(): void {
    this.confirmingDeleteId.set(null);
  }

  async confirmDelete(collection: CollectionSummary): Promise<void> {
    this.deletingId.set(collection.id);
    this.actionError.set(null);
    this.statusMessage.set(null);
    try {
      await this.collectionService.deleteCollection(collection.id);
      this.confirmingDeleteId.set(null);
      this.statusMessage.set(`Deleted collection "${collection.name}".`);
    } catch {
      this.actionError.set(`Could not delete "${collection.name}". Please try again.`);
    } finally {
      this.deletingId.set(null);
    }
  }

  retry(): void {
    void this.collectionService.loadCollections();
  }
}
