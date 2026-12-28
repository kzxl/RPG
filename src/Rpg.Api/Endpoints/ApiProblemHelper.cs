using Rpg.Application.Contracts;

namespace Rpg.Api.Endpoints;

public static class ApiProblemHelper
{
    public static IResult Problem(
        string title,
        string detail,
        int statusCode,
        string? errorKey = null,
        IReadOnlyList<StatusToastArgDto>? errorArgs = null)
    {
        if (string.IsNullOrWhiteSpace(errorKey))
        {
            return Results.Problem(title: title, detail: detail, statusCode: statusCode);
        }

        var ext = new Dictionary<string, object?>
        {
            ["errorKey"] = errorKey
        };
        if (errorArgs is { Count: > 0 })
        {
            ext["errorArgs"] = errorArgs;
        }
        return Results.Problem(title: title, detail: detail, statusCode: statusCode, extensions: ext);
    }

    public static IResult Problem(
        string title,
        string detail,
        int statusCode,
        StatusToastDto? structured)
        => Problem(title, detail, statusCode, structured?.MessageKey, structured?.Args);
}
