namespace Analyzer.Client.Infrastructure;

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MudBlazor;
using Microsoft.AspNetCore.Components;
using Serilog;

public class ErrorHandler(ISnackbar snackbar, NavigationManager navManager) : DelegatingHandler
{
    private record HttpErrorResponse(string Type, string Title, int Status, string Detail, string TraceId);

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, CancellationToken cancellationToken)
    {
        try
        {
            var response = await base.SendAsync(request, cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                var errorMessage = await GetErrorMessageAsync(response, cancellationToken);

                snackbar.Add(errorMessage, Severity.Error, config =>
                {
                    config.ShowCloseIcon = true;
                    config.RequireInteraction = true;
                });
            }

            return response;
        }
        catch (HttpRequestException ex)
        {
            Log.Error(ex, "Нет связи с сервером.");
            snackbar.Add("Нет связи с сервером. Проверьте подключение.", Severity.Error);
            throw;
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Неизвестная ошибка");
            throw;
        }
    }

    private async Task<string> GetErrorMessageAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (response.Content is not null)
            await response.Content.LoadIntoBufferAsync();

        if (response.StatusCode == HttpStatusCode.Unauthorized)
        {
            navManager.NavigateTo("login", forceLoad: true);
            return "Сессия истекла или вы не авторизованы. Пожалуйста, войдите заново.";
        }

        if (response.StatusCode == HttpStatusCode.Forbidden)
            return "У вас нет прав для выполнения этой операции.";

        var mediaType = response.Content?.Headers.ContentType?.MediaType;
        if (mediaType is not null && (mediaType.Contains("application/json") || mediaType.Contains("problem+json")))
            return await ReadJsonErrorAsync(response, cancellationToken);

        var rawContent = await response.Content!.ReadAsStringAsync(cancellationToken);
        return string.IsNullOrWhiteSpace(rawContent)
            ? $"Ошибка сервера: {(int)response.StatusCode}"
            : $"Ошибка {(int)response.StatusCode}: {rawContent}";
    }

    private static async Task<string> ReadJsonErrorAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        var fallbackMessage = $"Ошибка сервера: {response.StatusCode}";
        try
        {
            var errorContent = await response.Content!
                .ReadFromJsonAsync<HttpErrorResponse>(cancellationToken: cancellationToken);
            return errorContent?.Detail ?? errorContent?.Title ?? fallbackMessage;
        }
        catch (JsonException ex)
        {
            Log.Error(ex, "Ошибка парсинга ответа.");
            return fallbackMessage;
        }
    }
}
