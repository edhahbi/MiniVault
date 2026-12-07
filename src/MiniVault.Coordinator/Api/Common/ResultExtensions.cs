using MiniVault.Coordinator.Application.Common;

namespace MiniVault.Coordinator.Api.Common;

public static class ResultExtensions
{
    public static IResult ToHttpResult<T>(this ServiceResult<T> result, Func<T, IResult>? onSuccess = null)
    {
        if (result.IsSuccess && result.Value is not null)
        {
            return onSuccess is null ? TypedResults.Ok(result.Value) : onSuccess(result.Value);
        }

        var error = result.Error;
        return error is null
            ? Problems.Internal()
            : Problems.Create(error.StatusCode, error.Code, error.Message);
    }
}
