using Moq;
using SplitwiseClone.Exceptions;
using SplitwiseClone.Models;
using SplitwiseClone.Repositories;
using SplitwiseClone.Services;
using Xunit;

namespace UnitTest1;

public class ReceiptServiceTests
{
    private readonly Mock<IUnitOfWork> _uowMock = new();
    private readonly Mock<IRepository<Expense>> _expenseRepoMock = new();
    private readonly Mock<IRepository<ExpenseParticipant>> _participantRepoMock = new();
    private readonly Mock<IRepository<GroupMember>> _groupMemberRepoMock = new();
    private readonly Mock<IReceiptFileValidator> _validatorMock = new();
    private readonly Mock<IFileStorageService> _storageMock = new();
    private readonly ReceiptService _service;

    public ReceiptServiceTests()
    {
        _uowMock.Setup(u => u.Expenses).Returns(_expenseRepoMock.Object);
        _uowMock.Setup(u => u.ExpenseParticipants).Returns(_participantRepoMock.Object);
        _uowMock.Setup(u => u.GroupMembers).Returns(_groupMemberRepoMock.Object);

        _service = new ReceiptService(_uowMock.Object, _validatorMock.Object, _storageMock.Object);
    }

    private Expense SetupAccessibleExpense(int expenseId = 1, int userId = 10, string? existingKey = null)
    {
        var expense = new Expense
        {
            Id = expenseId,
            GroupId = 5,
            ReceiptKey = existingKey,
            ReceiptContentType = existingKey is not null ? "image/jpeg" : null,
            ReceiptFileName = existingKey is not null ? "old.jpg" : null
        };

        _expenseRepoMock.Setup(r => r.GetById(expenseId)).Returns(expense);
        _participantRepoMock.Setup(r => r.GetAll()).Returns(new List<ExpenseParticipant>
        {
            new() { ExpenseId = expenseId, UserId = userId }
        });
        _groupMemberRepoMock.Setup(r => r.GetAll()).Returns(new List<GroupMember>());

        return expense;
    }

    [Fact]
    public async Task UploadReceiptAsync_ValidRequest_UploadsSavesAndReturnsPresignedUrl()
    {
        var expense = SetupAccessibleExpense();
        using var ms = new MemoryStream([0xFF, 0xD8, 0xFF]);

        _validatorMock.Setup(v => v.Validate(ms, 3, "check.jpg"))
            .Returns(new ValidatedReceiptFile("image/jpeg", ".jpg", "check.jpg"));

        var expires = DateTime.UtcNow.AddMinutes(15);
        _storageMock.Setup(s => s.GetPresignedUrlAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PresignedUrlResult("https://neon.test/signed", expires));

        var result = await _service.UploadReceiptAsync(1, ms, 3, "check.jpg", 10);

        Assert.Equal("https://neon.test/signed", result.Url);
        Assert.Equal("image/jpeg", result.ContentType);
        Assert.Equal("check.jpg", result.FileName);
        Assert.StartsWith("receipts/1/", expense.ReceiptKey);
        _storageMock.Verify(s => s.UploadAsync(expense.ReceiptKey!, ms, "image/jpeg", It.IsAny<CancellationToken>()), Times.Once);
        _uowMock.Verify(u => u.Save(), Times.Once);
    }

    [Fact]
    public async Task UploadReceiptAsync_ReplacingExisting_DeletesOldObject()
    {
        var expense = SetupAccessibleExpense(existingKey: "receipts/1/old.jpg");
        using var ms = new MemoryStream([0xFF, 0xD8, 0xFF]);

        _validatorMock.Setup(v => v.Validate(ms, 3, "new.jpg"))
            .Returns(new ValidatedReceiptFile("image/jpeg", ".jpg", "new.jpg"));
        _storageMock.Setup(s => s.GetPresignedUrlAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PresignedUrlResult("https://neon.test/new", DateTime.UtcNow.AddMinutes(15)));

        await _service.UploadReceiptAsync(1, ms, 3, "new.jpg", 10);

        _storageMock.Verify(s => s.DeleteAsync("receipts/1/old.jpg", It.IsAny<CancellationToken>()), Times.Once);
        Assert.NotEqual("receipts/1/old.jpg", expense.ReceiptKey);
    }

    [Fact]
    public async Task UploadReceiptAsync_DatabaseSaveFails_DeletesUploadedOrphanObject()
    {
        SetupAccessibleExpense();
        using var ms = new MemoryStream([0xFF, 0xD8, 0xFF]);

        _validatorMock.Setup(v => v.Validate(ms, 3, "check.jpg"))
            .Returns(new ValidatedReceiptFile("image/jpeg", ".jpg", "check.jpg"));
        _uowMock.Setup(u => u.Save()).Throws(new InvalidOperationException("DB down"));

        string? uploadedKey = null;
        _storageMock.Setup(s => s.UploadAsync(It.IsAny<string>(), ms, "image/jpeg", It.IsAny<CancellationToken>()))
            .Callback<string, Stream, string, CancellationToken>((k, _, _, _) => uploadedKey = k)
            .Returns(Task.CompletedTask);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _service.UploadReceiptAsync(1, ms, 3, "check.jpg", 10));

        Assert.NotNull(uploadedKey);
        _storageMock.Verify(s => s.DeleteAsync(uploadedKey!, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task UploadReceiptAsync_StorageFails_Throws503AndDoesNotSaveDb()
    {
        SetupAccessibleExpense();
        using var ms = new MemoryStream([0xFF, 0xD8, 0xFF]);

        _validatorMock.Setup(v => v.Validate(ms, 3, "check.jpg"))
            .Returns(new ValidatedReceiptFile("image/jpeg", ".jpg", "check.jpg"));
        _storageMock.Setup(s => s.UploadAsync(It.IsAny<string>(), ms, "image/jpeg", It.IsAny<CancellationToken>()))
            .ThrowsAsync(new StorageUnavailableException("S3 error"));

        await Assert.ThrowsAsync<StorageUnavailableException>(() =>
            _service.UploadReceiptAsync(1, ms, 3, "check.jpg", 10));

        _uowMock.Verify(u => u.Save(), Times.Never);
    }

    [Fact]
    public async Task UploadReceiptAsync_UnauthorizedUser_ThrowsForbiddenWithoutCallingStorage()
    {
        SetupAccessibleExpense(expenseId: 1, userId: 10);
        using var ms = new MemoryStream([0xFF, 0xD8, 0xFF]);

        await Assert.ThrowsAsync<ForbiddenException>(() =>
            _service.UploadReceiptAsync(1, ms, 3, "check.jpg", currentUserId: 999));

        _storageMock.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task GetReceiptAsync_ExpenseNotFound_ThrowsNotFound()
    {
        _expenseRepoMock.Setup(r => r.GetById(404)).Returns((Expense?)null);

        await Assert.ThrowsAsync<ExpenseNotFoundException>(() =>
            _service.GetReceiptAsync(404, 10));
    }

    [Fact]
    public async Task GetReceiptAsync_NoReceiptAttached_ThrowsReceiptNotFound()
    {
        SetupAccessibleExpense(existingKey: null);

        await Assert.ThrowsAsync<ReceiptNotFoundException>(() =>
            _service.GetReceiptAsync(1, 10));
    }

    [Fact]
    public async Task DeleteReceiptAsync_ExistingReceipt_DeletesFromStorageAndClearsDb()
    {
        var expense = SetupAccessibleExpense(existingKey: "receipts/1/abc.jpg");

        await _service.DeleteReceiptAsync(1, 10);

        _storageMock.Verify(s => s.DeleteAsync("receipts/1/abc.jpg", It.IsAny<CancellationToken>()), Times.Once);
        Assert.Null(expense.ReceiptKey);
        Assert.Null(expense.ReceiptContentType);
        Assert.Null(expense.ReceiptFileName);
        _uowMock.Verify(u => u.Save(), Times.Once);
    }
}