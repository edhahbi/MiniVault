#pragma warning disable CA1000
namespace MiniVault.Coordinator.Application.Common;

public sealed record ServiceError(string Code, string Message, int StatusCode);

public readonly record struct ServiceResult<T>(T? Value, ServiceError? Error)
{
    public bool IsSuccess => Error is null;

    public static ServiceResult<T> Ok(T value) => new(value, null);

    public static ServiceResult<T> Fail(string code, string message, int statusCode) =>
        new(default, new ServiceError(code, message, statusCode));
}

#pragma warning restore CA1000
