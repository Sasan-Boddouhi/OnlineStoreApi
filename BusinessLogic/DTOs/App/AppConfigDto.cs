namespace BusinessLogic.DTOs.App;

/// <summary>Batch 56: پیکربندی عمومی برنامه برای کلاینت (بدون احراز هویت).</summary>
public class AppConfigDto
{
    public string? MinimumWebVersion { get; set; }
    public string? MinimumAndroidVersion { get; set; }
    public string? MinimumIosVersion { get; set; }
    public string? AndroidUpdateUrl { get; set; }
    public string? IosUpdateUrl { get; set; }
}