using Microsoft.Extensions.Caching.Memory;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using CACI_Life.Features.SiteMedia;

namespace CACI_Life.Features.Events;

public sealed class CalendarGlancePdfService(
    ISiteMediaService siteMedia,
    IWebHostEnvironment env,
    IHttpClientFactory httpClientFactory,
    IMemoryCache cache,
    ILogger<CalendarGlancePdfService> logger)
{
    public async Task<(byte[] PdfBytes, string FileName)?> GetCalendarGlancePdfAsync(
        CancellationToken cancellationToken = default)
    {
        var media = await siteMedia.GetAllAsync(cancellationToken);
        var imageUrl = SiteMediaHelper.GetUrl(media, SiteMediaKeys.EventsCalendarGlanceImage);
        var year = SiteMediaHelper.GetCalendarGlanceYear(media);
        var fileName = $"CACI_{year}_Calendar_At_A_Glance.pdf";

        if (string.IsNullOrWhiteSpace(imageUrl))
        {
            return null;
        }

        var cacheKey = $"CalendarGlancePdf::{imageUrl}::{year}";
        if (cache.TryGetValue(cacheKey, out byte[]? cachedPdf) && cachedPdf is { Length: > 0 })
        {
            return (cachedPdf, fileName);
        }

        var imageBytes = await LoadImageBytesAsync(imageUrl, cancellationToken);
        if (imageBytes is null || imageBytes.Length == 0)
        {
            return null;
        }

        try
        {
            QuestPDF.Settings.License = LicenseType.Community;
            var isPortrait = IsPortraitImage(imageBytes);

            var pdfBytes = Document.Create(container =>
            {
                container.Page(page =>
                {
                    page.Size(isPortrait ? PageSizes.Letter : PageSizes.Letter.Landscape());
                    page.Margin(0.25f, Unit.Inch);
                    page.PageColor(Colors.White);
                    page.Content()
                        .AlignCenter()
                        .AlignMiddle()
                        .Image(imageBytes)
                        .FitArea();
                });
            }).GeneratePdf();

            cache.Set(cacheKey, pdfBytes, TimeSpan.FromMinutes(10));
            return (pdfBytes, fileName);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to generate Calendar At A Glance PDF from '{ImageUrl}'.", imageUrl);
            return null;
        }
    }

    private async Task<byte[]?> LoadImageBytesAsync(string imageUrl, CancellationToken cancellationToken)
    {
        try
        {
            if (imageUrl.StartsWith('/'))
            {
                var webRoot = string.IsNullOrWhiteSpace(env.WebRootPath)
                    ? Path.Combine(env.ContentRootPath, "wwwroot")
                    : env.WebRootPath;
                var fullRoot = Path.GetFullPath(webRoot);
                var relativePath = imageUrl.TrimStart('/').Replace('/', Path.DirectorySeparatorChar);
                var candidatePath = Path.GetFullPath(Path.Combine(fullRoot, relativePath));

                if (!candidatePath.StartsWith(fullRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ||
                    !File.Exists(candidatePath))
                {
                    logger.LogWarning("Calendar At A Glance local image not found at '{Path}'.", candidatePath);
                    return null;
                }

                return await File.ReadAllBytesAsync(candidatePath, cancellationToken);
            }

            if (Uri.TryCreate(imageUrl, UriKind.Absolute, out var uri) &&
                (uri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ||
                 uri.Scheme.Equals(Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)))
            {
                var client = httpClientFactory.CreateClient("CalendarMedia");
                using var response = await client.GetAsync(uri, cancellationToken);
                if (!response.IsSuccessStatusCode)
                {
                    logger.LogWarning(
                        "Calendar At A Glance image fetch returned HTTP {StatusCode} for '{Url}'.",
                        (int)response.StatusCode,
                        uri);
                    return null;
                }

                return await response.Content.ReadAsByteArrayAsync(cancellationToken);
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Error loading Calendar At A Glance image from '{Url}'.", imageUrl);
        }

        return null;
    }

    private static bool IsPortraitImage(byte[] bytes)
    {
        // PNG IHDR check
        if (bytes.Length >= 24 &&
            bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47)
        {
            var width = (bytes[16] << 24) | (bytes[17] << 16) | (bytes[18] << 8) | bytes[19];
            var height = (bytes[20] << 24) | (bytes[21] << 16) | (bytes[22] << 8) | bytes[23];
            return height > width;
        }

        // JPEG SOF check
        if (bytes.Length >= 4 && bytes[0] == 0xFF && bytes[1] == 0xD8)
        {
            var i = 2;
            while (i + 9 < bytes.Length)
            {
                if (bytes[i] != 0xFF) break;
                var marker = bytes[i + 1];
                if (marker == 0xC0 || marker == 0xC2)
                {
                    var height = (bytes[i + 5] << 8) | bytes[i + 6];
                    var width = (bytes[i + 7] << 8) | bytes[i + 8];
                    return height > width;
                }
                var segLen = (bytes[i + 2] << 8) | bytes[i + 3];
                if (segLen < 2) break;
                i += 2 + segLen;
            }
        }

        return false;
    }
}
