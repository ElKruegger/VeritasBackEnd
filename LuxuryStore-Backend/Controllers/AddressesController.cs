using LuxuryStore.Application.DTOs;
using LuxuryStore.Application.Interfaces;
using LuxuryStore_Backend.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace LuxuryStore_Backend.Controllers;

/// <summary>The signed-in customer's address book (used by checkout).</summary>
[ApiController]
[Authorize]
[Route("api/v1/addresses")]
public class AddressesController(IAddressService addressService) : ControllerBase
{
    /// <summary>The default address first.</summary>
    [HttpGet]
    [ProducesResponseType<IReadOnlyList<AddressDto>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<AddressDto>>> GetAll(CancellationToken cancellationToken) =>
        Ok(await addressService.GetAllAsync(User.UserId(), cancellationToken));

    [HttpPost]
    [ProducesResponseType<AddressDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<AddressDto>> Create(SaveAddressDto dto, CancellationToken cancellationToken)
    {
        var address = await addressService.CreateAsync(User.UserId(), dto, cancellationToken);
        // No GET for a single address: the list is the resource.
        return Created("/api/v1/addresses", address);
    }

    [HttpPut("{id:guid}")]
    [ProducesResponseType<AddressDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<AddressDto>> Update(Guid id, SaveAddressDto dto, CancellationToken cancellationToken) =>
        Ok(await addressService.UpdateAsync(User.UserId(), id, dto, cancellationToken));

    [HttpDelete("{id:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken cancellationToken)
    {
        await addressService.DeleteAsync(User.UserId(), id, cancellationToken);
        return NoContent();
    }
}
