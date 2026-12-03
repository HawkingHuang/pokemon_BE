using Microsoft.AspNetCore.Mvc;

namespace api.Controllers;

// controllers return errors through these helpers, so every error body is ProblemDetails with a detail message
public abstract class ApiControllerBase : ControllerBase
{
    protected ObjectResult UnauthorizedProblem(string detail) =>
        Problem(detail: detail, statusCode: StatusCodes.Status401Unauthorized);

    protected ObjectResult NotFoundProblem(string detail) =>
        Problem(detail: detail, statusCode: StatusCodes.Status404NotFound);

    protected ObjectResult ConflictProblem(string detail) =>
        Problem(detail: detail, statusCode: StatusCodes.Status409Conflict);
}
