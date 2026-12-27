namespace BusinessLogic.DTOs.Media;

/// <summary>Phase 17 (Batch 108): نتیجهٔ آپلود مدیای عمومی ادمین (لوگو، بنر، دسته‌بندی، برند، کالکشن).</summary>
public sealed class UploadedMediaDto
{
    public string Url { get; set; } = string.Empty;
    public string FileName { get; set; } = string.Empty;
    public long SizeBytes { get; set; }
}