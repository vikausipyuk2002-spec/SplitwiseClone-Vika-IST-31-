using Microsoft.AspNetCore.Http;
using Moq;
using SplitwiseClone.Exceptions;
using Xunit;

namespace UnitTest1;

public class GlobalExceptionHandlerTests
{
	private readonly Mock<IProblemDetailsService> _problemDetailsMock = new();
	private readonly GlobalExceptionHandler _handler;

	public GlobalExceptionHandlerTests()
	{
		_problemDetailsMock
			.Setup(p => p.TryWriteAsync(It.IsAny<ProblemDetailsContext>()))
			.ReturnsAsync(true);

		_handler = new GlobalExceptionHandler(_problemDetailsMock.Object);
	}

	[Theory]
	[InlineData(403)]
	[InlineData(413)]
	[InlineData(503)]
	public async Task TryHandleAsync_MapsReceiptAndLimitExceptionsToCorrectStatusCode(int expectedStatus)
	{
		Exception ex = expectedStatus switch
		{
			403 => new ForbiddenException("No access"),
			413 => new BadHttpRequestException("Too large", StatusCodes.Status413PayloadTooLarge),
			503 => new StorageUnavailableException("Storage down"),
			_ => throw new ArgumentOutOfRangeException(nameof(expectedStatus))
		};

		var context = new DefaultHttpContext();
		context.Request.Path = "/api/expenses/1/receipt";

		var handled = await _handler.TryHandleAsync(context, ex, CancellationToken.None);

		Assert.True(handled);
		Assert.Equal(expectedStatus, context.Response.StatusCode);
	}

	[Fact]
	public async Task TryHandleAsync_InvalidDataException_Returns413()
	{
		var context = new DefaultHttpContext();
		context.Request.Path = "/api/expenses/1/receipt";

		var handled = await _handler.TryHandleAsync(context, new InvalidDataException("Form limit exceeded"), CancellationToken.None);

		Assert.True(handled);
		Assert.Equal(StatusCodes.Status413PayloadTooLarge, context.Response.StatusCode);
	}
}