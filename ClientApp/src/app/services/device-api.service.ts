import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import {
  DeviceDto,
  ServerNodeDto,
  TelemetrySample,
  UpsertDeviceRequest,
  UpsertServerNodeRequest
} from './device.models';

@Injectable({ providedIn: 'root' })
export class DeviceApiService {
  private readonly http = inject(HttpClient);
  private readonly devicesUrl = '/api/devices';
  private readonly nodesUrl = '/api/nodes';

  list(): Observable<DeviceDto[]> {
    return this.http.get<DeviceDto[]>(this.devicesUrl);
  }

  listNodes(): Observable<ServerNodeDto[]> {
    return this.http.get<ServerNodeDto[]>(this.nodesUrl);
  }

  createNode(request: UpsertServerNodeRequest): Observable<ServerNodeDto> {
    return this.http.post<ServerNodeDto>(this.nodesUrl, request);
  }

  updateNode(id: string, request: UpsertServerNodeRequest): Observable<ServerNodeDto> {
    return this.http.put<ServerNodeDto>(`${this.nodesUrl}/${id}`, request);
  }

  deleteNode(id: string): Observable<void> {
    return this.http.delete<void>(`${this.nodesUrl}/${id}`);
  }

  create(request: UpsertDeviceRequest): Observable<DeviceDto> {
    return this.http.post<DeviceDto>(this.devicesUrl, request);
  }

  update(id: string, request: UpsertDeviceRequest): Observable<DeviceDto> {
    return this.http.put<DeviceDto>(`${this.devicesUrl}/${id}`, request);
  }

  delete(id: string): Observable<void> {
    return this.http.delete<void>(`${this.devicesUrl}/${id}`);
  }

  start(id: string): Observable<DeviceDto> {
    return this.http.post<DeviceDto>(`${this.devicesUrl}/${id}/start`, {});
  }

  stop(id: string): Observable<DeviceDto> {
    return this.http.post<DeviceDto>(`${this.devicesUrl}/${id}/stop`, {});
  }

  startAll(): Observable<DeviceDto[]> {
    return this.http.post<DeviceDto[]>(`${this.devicesUrl}/start-all`, {});
  }

  stopAll(): Observable<DeviceDto[]> {
    return this.http.post<DeviceDto[]>(`${this.devicesUrl}/stop-all`, {});
  }

  telemetry(id: string, take = 12): Observable<TelemetrySample[]> {
    return this.http.get<TelemetrySample[]>(`${this.devicesUrl}/${id}/telemetry`, {
      params: { take }
    });
  }
}
