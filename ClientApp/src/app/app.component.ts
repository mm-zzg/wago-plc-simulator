import { CommonModule } from '@angular/common';
import { ChangeDetectorRef, Component, OnDestroy, OnInit, inject } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Subscription, interval } from 'rxjs';
import { DeviceApiService } from './services/device-api.service';
import {
  DeviceDto,
  SubscriptionDto,
  TagDefinition,
  TelemetrySample,
  UpdateSubscriptionRequest,
  UpsertDeviceRequest,
  emptyDevice
} from './services/device.models';

@Component({
  selector: 'app-root',
  standalone: true,
  imports: [CommonModule, FormsModule],
  templateUrl: './app.component.html',
  styleUrl: './app.component.css'
})
export class AppComponent implements OnInit, OnDestroy {
  private readonly api = inject(DeviceApiService);
  private readonly changes = inject(ChangeDetectorRef);
  private polling?: Subscription;

  devices: DeviceDto[] = [];
  history: TelemetrySample[] = [];
  subscription: SubscriptionDto | null = null;
  selectedId: string | null = null;
  editor: UpsertDeviceRequest | null = null;
  subscriptionEditor: UpdateSubscriptionRequest | null = null;
  editingId: string | null = null;
  busy = false;
  error = '';
  editorError = '';
  subscriptionError = '';
  notice = '';

  ngOnInit(): void {
    this.refresh();
    this.loadSubscription();
    this.polling = interval(2000).subscribe(() => {
      this.refresh(true);
      if (this.selectedId) {
        this.loadHistory(this.selectedId, true);
      }
    });
  }

  ngOnDestroy(): void {
    this.polling?.unsubscribe();
  }

  get selectedDevice(): DeviceDto | undefined {
    return this.devices.find(device => device.id === this.selectedId);
  }

  get runningCount(): number {
    return this.devices.filter(device => device.status === 'running').length;
  }

  get faultedCount(): number {
    return this.devices.filter(device => device.status === 'faulted').length;
  }

  get messagesSent(): number {
    return this.devices.reduce((sum, device) => sum + device.messagesSent, 0);
  }

  refresh(silent = false): void {
    this.api.list().subscribe({
      next: devices => {
        this.devices = devices;
        if (!this.selectedId && devices.length > 0) {
          this.selectedId = devices[0].id;
          this.loadHistory(devices[0].id);
        }
        if (this.selectedId && !devices.some(device => device.id === this.selectedId)) {
          this.selectedId = devices[0]?.id ?? null;
          this.history = [];
        }
        if (!silent) this.error = '';
        this.changes.detectChanges();
      },
      error: error => {
        if (!silent) this.error = this.errorMessage(error);
        this.changes.detectChanges();
      }
    });
  }

  selectDevice(id: string): void {
    if (this.selectedId === id) return;
    this.selectedId = id;
    this.history = [];
    this.loadHistory(id);
  }

  openNew(): void {
    this.editingId = null;
    this.editor = emptyDevice();
    this.editorError = '';
  }

  openEdit(device: DeviceDto): void {
    this.editingId = device.id;
    this.editor = {
      name: device.name,
      transport: device.transport,
      cloudDeviceId: device.cloudDeviceId,
      telemetryIntervalMs: device.telemetryIntervalMs,
      collectionId: device.collectionId,
      collectionName: device.collectionName,
      orderNumber: device.orderNumber,
      firmwareVersion: device.firmwareVersion,
      tags: device.tags.map(tag => ({ ...tag }))
    };
    this.editorError = '';
  }

  closeEditor(): void {
    this.editor = null;
    this.editingId = null;
    this.editorError = '';
  }

  openSubscription(): void {
    this.subscriptionEditor = {
      hostname: this.subscription?.hostname ?? 'wagocloud.azure-devices.net',
      activationKey: ''
    };
    this.subscriptionError = '';
  }

  closeSubscriptionEditor(): void {
    this.subscriptionEditor = null;
    this.subscriptionError = '';
  }

  saveSubscription(): void {
    if (!this.subscriptionEditor) return;

    this.busy = true;
    this.subscriptionError = '';
    const request = this.subscriptionEditor;
    this.api.updateSubscription(request).subscribe({
      next: subscription => {
        this.busy = false;
        this.subscription = subscription;
        this.closeSubscriptionEditor();
        this.notice = 'Shared WAGO Cloud subscription saved. Cloud devices must be restarted.';
        this.refresh();
        this.changes.detectChanges();
      },
      error: error => {
        this.busy = false;
        this.subscriptionError = this.errorMessage(error);
        this.changes.detectChanges();
      }
    });
  }

  saveEditor(): void {
    if (!this.editor) return;

    this.busy = true;
    this.editorError = '';
    const request = this.editor;
    const operation = this.editingId
      ? this.api.update(this.editingId, request)
      : this.api.create(request);

    operation.subscribe({
      next: device => {
        this.busy = false;
        this.closeEditor();
        this.selectedId = device.id;
        this.notice = `Device “${device.name}” saved.`;
        this.refresh();
        this.loadHistory(device.id);
        this.changes.detectChanges();
      },
      error: error => {
        this.busy = false;
        this.editorError = this.errorMessage(error);
        this.changes.detectChanges();
      }
    });
  }

  addTag(): void {
    if (!this.editor) return;
    const index = this.editor.tags.length + 1;
    this.editor.tags.push({
      name: `Tag${index}`,
      unit: '',
      valueType: 'real',
      signal: 'sine',
      minimum: 0,
      maximum: 100,
      periodSeconds: 60,
      constantValue: 0,
      textValue: ''
    });
  }

  removeTag(index: number): void {
    if (this.editor && this.editor.tags.length > 1) {
      this.editor.tags.splice(index, 1);
    }
  }

  tagTypeChanged(tag: TagDefinition): void {
    if (tag.valueType === 'string') tag.signal = 'constant';
    if (tag.valueType === 'bool' && tag.signal !== 'constant' && tag.signal !== 'toggle') {
      tag.signal = 'toggle';
    }
    if (tag.valueType === 'bool') {
      tag.minimum = 0;
      tag.maximum = 1;
    }
  }

  start(device: DeviceDto): void {
    this.runAction(this.api.start(device.id), `Starting “${device.name}”.`);
  }

  stop(device: DeviceDto): void {
    this.runAction(this.api.stop(device.id), `Stopping “${device.name}”.`);
  }

  startAll(): void {
    this.runAction(this.api.startAll(), 'Start requested for all devices.');
  }

  stopAll(): void {
    this.runAction(this.api.stopAll(), 'All devices stopped.');
  }

  delete(device: DeviceDto): void {
    if (!confirm(`Delete “${device.name}”? Its local configuration will be removed.`)) return;

    this.busy = true;
    this.api.delete(device.id).subscribe({
      next: () => {
        this.busy = false;
        this.notice = `Device “${device.name}” deleted.`;
        if (this.selectedId === device.id) {
          this.selectedId = null;
          this.history = [];
        }
        this.refresh();
        this.changes.detectChanges();
      },
      error: error => {
        this.busy = false;
        this.error = this.errorMessage(error);
        this.changes.detectChanges();
      }
    });
  }

  valueFor(device: DeviceDto, tagName: string): unknown {
    return device.latestValues[tagName];
  }

  formatValue(value: unknown): string {
    if (value === null || value === undefined) return '—';
    if (typeof value === 'boolean') return value ? 'true' : 'false';
    if (typeof value === 'number') return value.toLocaleString(undefined, { maximumFractionDigits: 3 });
    return String(value);
  }

  private loadSubscription(): void {
    this.api.getSubscription().subscribe({
      next: subscription => {
        this.subscription = subscription;
        this.changes.detectChanges();
      },
      error: error => {
        this.error = this.errorMessage(error);
        this.changes.detectChanges();
      }
    });
  }

  private loadHistory(id: string, silent = false): void {
    this.api.telemetry(id).subscribe({
      next: samples => {
        if (this.selectedId === id) this.history = samples;
        this.changes.detectChanges();
      },
      error: error => {
        if (!silent) this.error = this.errorMessage(error);
        this.changes.detectChanges();
      }
    });
  }

  private runAction(operation: import('rxjs').Observable<unknown>, message: string): void {
    this.busy = true;
    this.error = '';
    operation.subscribe({
      next: () => {
        this.busy = false;
        this.notice = message;
        this.refresh();
        this.changes.detectChanges();
      },
      error: error => {
        this.busy = false;
        this.error = this.errorMessage(error);
        this.refresh(true);
        this.changes.detectChanges();
      }
    });
  }

  private errorMessage(error: unknown): string {
    const candidate = error as { error?: { detail?: string; title?: string }; message?: string };
    return candidate.error?.detail ?? candidate.error?.title ?? candidate.message ?? 'The request failed.';
  }
}
