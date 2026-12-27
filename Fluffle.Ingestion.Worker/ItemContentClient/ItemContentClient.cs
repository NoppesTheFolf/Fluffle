using Fluffle.Ingestion.Api.Models.Items;

namespace Fluffle.Ingestion.Worker.ItemContentClient;

public class ItemContentClient : IItemContentClient
{
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<ItemContentClient> _logger;

    public ItemContentClient(IHttpClientFactory httpClientFactory, ILogger<ItemContentClient> logger)
    {
        _httpClientFactory = httpClientFactory;
        _logger = logger;
    }
    
    public async Task<(ImageModel, Stream)> DownloadAsync(ICollection<ImageModel> images)
    {
        var rankedImages = RankImages(images);

        using var httpClient = CreateClient();
        foreach (var image in rankedImages)
        {
            var stream = new MemoryStream();
            try
            {
                _logger.LogInformation("Downloading image from URL {Url}...", image.Url);
                
                using var request = CreateRequest(image.Url);
                using var response = await httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
                response.EnsureSuccessStatusCode();

                await using (var contentStream = await response.Content.ReadAsStreamAsync())
                {
                    await contentStream.CopyToAsync(stream);
                }
                stream.Position = 0;
                
                return (image, stream);
            }
            catch (Exception e)
            {
                await stream.DisposeAsync();
                
                if (e is not HttpRequestException httpRequestException)
                    throw;

                if (httpRequestException.StatusCode == null)
                    throw;

                _logger.LogWarning("Failed to download image from URL {Url} with status code {StatusCode}.", image.Url, httpRequestException.StatusCode);
            }
        }

        throw new Exception("No images could be downloaded.");
    }

    private static List<ImageModel> RankImages(ICollection<ImageModel> images)
    {
        // Prefer the smallest images with a decent resolution
        var rankedImages = images
            .Where(x => x is { Width: >= 400, Height: >= 400 })
            .OrderBy(x => x.Width * x.Height)
            .ToList();

        if (rankedImages.Count > 0)
            return rankedImages;

        // Else order by the largest and only use the largest available image
        var largestImage = images
            .OrderByDescending(x => x.Width * x.Height)
            .First();

        return [largestImage];
    }

    private HttpClient CreateClient()
    {
        var httpClient = _httpClientFactory.CreateClient(nameof(ItemContentClient));
        httpClient.DefaultRequestHeaders.UserAgent.ParseAdd("fluffle-ingestion-worker");

        return httpClient;
    }

    private HttpRequestMessage CreateRequest(string url)
    {
        var uri = new Uri(url, UriKind.Absolute);
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        try
        {
            if (uri.Host.EndsWith(".metapix.net", StringComparison.OrdinalIgnoreCase))
            {
                request.Headers.Referrer = new Uri("https://inkbunny.net/");
            }
            
            return request;
        }
        catch
        {
            request.Dispose();
            throw;
        }
    }
}
