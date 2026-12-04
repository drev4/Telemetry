using System.Security.Cryptography;
using System.Text;

namespace Ltz.Api;

/// <summary>Marks an endpoint that needs <c>X-Api-Key</c> (also read by the OpenAPI transformer).</summary>
public sealed record RequiresApiKey;

public static class ApiKey
{
    public const string Header = "X-Api-Key";

    /// <summary>Compares X-Api-Key with Api:UploadKey in constant time; with no key configured every request is refused.</summary>
    public static RouteHandlerBuilder RequireApiKey(this RouteHandlerBuilder b) => b.WithMetadata(new RequiresApiKey())
        .AddEndpointFilter(async (ctx, next) =>
        {
            var http = ctx.HttpContext;
            var configured = http.RequestServices.GetRequiredService<IConfiguration>()["Api:UploadKey"];
            var given = http.Request.Headers[Header].ToString();
            // hashing gives equal-length inputs, so FixedTimeEquals does not leak the key length
            if (string.IsNullOrEmpty(configured)
                || !CryptographicOperations.FixedTimeEquals(SHA256.HashData(Encoding.UTF8.GetBytes(given)), SHA256.HashData(Encoding.UTF8.GetBytes(configured))))
                return Results.Problem(statusCode: StatusCodes.Status401Unauthorized, title: "Missing or invalid API key");
            return await next(ctx);
        });
}
