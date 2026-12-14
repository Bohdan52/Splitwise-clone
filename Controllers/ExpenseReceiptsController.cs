using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Security.Claims;
using task2.Exceptions;
using task2.Services.Interfaces;

namespace task2.Controllers;

[ApiController]
[Route("api/expenses/{expenseId:guid}/receipt")]
[Authorize]
[Tags("Expenses")]
public class ExpenseReceiptsController : ControllerBase
{
    private const long MaxRequestBytes = 6 * 1024 * 1024;

    private readonly IReceiptService _receipts;

    public ExpenseReceiptsController(IReceiptService receipts)
    {
        _receipts = receipts;
    }

    private Guid GetUserId()
    {
        var userIdString = User.FindFirstValue(ClaimTypes.NameIdentifier);
        return Guid.Parse(userIdString!);
    }

    [HttpPut]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(MaxRequestBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = MaxRequestBytes)]
    public async Task<IActionResult> Upload(Guid expenseId, IFormFile? file, CancellationToken ct)
    {
        if (file is null)
            throw new BadRequestException("Файл порожній або відсутній.");

        await using var stream = file.OpenReadStream();
        var result = await _receipts.UploadAsync(expenseId, GetUserId(), stream, file.Length, file.FileName, ct);
        return Ok(result);
    }

    [HttpGet]
    public async Task<IActionResult> Get(Guid expenseId, CancellationToken ct)
    {
        return Ok(await _receipts.GetAsync(expenseId, GetUserId(), ct));
    }

    [HttpDelete]
    public async Task<IActionResult> Delete(Guid expenseId, CancellationToken ct)
    {
        await _receipts.DeleteAsync(expenseId, GetUserId(), ct);
        return NoContent();
    }
}