import { CommonModule } from '@angular/common';
import { ChangeDetectorRef, Component, OnDestroy, OnInit, inject } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Subscription, forkJoin, interval } from 'rxjs';
import { DeviceApiService } from './services/device-api.service';
import {
  DeviceDto,
  DeviceTransport,
  ServerNodeDto,
  TagDefinition,
  TelemetrySample,
  UpsertDeviceRequest,
  UpsertServerNodeRequest,
  emptyDevice,
  emptyNode
} from './services/device.models';

type NodeLike = Pick<ServerNodeDto, 'transport' | 'hostname' | 'mqttPort' | 'mqttUseTls'>;

export interface DeviceGroup {
  key: string;
  node: ServerNodeDto;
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

  nodes: ServerNodeDto[] = [];
  devices: DeviceDto[] = [];
  collapsedGroups = new Set<string>();
  history: TelemetrySample[] = [];
  selectedId: string | null = null;
  editor: UpsertDeviceRequest | null = null;
  editorNode: ServerNodeDto | null = null;
  editingId: string | null = null;
  editorHasActivationKey = false;
  editorHasMqttPassword = false;
  nodeEditor: UpsertServerNodeRequest | null = null;
  editingNodeId: string | null = null;
  nodeEditorError = '';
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

  get selectedNode(): ServerNodeDto | undefined {
    return this.selectedDevice ? this.nodeForDevice(this.selectedDevice) : undefined;
  }

  get deviceGroups(): DeviceGroup[] {
    const devicesByNode = new Map<string, DeviceDto[]>();
    for (const device of this.devices) {
      const nodeDevices = devicesByNode.get(device.nodeId) ?? [];
      nodeDevices.push(device);
      devicesByNode.set(device.nodeId, nodeDevices);
    }

    return this.nodes.map(node => {
      const targetAddress = this.nodeTargetAddress(node);
      const securityLabel = this.nodeSecurityLabel(node);
      return {
        key: node.id,
        node,
        transport: node.transport,
        transportLabel: this.transportLabel(node.transport),
        serverType: this.serverTypeLabel(node.transport),
        targetAddress,
        securityLabel,
        endpointLabel: securityLabel ? `${targetAddress} · ${securityLabel}` : targetAddress,
        devices: devicesByNode.get(node.id) ?? []
      };
    }).sort((a, b) =>
      a.transportLabel.localeCompare(b.transportLabel) ||
      a.targetAddress.localeCompare(b.targetAddress, undefined, { sensitivity: 'base' }) ||
      a.securityLabel.localeCompare(b.securityLabel));
  }

  isMqttTransport(transport: DeviceTransport): boolean {
    return transport === 'wagoPlc' || transport === 'wagoPlcSaas';
  }

  nodeTargetAddress(node: Pick<NodeLike, 'transport' | 'hostname' | 'mqttPort'>): string {
    return this.isMqttTransport(node.transport) ? `${node.hostname}:${node.mqttPort}` : node.hostname;
  }

  nodeSecurityLabel(node: Pick<NodeLike, 'transport' | 'mqttUseTls'>): string {
    return this.isMqttTransport(node.transport) ? (node.mqttUseTls ? 'TLS' : 'TCP') : '';
  }

  endpointLabel(node: NodeLike): string {
    const address = this.nodeTargetAddress(node);
    const security = this.nodeSecurityLabel(node);
    return security ? `${address} · ${security}` : address;
  }

  transportLabel(transport: DeviceTransport): string {
    if (transport === 'wagoPlcSaas') return 'WAGO PLC (SaaS)';
    return transport === 'wagoPlc' ? 'WAGO PLC' : 'WAGO Cloud';
  }

  serverTypeLabel(transport: DeviceTransport): string {
    return this.isMqttTransport(transport) ? 'MQTT broker' : 'IoT Hub';
  }

  protocolLabel(transport: DeviceTransport): string {
    if (transport === 'wagoPlcSaas') return 'WAGO PLC (SaaS) · WAGO Protocol';
    return transport === 'wagoPlc' ? 'WAGO PLC · WAGO Protocol' : 'WAGO Cloud';
  }

  nodeForDevice(device: DeviceDto): ServerNodeDto | undefined {
    return this.nodes.find(node => node.id === device.nodeId);
  }

  credentialLabel(device: DeviceDto): string {
    const node = this.nodeForDevice(device);
    if (!node) return '—';
    if (this.isMqttTransport(node.transport)) {
      return device.hasMqttPassword ? 'Device name + password' : 'Password missing';
    }
    return device.hasActivationKey ? 'Configured' : 'Missing';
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
    forkJoin({ nodes: this.api.listNodes(), devices: this.api.list() }).subscribe({
      next: ({ nodes, devices }) => {
        this.nodes = nodes;
        this.devices = devices;
        const selectedExists = this.selectedId !== null &&
          devices.some(device => device.id === this.selectedId);
        if (!selectedExists) {
          const fallbackId = devices[0]?.id ?? null;
          if (fallbackId !== this.selectedId) {
            this.selectedId = fallbackId;
            this.history = [];
            if (fallbackId) this.loadHistory(fallbackId);
          }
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

  openNewNode(): void {
    this.editingNodeId = null;
    this.nodeEditor = emptyNode();
    this.nodeEditorError = '';
  }

  openEditNode(node: ServerNodeDto): void {
    this.editingNodeId = node.id;
    this.nodeEditor = {
      transport: node.transport,
      hostname: node.hostname,
      mqttPort: node.mqttPort,
      mqttUseTls: node.mqttUseTls,
      tenantId: node.tenantId
    };
    this.nodeEditorError = '';
  }

  closeNodeEditor(): void {
    this.nodeEditor = null;
    this.editingNodeId = null;
    this.nodeEditorError = '';
  }

  nodeTransportChanged(): void {
    if (!this.nodeEditor || this.editingNodeId) return;
    this.nodeEditor.hostname = this.nodeEditor.transport === 'wagoCloud'
      ? 'wagocloud.azure-devices.net'
      : '';
    this.nodeEditor.mqttPort = 1883;
    this.nodeEditor.mqttUseTls = false;
    this.nodeEditor.tenantId = '';
  }

  saveNodeEditor(): void {
    if (!this.nodeEditor) return;

    this.busy = true;
    this.nodeEditorError = '';
    const request = this.nodeEditor;
    const editingNodeId = this.editingNodeId;
    const operation = editingNodeId
      ? this.api.updateNode(editingNodeId, request)
      : this.api.createNode(request);

    operation.subscribe({
      next: node => {
        this.busy = false;
        this.closeNodeEditor();
        const label = `${this.serverTypeLabel(node.transport)} ${this.endpointLabel(node)}`;
        this.notice = editingNodeId
          ? `Server node ${label} updated. Its device runtimes were stopped and recreated.`
          : `Server node ${label} created.`;
        this.refresh();
        this.changes.detectChanges();
      },
      error: error => {
        this.busy = false;
        this.nodeEditorError = this.errorMessage(error);
        this.changes.detectChanges();
      }
    });
  }

  deleteNode(group: DeviceGroup): void {
    const count = group.devices.length;
    const entity = group.serverType + ' ' + group.endpointLabel;
    const prompt = count > 0
      ? `Delete server node ${entity} and its ${count} ${count === 1 ? 'device' : 'devices'}? Their local configurations and credentials will be removed.`
      : `Delete server node ${entity}?`;
    if (!confirm(prompt)) return;

    this.busy = true;
    this.error = '';
    this.api.deleteNode(group.node.id).subscribe({
      next: () => {
        this.busy = false;
        this.notice = `Server node ${entity} deleted.`;
        if (this.editorNode?.id === group.node.id) this.closeEditor();
        if (this.editingNodeId === group.node.id) this.closeNodeEditor();
        if (this.selectedId && group.devices.some(device => device.id === this.selectedId)) {
          this.selectedId = null;
          this.history = [];
        }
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

  openNewForNode(node: ServerNodeDto): void {
    this.editingId = null;
    this.editorNode = node;
    this.editorHasActivationKey = false;
    this.editorHasMqttPassword = false;
    this.editor = emptyDevice(node.id);
    this.editorError = '';
  }

  openEdit(device: DeviceDto): void {
    const node = this.nodeForDevice(device);
    if (!node) {
      this.error = 'The server node for this device is no longer available.';
      this.refresh(true);
      return;
    }

    this.editingId = device.id;
    this.editorNode = node;
    this.editorHasActivationKey = device.hasActivationKey;
    this.editorHasMqttPassword = device.hasMqttPassword;
    this.editor = {
      nodeId: device.nodeId,
      name: device.name,
      cloudDeviceId: device.cloudDeviceId,
      activationKey: '',
      mqttPassword: '',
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
    this.editorNode = null;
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
