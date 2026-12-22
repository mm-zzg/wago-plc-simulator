using Microsoft.AspNetCore.Mvc;
using WagoCloudDeviceSimulator.Contracts;
using WagoCloudDeviceSimulator.Models;
using WagoCloudDeviceSimulator.Services;

namespace WagoCloudDeviceSimulator.Controllers;

[ApiController]
[Route("api/devices")]
public sealed class DevicesController(DeviceManager manager) : ControllerBase
{
    [HttpGet]
    public ActionResult<IReadOnlyList<DeviceDto>> GetAll() => Ok(manager.GetAll());

    [HttpGet("{id:guid}")]
    public ActionResult<DeviceDto> Get(Guid id) => Ok(manager.Get(id));

    [HttpPost]
    public async Task<ActionResult<DeviceDto>> Create(
        UpsertDeviceRequest request,
        CancellationToken cancellationToken)
    {
        var device = await manager.CreateAsync(request, cancellationToken);
        return CreatedAtAction(nameof(Get), new { id = device.Id }, device);
    }

    [HttpPut("{id:guid}")]
    public async Task<ActionResult<DeviceDto>> Update(
        Guid id,
        UpsertDeviceRequest request,
        CancellationToken cancellationToken) =>
        Ok(await manager.UpdateAsync(id, request, cancellationToken));

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken cancellationToken) =>
        await manager.DeleteAsync(id, cancellationToken) ? NoContent() : NotFound();

    [HttpPost("{id:guid}/start")]
    public async Task<ActionResult<DeviceDto>> Start(Guid id, CancellationToken cancellationToken) =>
        Ok(await manager.StartAsync(id, cancellationToken));

    [HttpPost("{id:guid}/stop")]
    public async Task<ActionResult<DeviceDto>> Stop(Guid id, CancellationToken cancellationToken) =>
        Ok(await manager.StopAsync(id, cancellationToken));

    [HttpPost("start-all")]
    public async Task<ActionResult<IReadOnlyList<DeviceDto>>> StartAll(CancellationToken cancellationToken) =>
        Ok(await manager.StartAllAsync(cancellationToken));

    [HttpPost("stop-all")]
    public async Task<ActionResult<IReadOnlyList<DeviceDto>>> StopAll(CancellationToken cancellationToken) =>
        Ok(await manager.StopAllAsync(cancellationToken));

    [HttpGet("{id:guid}/telemetry")]
    public ActionResult<IReadOnlyList<TelemetrySample>> GetTelemetry(
        Guid id,
        [FromQuery] int take = 25) => Ok(manager.GetTelemetry(id, take));
}
