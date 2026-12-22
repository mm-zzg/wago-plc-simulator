import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import {
  DeviceDto,
  SubscriptionDto,
  TelemetrySample,
  UpdateSubscriptionRequest,
  UpsertDeviceRequest
} from './device.models';

@Injectable({ providedIn: 'root' })
export class DeviceApiService {
  private readonly http = inject(HttpClient);
  private readonly baseUrl = '/api/devices';

  list(): Observable<DeviceDto[]> {
    return this.http.get<DeviceDto[]>(this.baseUrl);
  }

  create(request: UpsertDeviceRequest): Observable<DeviceDto> {
    return this.http.post<DeviceDto>(this.baseUrl, request);
  }

  update(id: string, request: UpsertDeviceRequest): Observable<DeviceDto> {
    return this.http.put<DeviceDto>(`${this.baseUrl}/${id}`, request);
  }

  delete(id: string): Observable<void> {
    return this.http.delete<void>(`${this.baseUrl}/${id}`);
  }

  start(id: string): Observable<DeviceDto> {
    return this.http.post<DeviceDto>(`${this.baseUrl}/${id}/start`, {});
  }

  stop(id: string): Observable<DeviceDto> {
    return this.http.post<DeviceDto>(`${this.baseUrl}/${id}/stop`, {});
  }

  startAll(): Observable<DeviceDto[]> {
    return this.http.post<DeviceDto[]>(`${this.baseUrl}/start-all`, {});
  }

  stopAll(): Observable<DeviceDto[]> {
    return this.http.post<DeviceDto[]>(`${this.baseUrl}/stop-all`, {});
  }

  telemetry(id: string, take = 12): Observable<TelemetrySample[]> {
    return this.http.get<TelemetrySample[]>(`${this.baseUrl}/${id}/telemetry`, {
      params: { take }
    });
  }

  getSubscription(): Observable<SubscriptionDto> {
    return this.http.get<SubscriptionDto>('/api/subscription');
  }

  updateSubscription(request: UpdateSubscriptionRequest): Observable<SubscriptionDto> {
    return this.http.put<SubscriptionDto>('/api/subscription', request);
  }
}
