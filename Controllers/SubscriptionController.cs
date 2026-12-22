using Microsoft.AspNetCore.Mvc;
using WagoCloudDeviceSimulator.Contracts;
using WagoCloudDeviceSimulator.Services;

namespace WagoCloudDeviceSimulator.Controllers;

[ApiController]
[Route("api/subscription")]
public sealed class SubscriptionController(DeviceManager manager) : ControllerBase
{
    [HttpGet]
    public ActionResult<SubscriptionDto> Get() => Ok(manager.GetSubscription());

    [HttpPut]
    public async Task<ActionResult<SubscriptionDto>> Update(
        UpdateSubscriptionRequest request,
        CancellationToken cancellationToken) =>
        Ok(await manager.UpdateSubscriptionAsync(request, cancellationToken));
}
