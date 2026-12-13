using SplitwiseClone.DTOs;
using SplitwiseClone.Exceptions;
using SplitwiseClone.Models;
using SplitwiseClone.Repositories;

namespace SplitwiseClone.Services;

public interface IReceiptService
{
    ExpenseResponseDto GetExpenseById(int expenseId, int currentUserId);
    Task<ReceiptResponseDto> UploadReceiptAsync(int expenseId, Stream stream, long length, string? fileName, int currentUserId, CancellationToken ct = default);
    Task<ReceiptResponseDto> GetReceiptAsync(int expenseId, int currentUserId, CancellationToken ct = default);
    Task DeleteReceiptAsync(int expenseId, int currentUserId, CancellationToken ct = default);
}

public class ReceiptService(
    IUnitOfWork uow,
    IReceiptFileValidator validator,
    IFileStorageService storage) : IReceiptService
{
    public ExpenseResponseDto GetExpenseById(int expenseId, int currentUserId)
    {
        var expense = GetExpenseAndCheckAccess(expenseId, currentUserId);
        var groupCurrency = expense.GroupId.HasValue
            ? uow.Groups.GetById(expense.GroupId.Value)?.Currency ?? "UAH"
            : expense.OriginalCurrency;

        var participants = expense.Participants
            .Select(p => new SplitDto(p.UserId, p.PaidShare, p.OwedShare))
            .ToList();

        return new ExpenseResponseDto(
            expense.Id,
            expense.Description,
            expense.Amount,
            expense.OriginalAmount,
            expense.OriginalCurrency,
            expense.ExchangeRate,
            groupCurrency,
            expense.Date,
            expense.IsPayment,
            expense.GroupId,
            participants,
            expense.HasReceipt);
    }

    public async Task<ReceiptResponseDto> UploadReceiptAsync(
        int expenseId,
        Stream stream,
        long length,
        string? fileName,
        int currentUserId,
        CancellationToken ct = default)
    {
        var expense = GetExpenseAndCheckAccess(expenseId, currentUserId);
        var validated = validator.Validate(stream, length, fileName);

        var oldKey = expense.ReceiptKey;
        var newKey = $"receipts/{expenseId}/{Guid.NewGuid():N}{validated.Extension}";

        await storage.UploadAsync(newKey, stream, validated.ContentType, ct);

        try
        {
            expense.ReceiptKey = newKey;
            expense.ReceiptContentType = validated.ContentType;
            expense.ReceiptFileName = validated.SafeFileName;
            uow.Save();
        }
        catch
        {
            try { await storage.DeleteAsync(newKey, ct); } catch { /* best-effort rollback */ }
            throw;
        }

        if (!string.IsNullOrEmpty(oldKey))
        {
            try { await storage.DeleteAsync(oldKey, ct); } catch { /* best-effort cleanup */ }
        }

        var presigned = await storage.GetPresignedUrlAsync(newKey, ct);
        return new ReceiptResponseDto(
            presigned.Url,
            presigned.ExpiresAt,
            validated.ContentType,
            validated.SafeFileName);
    }

    public async Task<ReceiptResponseDto> GetReceiptAsync(int expenseId, int currentUserId, CancellationToken ct = default)
    {
        var expense = GetExpenseAndCheckAccess(expenseId, currentUserId);

        if (string.IsNullOrEmpty(expense.ReceiptKey))
            throw new ReceiptNotFoundException(expenseId);

        var presigned = await storage.GetPresignedUrlAsync(expense.ReceiptKey, ct);
        return new ReceiptResponseDto(
            presigned.Url,
            presigned.ExpiresAt,
            expense.ReceiptContentType ?? "application/octet-stream",
            expense.ReceiptFileName ?? "receipt");
    }

    public async Task DeleteReceiptAsync(int expenseId, int currentUserId, CancellationToken ct = default)
    {
        var expense = GetExpenseAndCheckAccess(expenseId, currentUserId);

        if (string.IsNullOrEmpty(expense.ReceiptKey))
            throw new ReceiptNotFoundException(expenseId);

        await storage.DeleteAsync(expense.ReceiptKey, ct);

        expense.ReceiptKey = null;
        expense.ReceiptContentType = null;
        expense.ReceiptFileName = null;
        uow.Save();
    }

    private Expense GetExpenseAndCheckAccess(int expenseId, int currentUserId)
    {
        var expense = uow.Expenses.GetById(expenseId)
            ?? throw new ExpenseNotFoundException(expenseId);

        var isParticipant = uow.ExpenseParticipants.GetAll()
            .Any(p => p.ExpenseId == expenseId && p.UserId == currentUserId);

        var isGroupMember = expense.GroupId.HasValue && uow.GroupMembers.GetAll()
            .Any(gm => gm.GroupId == expense.GroupId.Value && gm.UserId == currentUserId);

        if (!isParticipant && !isGroupMember)
            throw new ForbiddenException("У вас немає доступу до цієї витрати.");

        return expense;
    }
}