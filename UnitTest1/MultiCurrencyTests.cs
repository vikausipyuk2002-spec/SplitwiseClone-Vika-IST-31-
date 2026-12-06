using System.Net;
using System.Text;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Moq;
using SplitwiseClone.DTOs;
using SplitwiseClone.Exceptions;
using SplitwiseClone.Models;
using SplitwiseClone.Repositories;
using SplitwiseClone.Services;
using SplitwiseClone.Validators;
using Xunit;

namespace UnitTest1;

public class MultiCurrencyTests
{
    private readonly Mock<IUnitOfWork> _uow = new();
    private readonly Mock<IRepository<Group>> _groups = new();
    private readonly Mock<IRepository<GroupMember>> _members = new();
    private readonly Mock<IRepository<Expense>> _expenses = new();
    private readonly Mock<IExchangeRateProvider> _rates = new();

    public MultiCurrencyTests()
    {
        _uow.Setup(u => u.Groups).Returns(_groups.Object);
        _uow.Setup(u => u.GroupMembers).Returns(_members.Object);
        _uow.Setup(u => u.Expenses).Returns(_expenses.Object);
    }

    [Fact]
    public async Task AddExpenseAsync_ForeignCurrency_ConvertsAndRoundsShares()
    {
        _groups.Setup(r => r.GetById(1)).Returns(new Group { Id = 1, Name = "Trip", Currency = "UAH" });
        _members.Setup(r => r.GetAll()).Returns(
        [
            new GroupMember { GroupId = 1, UserId = 1 },
            new GroupMember { GroupId = 1, UserId = 2 },
            new GroupMember { GroupId = 1, UserId = 3 }
        ]);
        _rates.Setup(r => r.GetRateAsync("EUR", "UAH", new DateOnly(2026, 11, 27), It.IsAny<CancellationToken>()))
            .ReturnsAsync(49.4942m);

        var service = new GroupService(_uow.Object, _rates.Object);
        var dto = new CreateExpenseDto(
            Description: "Hotel",
            Amount: 100m,
            Splits:
            [
                new SplitDto(1, 100m, 33.34m),
                new SplitDto(2, 0m, 33.33m),
                new SplitDto(3, 0m, 33.33m)
            ],
            Currency: "eur",
            Date: new DateTime(2026, 11, 27, 12, 0, 0, DateTimeKind.Utc));

        var result = await service.AddExpenseAsync(1, dto, currentUserId: 1);

        Assert.Equal(4949.42m, result.Amount);
        Assert.Equal(100m, result.OriginalAmount);
        Assert.Equal("EUR", result.OriginalCurrency);
        Assert.Equal(49.4942m, result.ExchangeRate);
        Assert.Equal("UAH", result.GroupCurrency);
        Assert.Equal(result.Amount, result.Participants.Sum(p => p.PaidShare));
        Assert.Equal(result.Amount, result.Participants.Sum(p => p.OwedShare));
        _uow.Verify(u => u.Save(), Times.Once);
    }

    [Fact]
    public async Task AddExpenseAsync_SameCurrency_DoesNotCallRateProvider()
    {
        _groups.Setup(r => r.GetById(1)).Returns(new Group { Id = 1, Name = "Trip", Currency = "UAH" });
        _members.Setup(r => r.GetAll()).Returns([new GroupMember { GroupId = 1, UserId = 1 }]);

        var service = new GroupService(_uow.Object, _rates.Object);
        var dto = new CreateExpenseDto(
            Description: "Coffee",
            Amount: 120m,
            Splits: [new SplitDto(1, 120m, 120m)],
            Currency: "UAH");

        var result = await service.AddExpenseAsync(1, dto, currentUserId: 1);

        Assert.Equal(120m, result.Amount);
        Assert.Equal(1m, result.ExchangeRate);
        _rates.Verify(r => r.GetRateAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task AddExpenseAsync_ProviderFails_DoesNotSaveExpense()
    {
        _groups.Setup(r => r.GetById(1)).Returns(new Group { Id = 1, Name = "Trip", Currency = "UAH" });
        _members.Setup(r => r.GetAll()).Returns([new GroupMember { GroupId = 1, UserId = 1 }]);
        _rates.Setup(r => r.GetRateAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new ExchangeRateUnavailableException("NBU down"));

        var service = new GroupService(_uow.Object, _rates.Object);
        var dto = new CreateExpenseDto("Dinner", 50m, [new SplitDto(1, 50m, 50m)], Currency: "EUR");

        await Assert.ThrowsAsync<ExchangeRateUnavailableException>(() => service.AddExpenseAsync(1, dto, 1));
        _expenses.Verify(r => r.Add(It.IsAny<Expense>()), Times.Never);
        _uow.Verify(u => u.Save(), Times.Never);
    }

    [Fact]
    public async Task NbuProvider_ParsesRateAndUsesCacheOnSecondCall()
    {
        var handler = new FakeHttpMessageHandler(_ =>
            new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""[{"r030":978,"txt":"Євро","rate":49.4942,"cc":"EUR","exchangedate":"27.11.2026"}]""", Encoding.UTF8, "application/json")
            });

        var provider = CreateNbuProvider(handler);
        var date = new DateOnly(2026, 11, 27);

        var first = await provider.GetRateAsync("EUR", "UAH", date);
        var second = await provider.GetRateAsync("EUR", "UAH", date);

        Assert.Equal(49.4942m, first);
        Assert.Equal(49.4942m, second);
        Assert.Equal(1, handler.CallCount);
    }

    [Fact]
    public async Task NbuProvider_CrossRateViaUah_RoundsToSixDecimals()
    {
        var handler = new FakeHttpMessageHandler(req =>
        {
            var url = req.RequestUri!.ToString();
            var json = url.Contains("valcode=EUR")
                ? """[{"rate":45.0000,"cc":"EUR"}]"""
                : """[{"rate":41.0000,"cc":"USD"}]""";

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            };
        });

        var provider = CreateNbuProvider(handler);
        var rate = await provider.GetRateAsync("EUR", "USD", new DateOnly(2026, 11, 27));

        Assert.Equal(1.097561m, rate);
        Assert.Equal(2, handler.CallCount);
    }

    [Fact]
    public async Task NbuProvider_UahToUah_MakesNoHttpCall()
    {
        var handler = new FakeHttpMessageHandler(_ => throw new InvalidOperationException("Should not be called"));
        var provider = CreateNbuProvider(handler);

        var rate = await provider.GetRateAsync("UAH", "UAH", new DateOnly(2026, 11, 27));

        Assert.Equal(1m, rate);
        Assert.Equal(0, handler.CallCount);
    }

    [Fact]
    public async Task NbuProvider_EmptyArrayResponse_ThrowsCustomValidationException()
    {
        var handler = new FakeHttpMessageHandler(_ =>
            new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("[]", Encoding.UTF8, "application/json")
            });

        var provider = CreateNbuProvider(handler);

        var ex = await Assert.ThrowsAsync<CustomValidationException>(() =>
            provider.GetRateAsync("XYZ", "UAH", new DateOnly(2026, 11, 27)));

        var errorText = string.Join(" ", ex.Errors);
        Assert.Contains("XYZ", errorText);
        Assert.Contains("2026-11-27", errorText);
    }

    [Fact]
    public async Task NbuProvider_HttpFailure_ThrowsExchangeRateUnavailableException()
    {
        var handler = new FakeHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        var provider = CreateNbuProvider(handler);

        await Assert.ThrowsAsync<ExchangeRateUnavailableException>(() =>
            provider.GetRateAsync("EUR", "UAH", new DateOnly(2026, 11, 27)));
    }

    [Theory]
    [InlineData("UAH", true)]
    [InlineData("eur", true)]
    [InlineData(null, true)]
    [InlineData("EU", false)]
    [InlineData("EURO", false)]
    [InlineData("123", false)]
    public void CurrencyValidators_ValidateIso4217Code(string? currency, bool expectedValid)
    {
        var groupValidator = new CreateGroupDtoValidator();
        var expenseValidator = new CreateExpenseDtoValidator();

        var groupResult = groupValidator.Validate(new CreateGroupDto("Trip", null, currency));
        var expenseResult = expenseValidator.Validate(new CreateExpenseDto("Food", 100m, [new SplitDto(1, 100m, 100m)], currency));

        Assert.Equal(expectedValid, groupResult.IsValid);
        Assert.Equal(expectedValid, expenseResult.IsValid);
    }

    [Fact]
    public void CreateExpenseDtoValidator_DefaultDate_FailsValidation()
    {
        var validator = new CreateExpenseDtoValidator();
        var dto = new CreateExpenseDto("Food", 100m, [new SplitDto(1, 100m, 100m)], "EUR", default(DateTime));

        var result = validator.Validate(dto);

        Assert.False(result.IsValid);
    }

    private static NbuExchangeRateProvider CreateNbuProvider(HttpMessageHandler handler)
    {
        var client = new HttpClient(handler);
        var cache = new MemoryCache(new MemoryCacheOptions());
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["NbuApi:BaseUrl"] = "https://fake-nbu.local/exchange"
            })
            .Build();

        return new NbuExchangeRateProvider(client, cache, config);
    }

    private sealed class FakeHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        public int CallCount { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            CallCount++;
            return Task.FromResult(responder(request));
        }
    }
}