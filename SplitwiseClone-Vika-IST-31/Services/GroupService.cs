using SplitwiseClone.DTOs;
using SplitwiseClone.Exceptions;
using SplitwiseClone.Models;
using SplitwiseClone.Repositories;

namespace SplitwiseClone.Services;

public interface IGroupService
{
    Group CreateGroup(CreateGroupDto dto, int currentUserId);
    IEnumerable<Group> GetUserGroups(int currentUserId);
    Group GetGroupById(int groupId, int currentUserId);
    void AddMember(int groupId, int userIdToAdd, int currentUserId);
    Task<ExpenseResponseDto> AddExpenseAsync(int groupId, CreateExpenseDto dto, int currentUserId, CancellationToken ct = default);
    Expense SettleUp(int groupId, CreateSettlementDto dto, int currentUserId);
}

public class GroupService(
    IUnitOfWork uow,
    IExchangeRateProvider exchangeRateProvider,
    IConfiguration? configuration = null) : IGroupService
{
    public Group CreateGroup(CreateGroupDto dto, int currentUserId)
    {
        var defaultCurrency = configuration?["Currency:Default"] ?? "UAH";
        var currency = string.IsNullOrWhiteSpace(dto.Currency)
            ? defaultCurrency.Trim().ToUpperInvariant()
            : dto.Currency.Trim().ToUpperInvariant();

        var group = new Group
        {
            Name = dto.Name,
            Description = dto.Description,
            Currency = currency
        };

        uow.Groups.Add(group);
        uow.Save();

        if (uow.Users is not null && uow.Users.GetById(currentUserId) is null)
        {
            uow.Users.Add(new User
            {
                Id = currentUserId,
                FirstName = "User",
                LastName = currentUserId.ToString(),
                Email = $"user{currentUserId}@splitwise.local"
            });
            uow.Save();
        }

        uow.GroupMembers.Add(new GroupMember
        {
            GroupId = group.Id,
            UserId = currentUserId,
            JoinedAt = DateTime.UtcNow
        });
        uow.Save();

        return group;
    }

    public IEnumerable<Group> GetUserGroups(int currentUserId)
    {
        var userGroupIds = uow.GroupMembers.GetAll()
            .Where(gm => gm.UserId == currentUserId)
            .Select(gm => gm.GroupId)
            .ToHashSet();

        return uow.Groups.GetAll()
            .Where(g => userGroupIds.Contains(g.Id))
            .ToList();
    }

    public Group GetGroupById(int groupId, int currentUserId)
    {
        var group = uow.Groups.GetById(groupId)
            ?? throw new GroupNotFoundException(groupId);

        EnsureUserInGroup(groupId, currentUserId);
        return group;
    }

    public void AddMember(int groupId, int userIdToAdd, int currentUserId)
    {
        _ = uow.Groups.GetById(groupId)
            ?? throw new GroupNotFoundException(groupId);

        EnsureUserInGroup(groupId, currentUserId);

        var alreadyMember = uow.GroupMembers.GetAll()
            .Any(gm => gm.GroupId == groupId && gm.UserId == userIdToAdd);

        if (!alreadyMember)
        {
            uow.GroupMembers.Add(new GroupMember
            {
                GroupId = groupId,
                UserId = userIdToAdd,
                JoinedAt = DateTime.UtcNow
            });
            uow.Save();
        }
    }

    public async Task<ExpenseResponseDto> AddExpenseAsync(
        int groupId,
        CreateExpenseDto dto,
        int currentUserId,
        CancellationToken ct = default)
    {
        var group = uow.Groups.GetById(groupId)
            ?? throw new GroupNotFoundException(groupId);

        EnsureUserInGroup(groupId, currentUserId);

        var memberIds = uow.GroupMembers.GetAll()
            .Where(gm => gm.GroupId == groupId)
            .Select(gm => gm.UserId)
            .ToHashSet();

        foreach (var split in dto.Splits)
        {
            if (!memberIds.Contains(split.UserId))
                throw new UserNotInGroupException(split.UserId, groupId);
        }

        if (dto.Splits.Sum(s => s.PaidShare) != dto.Amount)
            throw new CustomValidationException(["Сума PaidShare має дорівнювати початковій сумі витрати."]);

        if (dto.Splits.Sum(s => s.OwedShare) != dto.Amount)
            throw new CustomValidationException(["Сума OwedShare має дорівнювати початковій сумі витрати."]);

        var defaultCurrency = (configuration?["Currency:Default"] ?? "UAH").Trim().ToUpperInvariant();
        var groupCurrency = string.IsNullOrWhiteSpace(group.Currency)
            ? defaultCurrency
            : group.Currency.Trim().ToUpperInvariant();

        var originalCurrency = string.IsNullOrWhiteSpace(dto.Currency)
            ? groupCurrency
            : dto.Currency.Trim().ToUpperInvariant();

        if (dto.Date.HasValue && dto.Date.Value == default)
            throw new CustomValidationException(["Некоректна дата витрати."]);

        var expenseDateUtc = dto.Date.HasValue
            ? DateTime.SpecifyKind(dto.Date.Value, DateTimeKind.Utc)
            : DateTime.UtcNow;

        var rateDate = DateOnly.FromDateTime(expenseDateUtc);
        var rate = originalCurrency == groupCurrency
            ? 1m
            : await exchangeRateProvider.GetRateAsync(originalCurrency, groupCurrency, rateDate, ct);

        var totalCost = Math.Round(dto.Amount * rate, 2, MidpointRounding.AwayFromZero);

        var convertedPaid = ConvertAndAdjustShares(dto.Splits.Select(s => s.PaidShare).ToList(), rate, totalCost);
        var convertedOwed = ConvertAndAdjustShares(dto.Splits.Select(s => s.OwedShare).ToList(), rate, totalCost);

        var participants = dto.Splits.Select((s, i) => new ExpenseParticipant
        {
            UserId = s.UserId,
            PaidShare = convertedPaid[i],
            OwedShare = convertedOwed[i]
        }).ToList();

        var expense = new Expense
        {
            Description = dto.Description,
            Amount = totalCost,
            OriginalAmount = dto.Amount,
            OriginalCurrency = originalCurrency,
            ExchangeRate = rate,
            GroupId = groupId,
            IsPayment = false,
            Date = expenseDateUtc,
            Participants = participants
        };

        uow.Expenses.Add(expense);
        uow.Save();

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
            participants.Select(p => new SplitDto(p.UserId, p.PaidShare, p.OwedShare)).ToList());
    }

    public Expense SettleUp(int groupId, CreateSettlementDto dto, int currentUserId)
    {
        var group = uow.Groups.GetById(groupId)
            ?? throw new GroupNotFoundException(groupId);

        EnsureUserInGroup(groupId, currentUserId);
        EnsureUserInGroup(groupId, dto.ToUserId);

        var currency = string.IsNullOrWhiteSpace(group.Currency) ? "UAH" : group.Currency;

        var settlement = new Expense
        {
            Description = "Settle up",
            Amount = dto.Amount,
            OriginalAmount = dto.Amount,
            OriginalCurrency = currency,
            ExchangeRate = 1m,
            GroupId = groupId,
            IsPayment = true,
            Date = DateTime.UtcNow,
            Participants =
            [
                new ExpenseParticipant { UserId = currentUserId, PaidShare = dto.Amount, OwedShare = 0m },
                new ExpenseParticipant { UserId = dto.ToUserId, PaidShare = 0m, OwedShare = dto.Amount }
            ]
        };

        uow.Expenses.Add(settlement);
        uow.Save();

        return settlement;
    }

    private static List<decimal> ConvertAndAdjustShares(List<decimal> originalShares, decimal rate, decimal targetTotal)
    {
        var converted = originalShares
            .Select(s => Math.Round(s * rate, 2, MidpointRounding.AwayFromZero))
            .ToList();

        var diff = targetTotal - converted.Sum();
        if (diff != 0m && converted.Count > 0)
        {
            var maxIndex = 0;
            for (var i = 1; i < converted.Count; i++)
            {
                if (converted[i] > converted[maxIndex])
                    maxIndex = i;
            }

            converted[maxIndex] += diff;
        }

        return converted;
    }

    private void EnsureUserInGroup(int groupId, int userId)
    {
        var isMember = uow.GroupMembers.GetAll()
            .Any(gm => gm.GroupId == groupId && gm.UserId == userId);

        if (!isMember)
            throw new UserNotInGroupException(userId, groupId);
    }
}