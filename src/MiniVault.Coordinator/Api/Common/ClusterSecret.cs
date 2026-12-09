using System.Security.Cryptography;
using System.Text;

using Microsoft.Extensions.Options;

using MiniVault.Coordinator.Configuration;

namespace MiniVault.Coordinator.Api.Common;

public static class ClusterSecret
{
    public const string HeaderName = "X-Cluster-Secret";

    public static bool IsValid(HttpContext context, IOptions<ClusterOptions> options)
    {
        var provided = context.Request.Headers[HeaderName].ToString();
        var expected = options.Value.SharedSecret;
        if (string.IsNullOrEmpty(provided) || string.IsNullOrEmpty(expected))
        {
            return false;
        }

        var providedBytes = Encoding.UTF8.GetBytes(provided);
        var expectedBytes = Encoding.UTF8.GetBytes(expected);

        return providedBytes.Length == expectedBytes.Length
            && CryptographicOperations.FixedTimeEquals(providedBytes, expectedBytes);
    }
}