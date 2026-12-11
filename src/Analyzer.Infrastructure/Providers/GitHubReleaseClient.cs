namespace Analyzer.Infrastructure.Providers;

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

public sealed record GitHubRelease(string TagName, string HtmlUrl, DateTimeOffset PublishedAt);

public sealed class GitHubReleaseClient(HttpClient client)
{
    public async Task<GitHubRelease?> GetLatestAsync(string owner, string repo, CancellationToken cancellationToken)
    {
        var path = $"repos/{Uri.EscapeDataString(owner)}/{Uri.EscapeDataString(repo)}/releases/latest";
        using var response = await client.GetAsync(path, cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        response.EnsureSuccessStatusCode();
        var release = await response.Content.ReadFromJsonAsync<ReleaseResponse>(cancellationToken);
        if (release is null || string.IsNullOrWhiteSpace(release.TagName) ||
            !Uri.TryCreate(release.HtmlUrl, UriKind.Absolute, out var url) || url.Scheme != Uri.UriSchemeHttps ||
            release.PublishedAt is null)
        {
            throw new JsonException("GitHub вернул неполные данные о релизе.");
        }

        return new GitHubRelease(release.TagName, url.AbsoluteUri, release.PublishedAt.Value);
    }

    private sealed record ReleaseResponse(
        [property: JsonPropertyName("tag_name")] string? TagName,
        [property: JsonPropertyName("html_url")] string? HtmlUrl,
        [property: JsonPropertyName("published_at")] DateTimeOffset? PublishedAt);
}
