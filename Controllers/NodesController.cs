using Microsoft.AspNetCore.Mvc;
using WagoCloudDeviceSimulator.Contracts;
using WagoCloudDeviceSimulator.Services;

namespace WagoCloudDeviceSimulator.Controllers;

[ApiController]
[Route("api/nodes")]
public sealed class NodesController(DeviceManager manager) : ControllerBase
{
    [HttpGet]
    public ActionResult<IReadOnlyList<ServerNodeDto>> GetAll() => Ok(manager.GetNodes());

    [HttpGet("{id:guid}")]
    public ActionResult<ServerNodeDto> Get(Guid id) => Ok(manager.GetNode(id));

    [HttpPost]
    public async Task<ActionResult<ServerNodeDto>> Create(
        UpsertServerNodeRequest request,
        CancellationToken cancellationToken)
    {
        var node = await manager.CreateNodeAsync(request, cancellationToken);
        return CreatedAtAction(nameof(Get), new { id = node.Id }, node);
    }

    [HttpPut("{id:guid}")]
    public async Task<ActionResult<ServerNodeDto>> Update(
        Guid id,
        UpsertServerNodeRequest request,
        CancellationToken cancellationToken) =>
        Ok(await manager.UpdateNodeAsync(id, request, cancellationToken));

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken cancellationToken) =>
        await manager.DeleteNodeAsync(id, cancellationToken) ? NoContent() : NotFound();
}
