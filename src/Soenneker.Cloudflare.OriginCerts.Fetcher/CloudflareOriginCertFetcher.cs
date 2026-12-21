using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography.X509Certificates;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Soenneker.Cloudflare.OriginCerts.Fetcher.Abstract;
using Soenneker.Extensions.String;
using Soenneker.Extensions.Task;
using Soenneker.Extensions.ValueTask;
using System.Security.Cryptography;
using System;
using System.Buffers;
using Soenneker.Utils.HttpClientCache.Abstract;

namespace Soenneker.Cloudflare.OriginCerts.Fetcher;

/// <inheritdoc cref="ICloudflareOriginCertFetcher" />
public sealed class CloudflareOriginCertFetcher : ICloudflareOriginCertFetcher
{

    private const string PemUrl = "https://developers.cloudflare.com/ssl/static/authenticated_origin_pull_ca.pem";
    private readonly IHttpClientCache _httpClientCache;

    public CloudflareOriginCertFetcher(IHttpClientCache httpClientCache)
    {
        _httpClientCache = httpClientCache;
    }

    public async ValueTask<List<string>> GetSharedAopThumbprints(CancellationToken cancellationToken = default)
    {
        HttpClient client = await _httpClientCache.Get(nameof(CloudflareOriginCertFetcher), cancellationToken: cancellationToken)
                                                  .NoSync();

        string pem = await client.GetStringAsync(PemUrl, cancellationToken)
                                 .NoSync();
        return ParsePemThumbprints(pem);
    }

    public async ValueTask<string> GetSharedAopCertificatePem(CancellationToken cancellationToken = default)
    {
        HttpClient client = await _httpClientCache.Get(nameof(CloudflareOriginCertFetcher), cancellationToken: cancellationToken)
                                                  .NoSync();

        return await client.GetStringAsync(PemUrl, cancellationToken)
                           .NoSync();
    }

    /// <summary>
    /// Parses one or more PEM certificates and returns SHA-256 thumbprints.
    /// </summary>
    public static List<string> ParsePemThumbprints(string pem)
    {
        ArgumentNullException.ThrowIfNull(pem, "input");
        const string begin = "-----BEGIN CERTIFICATE-----";
        const string end = "-----END CERTIFICATE-----";
        var results = new List<string>();
        Regex regex = CertRegex.PemCertRegex();

        foreach (ValueMatch match in regex.EnumerateMatches(pem))
        {
            ReadOnlySpan<char> payload = pem.AsSpan(match.Index + begin.Length, match.Length - begin.Length - end.Length);
            byte[] buffer = ArrayPool<byte>.Shared.Rent(payload.Length);
            try
            {
                if (Convert.TryFromBase64Chars(payload, buffer, out int written))
                {
                    using X509Certificate2 cert = X509CertificateLoader.LoadCertificate(buffer.AsSpan(0, written));
                    results.Add(cert.GetCertHashString(HashAlgorithmName.SHA256));
                }
                else
                {
                    // Preserve support for non-ASCII whitespace accepted by the original decoder.
                    byte[] raw = payload.ToString().RemoveWhiteSpace().ToBytesFromBase64();
                    using X509Certificate2 cert = X509CertificateLoader.LoadCertificate(raw);
                    results.Add(cert.GetCertHashString(HashAlgorithmName.SHA256));
                }
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }
        }

        if (results.Count == 0)
            throw new InvalidDataException("The response did not contain a PEM certificate.");

        return results;
    }
}
