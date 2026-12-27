<#
.SYNOPSIS
    Bootstraps a newly deployed OnlineStoreApi White-Label store via its Admin REST API.
.DESCRIPTION
    Logs in as Admin, applies store branding/mode/free-shipping settings, optionally runs a
    built-in niche catalog preset (clothing | tools), and seeds standard legal/info static pages.
.EXAMPLE
    powershell.exe -NoProfile -ExecutionPolicy Bypass -File scripts/bootstrap-store.ps1 `
        -BaseUrl "http://127.0.0.1:5000" `
        -AdminPhone "09120000001" `
        -AdminPassword "YourAdminPassword!" `
        -StoreName "ابزارآلات صنعتی پارس" `
        -StoreMode "SingleVendor" `
        -PrimaryColor "#EA580C" `
        -FreeShippingThresholdRial 5000000 `
        -Preset "tools" `
        -SeedDefaultPages
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$BaseUrl,

    [Parameter(Mandatory = $true)]
    [string]$AdminPhone,

    [Parameter(Mandatory = $true)]
    [string]$AdminPassword,

    [string]$StoreName = "فروشگاه آنلاین",

    [ValidateSet("SingleVendor", "Marketplace")]
    [string]$StoreMode = "SingleVendor",

    [string]$Tagline = "",
    [string]$PrimaryColor = "#2563EB",
    [string]$SecondaryColor = "#0F172A",
    [string]$SupportPhone = "",
    [string]$SupportEmail = "",
    [string]$CurrencyLabel = "تومان",
    [Nullable[decimal]]$FreeShippingThresholdRial = $null,

    [ValidateSet("none", "clothing", "tools")]
    [string]$Preset = "none",

    [switch]$SeedDefaultPages
)

$ErrorActionPreference = "Stop"
$api = $BaseUrl.TrimEnd("/")

Write-Host "[1/4] Authenticating admin against $api ..." -ForegroundColor Cyan
$loginBody = @{
    phoneNumber = $AdminPhone
    password    = $AdminPassword
    deviceId    = "bootstrap-store-cli"
} | ConvertTo-Json -Depth 4

$login = Invoke-RestMethod -Method Post -Uri "$api/api/v1/auth/login" -ContentType "application/json" -Body $loginBody
$token = $login.accessToken
if ([string]::IsNullOrWhiteSpace($token)) {
    throw "Admin login succeeded without returning an accessToken."
}

$headers = @{
    Authorization = "Bearer $token"
}

Write-Host "[2/4] Updating StoreSettings (Mode=$StoreMode, Name=$StoreName) ..." -ForegroundColor Cyan
$settingsPayload = @{
    storeMode                 = $StoreMode
    storeName                 = $StoreName
    tagline                   = if ([string]::IsNullOrWhiteSpace($Tagline)) { $null } else { $Tagline }
    primaryColor              = $PrimaryColor
    secondaryColor            = $SecondaryColor
    supportPhone              = if ([string]::IsNullOrWhiteSpace($SupportPhone)) { $null } else { $SupportPhone }
    supportEmail              = if ([string]::IsNullOrWhiteSpace($SupportEmail)) { $null } else { $SupportEmail }
    freeShippingThresholdRial = $FreeShippingThresholdRial
    currencyLabel             = $CurrencyLabel
} | ConvertTo-Json -Depth 4

$settings = Invoke-RestMethod -Method Put -Uri "$api/api/v1/admin/store/settings" -Headers $headers -ContentType "application/json; charset=utf-8" -Body ([System.Text.Encoding]::UTF8.GetBytes($settingsPayload))
Write-Host "      StoreSettings applied: Mode=$($settings.storeMode), Name=$($settings.storeName)" -ForegroundColor Green

if ($Preset -ne "none") {
    Write-Host "[3/4] Applying niche catalog preset '$Preset' (idempotent) ..." -ForegroundColor Cyan
    $presetResult = Invoke-RestMethod -Method Post -Uri "$api/api/v1/admin/catalog/apply-preset/$Preset" -Headers $headers
    Write-Host "      Preset '$Preset': +$($presetResult.categoriesCreated) categories, +$($presetResult.attributesCreated) attributes, +$($presetResult.optionsCreated) options, +$($presetResult.categoryMappingsCreated) mappings." -ForegroundColor Green
} else {
    Write-Host "[3/4] Skipping catalog preset (Preset=none)." -ForegroundColor DarkGray
}

if ($SeedDefaultPages) {
    Write-Host "[4/4] Seeding default static pages (about, return-policy, terms) ..." -ForegroundColor Cyan
    $pages = @(
        @{ slug = "about";         title = "درباره ما";          contentHtml = "<p>به $StoreName خوش آمدید.</p>" },
        @{ slug = "return-policy"; title = "رویه بازگشت کالا";   contentHtml = "<p>امکان ثبت درخواست مرجوعی تا ۷ روز پس از تحویل کالا وجود دارد.</p>" },
        @{ slug = "terms";         title = "قوانین و مقررات";    contentHtml = "<p>ثبت سفارش به منزلهٔ پذیرش قوانین و مقررات فروشگاه است.</p>" }
    )

    foreach ($p in $pages) {
        $payload = @{
            slug        = $p.slug
            title       = $p.title
            contentHtml = $p.contentHtml
            isPublished = $true
        } | ConvertTo-Json -Depth 4

        try {
            Invoke-RestMethod -Method Post -Uri "$api/api/v1/admin/storefront/pages" -Headers $headers -ContentType "application/json; charset=utf-8" -Body ([System.Text.Encoding]::UTF8.GetBytes($payload)) | Out-Null
            Write-Host "      Created page: /$($p.slug)" -ForegroundColor Green
        } catch {
            Write-Host "      Skipped page '/$($p.slug)' (already exists or error: $($_.Exception.Message))" -ForegroundColor Yellow
        }
    }
} else {
    Write-Host "[4/4] Skipping default static pages (pass -SeedDefaultPages to enable)." -ForegroundColor DarkGray
}

Write-Host "`nStore bootstrap complete! Public config available at $api/api/v1/store/settings" -ForegroundColor Green