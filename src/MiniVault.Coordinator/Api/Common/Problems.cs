using Microsoft.AspNetCore.Http.HttpResults;

namespace MiniVault.Coordinator.Api.Common;

public static class Problems
{
    public static ProblemHttpResult Create(int statusCode, string code, string detail, string? title = null) =>
        TypedResults.Problem(
            detail: detail,
            statusCode: statusCode,
            title: title,
            extensions: new Dictionary<string, object?> { ["code"] = code });

    public static ProblemHttpResult Validation(string detail) =>
        Create(StatusCodes.Status400BadRequest, "validation-failed", detail, "Validation failed");

    public static ProblemHttpResult Unauthorized(string detail = "Authentication is required.") =>
        Create(StatusCodes.Status401Unauthorized, "unauthorized", detail);

    public static ProblemHttpResult NotFound(string detail = "The requested resource was not found.") =>
        Create(StatusCodes.Status404NotFound, "not-found", detail);

    public static ProblemHttpResult Internal(string detail = "An unexpected error occurred.") =>
        Create(StatusCodes.Status500InternalServerError, "internal-error", detail);
}