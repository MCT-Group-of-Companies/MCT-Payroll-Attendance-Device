using System.Collections.Concurrent;
using System.IO.Compression;
using MCT.PayrollAttendance.Services;
using MCT.PayrollAttendance.Services.Attendance;

namespace MCT.PayrollAttendance.Data.LocalMock;

/// <summary>
/// In-memory stand-in for Supabase Storage used in local mock mode so uploaded attendance files stay local.
/// </summary>
public sealed class LocalMockStorageClient : ISupabaseStorageClient
{
    public const string DefaultBucket = "local-mock-attendance";

    private readonly ConcurrentDictionary<string, byte[]> _objects = new(StringComparer.Ordinal);

    public long MaxAllowedBytes => 10 * 1024 * 1024;

    public Task<ServiceResult<StorageUploadOutcome>> UploadAdaptiveAsync(
        long companyId,
        string fileName,
        ReadOnlyMemory<byte> rawBytes,
        CancellationToken ct = default)
    {
        if (rawBytes.Length == 0)
        {
            return Task.FromResult(ServiceResult<StorageUploadOutcome>.Fail(
                ServiceErrorCode.ValidationError,
                "The selected attendance file is empty."));
        }

        if (rawBytes.Length > MaxAllowedBytes)
        {
            return Task.FromResult(ServiceResult<StorageUploadOutcome>.Fail(
                ServiceErrorCode.ValidationError,
                $"The file exceeds the maximum allowed size of {MaxAllowedBytes / (1024 * 1024)} MB."));
        }

        byte[] compressed = CompressGzip(rawBytes.Span);
        bool useGzip = compressed.Length < rawBytes.Length;
        byte[] stored = useGzip ? compressed : rawBytes.ToArray();
        string compression = useGzip ? "GZIP" : "NONE";
        string ext = Path.GetExtension(fileName).ToLowerInvariant();
        string contentType = ext switch
        {
            ".csv" => "text/csv",
            ".xlsx" => "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            ".xls" => "application/vnd.ms-excel",
            _ => "application/octet-stream"
        };

        string safeName = Path.GetFileNameWithoutExtension(fileName).Replace(' ', '_');
        string storagePath = useGzip
            ? $"{companyId}/{Guid.NewGuid():N}_{safeName}.gz"
            : $"{companyId}/{Guid.NewGuid():N}_{safeName}{ext}";

        _objects[KeyOf(DefaultBucket, storagePath)] = stored;

        return Task.FromResult(ServiceResult<StorageUploadOutcome>.Ok(
            new StorageUploadOutcome(
                DefaultBucket,
                storagePath,
                compression,
                contentType,
                rawBytes.Length,
                stored.Length)));
    }

    public Task<ServiceResult<byte[]>> DownloadAndDecompressAsync(
        string bucket,
        string storagePath,
        string compression,
        CancellationToken ct = default)
    {
        if (!_objects.TryGetValue(KeyOf(bucket, storagePath), out byte[]? stored))
        {
            return Task.FromResult(ServiceResult<byte[]>.Fail(
                ServiceErrorCode.NotFound,
                "The requested mock attendance file was not found in local storage."));
        }

        byte[] result = string.Equals(compression, "GZIP", StringComparison.OrdinalIgnoreCase)
            ? DecompressGzip(stored)
            : stored.ToArray();

        return Task.FromResult(ServiceResult<byte[]>.Ok(result));
    }

    public Task<ServiceResult<bool>> DeleteObjectAsync(
        string bucket,
        string storagePath,
        CancellationToken ct = default)
    {
        _objects.TryRemove(KeyOf(bucket, storagePath), out _);
        return Task.FromResult(ServiceResult<bool>.Ok(true));
    }

    private static string KeyOf(string bucket, string storagePath) => $"{bucket}/{storagePath}";

    private static byte[] CompressGzip(ReadOnlySpan<byte> source)
    {
        using var output = new MemoryStream();
        using (var gzip = new GZipStream(output, CompressionLevel.Optimal, leaveOpen: true))
        {
            gzip.Write(source);
        }
        return output.ToArray();
    }

    private static byte[] DecompressGzip(byte[] compressed)
    {
        using var input = new MemoryStream(compressed);
        using var gzip = new GZipStream(input, CompressionMode.Decompress);
        using var output = new MemoryStream();
        gzip.CopyTo(output);
        return output.ToArray();
    }
}
