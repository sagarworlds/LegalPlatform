using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using Amazon.S3.Util;

namespace DocumentService.Storage;

/// <summary>
/// S3-compatible implementation of <see cref="IDocumentStorage"/>. One instance serves the whole service, so it can
/// remember that its bucket exists.
/// </summary>
public sealed class S3DocumentStorage : IDocumentStorage, IDisposable
{
    private const string BucketName = "legal-documents";

    // The gateway abandons a request after 100 seconds. A store that accepts connections and never answers must be given up
    // on well before that, so the caller gets this service's explanation: two tries of 25 seconds each.
    private static readonly TimeSpan AttemptTimeout = TimeSpan.FromSeconds(25);
    private const int Retries = 1;

    private readonly IAmazonS3 _s3Client;
    private readonly SemaphoreSlim _bucketCheck = new(1, 1);
    private volatile bool _bucketExists;

    public S3DocumentStorage(IAmazonS3 s3Client)
    {
        _s3Client = s3Client;
    }

    /// <summary>The client settings this adapter expects: path-style addresses and a bounded wait.</summary>
    public static AmazonS3Config ClientConfig(string serviceUrl) => new()
    {
        ServiceURL = serviceUrl,
        ForcePathStyle = true,
        Timeout = AttemptTimeout,
        MaxErrorRetry = Retries
    };

    public async Task SaveAsync(string storagePath, Stream content, CancellationToken cancellationToken = default)
    {
        try
        {
            await EnsureBucketExistsAsync(cancellationToken);
            await _s3Client.PutObjectAsync(new PutObjectRequest
            {
                BucketName = BucketName,
                Key = storagePath,
                InputStream = content
            }, cancellationToken);
        }
        catch (Exception ex) when (IsStorageFailure(ex))
        {
            // Someone removed the bucket since it was last seen: look again before the next upload.
            if (ex is AmazonS3Exception { ErrorCode: "NoSuchBucket" })
            {
                _bucketExists = false;
            }

            throw new DocumentStorageException($"Failed to store '{storagePath}' in bucket '{BucketName}'.", ex);
        }
    }

    public async Task<Stream> OpenReadAsync(string storagePath, CancellationToken cancellationToken = default)
    {
        try
        {
            var response = await _s3Client.GetObjectAsync(BucketName, storagePath, cancellationToken);
            return response.ResponseStream;
        }
        catch (AmazonS3Exception ex) when (ex.ErrorCode == "NoSuchKey")
        {
            throw new DocumentContentMissingException($"'{storagePath}' is not in bucket '{BucketName}'.", ex);
        }
        catch (Exception ex) when (IsStorageFailure(ex))
        {
            throw new DocumentStorageException($"Failed to read '{storagePath}' from bucket '{BucketName}'.", ex);
        }
    }

    public async Task DeleteAsync(string storagePath, CancellationToken cancellationToken = default)
    {
        try
        {
            await _s3Client.DeleteObjectAsync(BucketName, storagePath, cancellationToken);
        }
        catch (Exception ex) when (IsStorageFailure(ex))
        {
            throw new DocumentStorageException($"Failed to delete '{storagePath}' from bucket '{BucketName}'.", ex);
        }
    }

    public void Dispose() => _bucketCheck.Dispose();

    // An error the store answered with, one the SDK raised itself, or a store that was unreachable, silent or cut the
    // connection: the SDK reports those last three with the plain .NET exception, not one of its own.
    private static bool IsStorageFailure(Exception ex) =>
        ex is AmazonServiceException or AmazonClientException or HttpRequestException or IOException or TimeoutException;

    private async Task EnsureBucketExistsAsync(CancellationToken cancellationToken)
    {
        if (_bucketExists)
        {
            return;
        }

        // One check at a time: two first uploads must not both try to create the bucket.
        await _bucketCheck.WaitAsync(cancellationToken);
        try
        {
            if (_bucketExists)
            {
                return;
            }

            if (!await AmazonS3Util.DoesS3BucketExistV2Async(_s3Client, BucketName))
            {
                await _s3Client.PutBucketAsync(BucketName, cancellationToken);
            }

            _bucketExists = true;
        }
        finally
        {
            _bucketCheck.Release();
        }
    }
}
