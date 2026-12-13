using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SplitwiseClone.DTOs;
using SplitwiseClone.Services;

namespace SplitwiseClone.Controllers;

[ApiController]
[Route("api/expenses")]
[Authorize]
public class ExpensesController(IReceiptService receiptService) : ControllerBase
{
    private const long MaxRequestBytes = 6 * 1024 * 1024; // 6 МБ (5 МБ файл + заголовки)

    [HttpGet("{id:int}")]
    public ActionResult<ExpenseResponseDto> GetById(int id)
    {
        var userId = GetCurrentUserId();
        return Ok(receiptService.GetExpenseById(id, userId));
    }

    [HttpPut("{id:int}/receipt")]
    [RequestSizeLimit(MaxRequestBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = MaxRequestBytes)]
    public async Task<ActionResult<ReceiptResponseDto>> UploadReceipt(
        int id,
        IFormFile? file,
        CancellationToken ct)
    {
        var userId = GetCurrentUserId();
        if (file is null || file.Length == 0)
        {
            await using var empty = new MemoryStream();
            var res = await receiptService.UploadReceiptAsync(id, empty, 0, null, userId, ct);
            return Ok(res);
        }

        await using var ms = new MemoryStream();
        await file.CopyToAsync(ms, ct);
        ms.Position = 0;

        var result = await receiptService.UploadReceiptAsync(id, ms, file.Length, file.FileName, userId, ct);
        return Ok(result);
    }

    [HttpGet("{id:int}/receipt")]
    public async Task<ActionResult<ReceiptResponseDto>> GetReceipt(int id, CancellationToken ct)
    {
        var userId = GetCurrentUserId();
        var result = await receiptService.GetReceiptAsync(id, userId, ct);
        return Ok(result);
    }

    [HttpDelete("{id:int}/receipt")]
    public async Task<IActionResult> DeleteReceipt(int id, CancellationToken ct)
    {
        var userId = GetCurrentUserId();
        await receiptService.DeleteReceiptAsync(id, userId, ct);
        return NoContent();
    }

    private int GetCurrentUserId()
    {
        var claim = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrEmpty(claim))
            throw new UnauthorizedAccessException("User ID claim is missing.");

        if (int.TryParse(claim, out var userId))
            return userId;

        if (Guid.TryParse(claim, out var guid))
            return BitConverter.ToInt32(guid.ToByteArray(), 0) & 0x7FFFFFFF;

        throw new UnauthorizedAccessException("Invalid User ID claim.");
    }
}