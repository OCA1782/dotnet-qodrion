using Microsoft.Extensions.Options;

namespace Qodrion.Api.Scans;

public static class FolderBrowseEndpoints
{
    public static void MapFolderBrowseEndpoints(this WebApplication app)
    {
        // Yalnızca kimliği doğrulanmış kullanıcılar; yalnızca QODRION_SCAN_ROOT altı, salt okunur, yalnız klasör adları.
        app.MapGet("/api/fs/browse", (string? path, IOptions<ScanPathOptions> options) =>
        {
            var (ok, listing, error) = FolderBrowser.Browse(options.Value.HostRoot, path);
            return ok
                ? Results.Ok(listing)
                : Results.BadRequest(new { message = error });
        }).RequireAuthorization().Produces<FolderListing>();
    }
}
