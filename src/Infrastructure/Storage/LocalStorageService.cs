using Application.Exceptions;
using Application.Interfaces;
using Application.Options;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Infrastructure.Storage
{
    /// <summary>
    /// Phase 5 — ذخیره‌سازی روی دیسک محلی.
    ///
    /// نام فایل ورودی استفاده نمی‌شود (خطر path traversal)؛ فقط پسوند آن پس از
    /// اعتبارسنجی در برابر فهرست مجاز نگه داشته می‌شود و نام نهایی تصادفی است.
    /// </summary>
    public sealed class LocalStorageService : IStorageService
    {
        private readonly ILogger<LocalStorageService> _logger;
        private readonly StorageSettings _settings;
        private readonly string _rootPath;
        private readonly string _privateRootPath;

        public LocalStorageService(IOptions<StorageSettings> settings, ILogger<LocalStorageService> logger)
        {
            _settings = settings.Value;
            _logger = logger;

            _rootPath = Path.IsPathRooted(_settings.RootPath)
                ? _settings.RootPath
                : Path.Combine(Directory.GetCurrentDirectory(), _settings.RootPath);

            _privateRootPath = Path.IsPathRooted(_settings.PrivateRootPath)
                ? _settings.PrivateRootPath
                : Path.Combine(Directory.GetCurrentDirectory(), _settings.PrivateRootPath);

            Directory.CreateDirectory(_rootPath);
            Directory.CreateDirectory(_privateRootPath);
        }

        public async Task<string> SaveAsync(
            Stream content,
            string fileName,
            string contentType,
            CancellationToken cancellationToken = default)
        {
            var safeName = await SaveValidatedImageAsync(content, fileName, _rootPath, cancellationToken);
            _logger.LogInformation("File stored as {FileName} ({ContentType})", safeName, contentType);
            return $"{_settings.PublicBaseUrl.TrimEnd('/')}/{safeName}";
        }

        public async Task<string> SavePrivateAsync(
            Stream content,
            string fileName,
            string contentType,
            CancellationToken cancellationToken = default)
        {
            var safeName = await SaveValidatedImageAsync(content, fileName, _privateRootPath, cancellationToken);
            _logger.LogInformation("Private file stored as {FileName} ({ContentType})", safeName, contentType);
            return safeName;
        }

        public Task<(Stream Stream, string ContentType, string FileName)?> OpenPrivateReadAsync(
            string storedKey,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(storedKey))
                return Task.FromResult<(Stream Stream, string ContentType, string FileName)?>(null);

            var fileName = Path.GetFileName(storedKey);
            if (string.IsNullOrWhiteSpace(fileName))
                return Task.FromResult<(Stream Stream, string ContentType, string FileName)?>(null);

            var targetPath = Path.Combine(_privateRootPath, fileName);
            if (!File.Exists(targetPath))
                return Task.FromResult<(Stream Stream, string ContentType, string FileName)?>(null);

            var extension = Path.GetExtension(fileName).ToLowerInvariant();
            var contentType = extension switch
            {
                ".jpg" or ".jpeg" => "image/jpeg",
                ".png" => "image/png",
                ".webp" => "image/webp",
                _ => "application/octet-stream"
            };

            Stream stream = File.OpenRead(targetPath);
            return Task.FromResult<(Stream Stream, string ContentType, string FileName)?>((stream, contentType, fileName));
        }

        public Task DeletePrivateAsync(string storedKey, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(storedKey))
                return Task.CompletedTask;

            var fileName = Path.GetFileName(storedKey);
            if (string.IsNullOrWhiteSpace(fileName))
                return Task.CompletedTask;

            var targetPath = Path.Combine(_privateRootPath, fileName);
            if (File.Exists(targetPath))
            {
                File.Delete(targetPath);
                _logger.LogInformation("Private file {FileName} deleted", fileName);
            }

            return Task.CompletedTask;
        }

        private async Task<string> SaveValidatedImageAsync(
            Stream content,
            string fileName,
            string directory,
            CancellationToken cancellationToken)
        {
            if (content is null || !content.CanRead)
                throw new BusinessException("فایل ارسالی خوانا نیست.", "INVALID_FILE");

            var extension = Path.GetExtension(fileName ?? string.Empty).ToLowerInvariant();

            if (!_settings.AllowedExtensions.Contains(extension))
                throw new BusinessException(
                    $"فرمت فایل مجاز نیست. مجاز: {string.Join(", ", _settings.AllowedExtensions)}",
                    "INVALID_FILE_TYPE");

            if (content.CanSeek && content.Length > _settings.MaxFileSizeBytes)
                throw new BusinessException(
                    $"حجم فایل حداکثر {_settings.MaxFileSizeBytes / 1024 / 1024} مگابایت است.",
                    "FILE_TOO_LARGE");

            // M7.12 / Batch 112: خوانش تضمینی ۱۲ بایت امضای فایل و کنترل سقف حجم حتی برای جریان‌های غیرقابل‌جست‌وجو.
            var header = new byte[12];
            var bytesRead = await content.ReadAtLeastAsync(header.AsMemory(0, header.Length), header.Length, throwOnEndOfStream: false, cancellationToken);
            if (!ValidateImageSignature(header, bytesRead, extension))
                throw new BusinessException("محتوای فایل با پسوند تصویر هم‌خوانی ندارد.", "INVALID_FILE_CONTENT");

            var safeName = $"{Guid.NewGuid():N}{extension}";
            var targetPath = Path.Combine(directory, safeName);

            if (content.CanSeek)
            {
                content.Seek(0, SeekOrigin.Begin);
                await using var fileStream = File.Create(targetPath);
                await content.CopyToAsync(fileStream, cancellationToken);
                return safeName;
            }

            using var memoryStream = new MemoryStream();
            await memoryStream.WriteAsync(header.AsMemory(0, bytesRead), cancellationToken);
            long totalBytes = bytesRead;
            var chunk = new byte[8192];
            int read;
            while ((read = await content.ReadAsync(chunk, cancellationToken)) > 0)
            {
                totalBytes += read;
                if (totalBytes > _settings.MaxFileSizeBytes)
                    throw new BusinessException(
                        $"حجم فایل حداکثر {_settings.MaxFileSizeBytes / 1024 / 1024} مگابایت است.",
                        "FILE_TOO_LARGE");

                await memoryStream.WriteAsync(chunk.AsMemory(0, read), cancellationToken);
            }

            memoryStream.Seek(0, SeekOrigin.Begin);
            await using (var fileStream = File.Create(targetPath))
            {
                await memoryStream.CopyToAsync(fileStream, cancellationToken);
            }

            return safeName;
        }

        private static bool ValidateImageSignature(byte[] header, int bytesRead, string extension)
        {
            return extension switch
            {
                ".jpg" or ".jpeg" => bytesRead >= 3 && header[0] == 0xFF && header[1] == 0xD8 && header[2] == 0xFF,
                ".png" => bytesRead >= 4 && header[0] == 0x89 && header[1] == 0x50 && header[2] == 0x4E && header[3] == 0x47,
                ".webp" => bytesRead >= 12 && header[0] == 0x52 && header[1] == 0x49 && header[2] == 0x46 && header[3] == 0x46
                        && header[8] == 0x57 && header[9] == 0x45 && header[10] == 0x42 && header[11] == 0x50,
                _ => false
            };
        }

        public Task DeleteAsync(string url, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(url))
                return Task.CompletedTask;

            // فقط بخش نام فایل اهمیت دارد؛ هر چیز دیگری دور ریخته می‌شود.
            var fileName = Path.GetFileName(url);
            if (string.IsNullOrWhiteSpace(fileName))
                return Task.CompletedTask;

            var targetPath = Path.Combine(_rootPath, fileName);

            if (File.Exists(targetPath))
            {
                File.Delete(targetPath);
                _logger.LogInformation("File {FileName} deleted", fileName);
            }

            return Task.CompletedTask;
        }
    }
}