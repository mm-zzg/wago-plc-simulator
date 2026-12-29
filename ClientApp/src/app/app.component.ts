import { CommonModule } from '@angular/common';
import { ChangeDetectorRef, Component, OnDestroy, OnInit, inject } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Subscription, forkJoin, interval } from 'rxjs';
import { DeviceApiService } from './services/device-api.service';
import {
  DeviceDto,
  DeviceTransport,
  TagDefinition,
  TelemetrySample,
  UpsertDeviceRequest,
  emptyDevice
} from './services/device.models';

export interface DeviceGroup {
  key: string;
  transport: DeviceTransport;
  transportLabel: string;
  serverType: string;
  targetAddress: string;
  securityLabel: string;
  endpointLabel: string;
  devices: DeviceDto[];
}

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
  collapsedGroups = new Set<string>();
  history: TelemetrySample[] = [];
  selectedId: string | null = null;
  editor: UpsertDeviceRequest | null = null;
  editingId: string | null = null;
  editorHasActivationKey = false;
  editorHasMqttPassword = false;
  busy = false;
  error = '';
  editorError = '';
  notice = '';

  ngOnInit(): void {
    this.refresh();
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

  get deviceGroups(): DeviceGroup[] {
    const groups = new Map<string, DeviceGroup>();
    for (const device of this.devices) {
      const targetAddress = this.targetAddress(device);
      const securityLabel = device.transport === 'wagoPlc' ? (device.mqttUseTls ? 'TLS' : 'TCP') : '';
      const key = `${device.transport}|${targetAddress.toLowerCase()}|${securityLabel.toLowerCase() || 'default'}`;
      let group = groups.get(key);
      if (!group) {
        group = {
          key,
          transport: device.transport,
          transportLabel: this.transportLabel(device.transport),
          serverType: this.serverTypeLabel(device.transport),
          targetAddress,
          securityLabel,
          endpointLabel: securityLabel ? `${targetAddress} · ${securityLabel}` : targetAddress,
          devices: []
        };
        groups.set(key, group);
      }
      group.devices.push(device);
    }
    return [...groups.values()].sort((a, b) =>
      a.transportLabel.localeCompare(b.transportLabel) ||
      a.targetAddress.localeCompare(b.targetAddress, undefined, { sensitivity: 'base' }) ||
      a.securityLabel.localeCompare(b.securityLabel));
  }

  targetAddress(device: DeviceDto): string {
    return device.transport === 'wagoPlc' ? `${device.hostname}:${device.mqttPort}` : device.hostname;
  }

  transportLabel(transport: DeviceTransport): string {
    return transport === 'wagoPlc' ? 'WAGO PLC' : 'WAGO Cloud';
  }

  serverTypeLabel(transport: DeviceTransport): string {
    return transport === 'wagoPlc' ? 'MQTT broker' : 'IoT Hub';
  }

  toggleGroup(key: string): void {
    const collapsed = new Set(this.collapsedGroups);
    if (collapsed.has(key)) {
      collapsed.delete(key);
    } else {
      collapsed.add(key);
    }
    this.collapsedGroups = collapsed;
  }

  isGroupCollapsed(key: string): boolean {
    return this.collapsedGroups.has(key);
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
    this.editorHasActivationKey = false;
    this.editorHasMqttPassword = false;
    this.editor = emptyDevice();
    this.editorError = '';
  }

  openEdit(device: DeviceDto): void {
    this.editingId = device.id;
    this.editorHasActivationKey = device.hasActivationKey;
    this.editorHasMqttPassword = device.hasMqttPassword;
    this.editor = {
      name: device.name,
      transport: device.transport,
      hostname: device.hostname,
      cloudDeviceId: device.cloudDeviceId,
      activationKey: '',
      mqttPort: device.mqttPort,
      mqttUsername: device.mqttUsername,
      mqttPassword: '',
      mqttUseTls: device.mqttUseTls,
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
    this.editorHasActivationKey = false;
    this.editorHasMqttPassword = false;
    this.editorError = '';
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

  startGroup(group: DeviceGroup): void {
    if (group.devices.length === 0) return;
    const count = group.devices.length;
    this.runAction(
      forkJoin(group.devices.map(device => this.api.start(device.id))),
      `Start requested for ${count} ${count === 1 ? 'device' : 'devices'} on ${group.serverType} ${group.endpointLabel}.`
    );
  }

  stopGroup(group: DeviceGroup): void {
    if (group.devices.length === 0) return;
    const count = group.devices.length;
    this.runAction(
      forkJoin(group.devices.map(device => this.api.stop(device.id))),
      `${count} ${count === 1 ? 'device' : 'devices'} stopped on ${group.serverType} ${group.endpointLabel}.`
    );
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
