export type DeviceTransport = 'preview' | 'wagoCloud' | 'wagoPlc';
export type DeviceStatus = 'stopped' | 'connecting' | 'running' | 'faulted';
export type SignalKind = 'sine' | 'randomWalk' | 'counter' | 'constant' | 'toggle';
export type TagValueType = 'real' | 'dword' | 'bool' | 'string';

export interface TagDefinition {
  name: string;
  unit: string;
  valueType: TagValueType;
  signal: SignalKind;
  minimum: number;
  maximum: number;
  periodSeconds: number;
  constantValue: number;
  textValue: string;
}

export interface UpsertDeviceRequest {
  name: string;
  transport: DeviceTransport;
  hostname: string;
  cloudDeviceId: string;
  activationKey: string;
  mqttPort: number;
  mqttUsername: string;
  mqttPassword: string;
  mqttUseTls: boolean;
  telemetryIntervalMs: number;
  collectionId: number;
  collectionName: string;
  orderNumber: string;
  firmwareVersion: string;
  tags: TagDefinition[];
}

export interface DeviceDto extends Omit<UpsertDeviceRequest, 'activationKey' | 'mqttPassword'> {
  id: string;
  hasActivationKey: boolean;
  hasMqttPassword: boolean;
  status: DeviceStatus;
  lastError: string | null;
  lastTelemetryAt: string | null;
  messagesSent: number;
  latestValues: Record<string, unknown>;
}

export interface TelemetrySample {
  timestamp: string;
  values: Record<string, unknown>;
}

export function defaultTags(): TagDefinition[] {
  return [
    {
      name: 'Temperature', unit: '°C', valueType: 'real', signal: 'sine',
      minimum: 15, maximum: 35, periodSeconds: 60, constantValue: 22, textValue: ''
    },
    {
      name: 'Pressure', unit: 'bar', valueType: 'real', signal: 'randomWalk',
      minimum: 1, maximum: 5, periodSeconds: 60, constantValue: 3, textValue: ''
    },
    {
      name: 'CycleCount', unit: 'cycles', valueType: 'dword', signal: 'counter',
      minimum: 0, maximum: 100000, periodSeconds: 60, constantValue: 0, textValue: ''
    },
    {
      name: 'Running', unit: '', valueType: 'bool', signal: 'toggle',
      minimum: 0, maximum: 1, periodSeconds: 30, constantValue: 1, textValue: ''
    }
  ];
}

export function emptyDevice(): UpsertDeviceRequest {
  return {
    name: '',
    transport: 'preview',
    hostname: 'wagocloud.azure-devices.net',
    cloudDeviceId: '',
    activationKey: '',
    mqttPort: 1883,
    mqttUsername: '',
    mqttPassword: '',
    mqttUseTls: false,
    telemetryIntervalMs: 5000,
    collectionId: 0,
    collectionName: 'ProcessData',
    orderNumber: '750-8202',
    firmwareVersion: '04.06.10',
    tags: defaultTags()
  };
}
