namespace Analyzer.Api.Controllers.V2;

using System.Text.Json;
using System.Text.RegularExpressions;
using Analyzer.Infrastructure.Providers;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

[Authorize]
[ApiController]
[Route("api/v2/integrations/github/repos")]
public sealed partial class GitHubReleasesController(GitHubReleaseClient client, ILogger<GitHubReleasesController> logger)
    : ControllerBase
{
    [HttpGet("{owner}/{repo}/latest-release")]
    [ActionName("getLatestGitHubRelease")]
    [ProducesResponseType<GitHubRelease>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status502BadGateway)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status504GatewayTimeout)]
    public async Task<ActionResult<GitHubRelease>> GetLatest(string owner, string repo, CancellationToken cancellationToken)
    {
        if (!OwnerPattern().IsMatch(owner) || !RepoPattern().IsMatch(repo) || repo is "." or "..")
        {
            return Problem(statusCode: StatusCodes.Status400BadRequest, title: "Некорректное имя владельца или репозитория.");
        }

        try
        {
            var release = await client.GetLatestAsync(owner, repo, cancellationToken);
            return release is null
                ? Problem(statusCode: StatusCodes.Status404NotFound, title: "Публичный репозиторий или релиз не найден.")
                : Ok(release);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return Problem(statusCode: StatusCodes.Status504GatewayTimeout, title: "GitHub не ответил вовремя.");
        }
        catch (Exception exception) when (exception is HttpRequestException or JsonException)
        {
            logger.LogWarning(exception, "Ошибка получения релиза GitHub для {Owner}/{Repo}", owner, repo);
            return Problem(statusCode: StatusCodes.Status502BadGateway, title: "Не удалось получить релиз из GitHub.");
        }
    }

    [GeneratedRegex(@"\A[a-zA-Z0-9](?:[a-zA-Z0-9-]{0,37}[a-zA-Z0-9])?\z")]
    private static partial Regex OwnerPattern();

    [GeneratedRegex(@"\A[a-zA-Z0-9_.-]{1,100}\z")]
    private static partial Regex RepoPattern();
}
