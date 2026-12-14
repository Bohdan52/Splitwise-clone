using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using task2.Exceptions;
using task2.Middleware;
using Xunit;

namespace task2.Tests;

public class GlobalExceptionHandlerTests
{

    private static async Task<int> HandleStatusAsync(Exception exception)
    {
        var context = new DefaultHttpContext
        {
            RequestServices = new ServiceCollection().BuildServiceProvider()
        };
        context.Response.Body = new MemoryStream();

        var handled = await new GlobalExceptionHandler().TryHandleAsync(context, exception, CancellationToken.None);

        Assert.True(handled);
        return context.Response.StatusCode;
    }

    [Fact]
    public async Task ExternalServiceUnavailable_IsReturnedAs503ProblemDetails()
    {
        var context = new DefaultHttpContext
        {
            RequestServices = new ServiceCollection().BuildServiceProvider()
        };
        context.Request.Path = "/api/expenses";
        context.Response.Body = new MemoryStream();

        var handled = await new GlobalExceptionHandler().TryHandleAsync(
            context,
            new ExternalServiceUnavailableException("Сервіс курсів валют НБУ тимчасово недоступний."),
            CancellationToken.None);

        Assert.True(handled);
        Assert.Equal(503, context.Response.StatusCode);

        context.Response.Body.Position = 0;
        using var json = await JsonDocument.ParseAsync(context.Response.Body);
        Assert.Equal(503, json.RootElement.GetProperty("status").GetInt32());
        Assert.Contains("НБУ", json.RootElement.GetProperty("title").GetString());
        Assert.Equal("/api/expenses", json.RootElement.GetProperty("instance").GetString());
    }
    [Fact]
    public async Task Forbidden_IsReturnedAs403()
    {
        Assert.Equal(403, await HandleStatusAsync(new ForbiddenException("no access")));
    }

    [Fact]
    public async Task BadHttpRequest413_IsReturnedAs413()
    {
        var exception = new BadHttpRequestException("Request body too large.", StatusCodes.Status413PayloadTooLarge);

        Assert.Equal(413, await HandleStatusAsync(exception));
    }

    [Fact]
    public async Task InvalidDataException_IsReturnedAs413()
    {
        var exception = new InvalidDataException("Multipart body length limit 6291456 exceeded.");

        Assert.Equal(413, await HandleStatusAsync(exception));
    }
}