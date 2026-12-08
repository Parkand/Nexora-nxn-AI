# Nexora CodeFlow

برای آزمون اتصال C# به PostgreSQL روی ویندوز، ابتدا از ریشهٔ پروژه `dotnet restore CodeFlow.slnx --locked-mode` و سپس `powershell -NoProfile -File scripts/windows/TestDatabase.ps1` را اجرا کنید. اسکریپت یک دیتابیس آزمایشی موقت و مستقل می‌سازد. برای نصب PostgreSQL در مسیر متفاوت از گزینهٔ `-PgBin` استفاده کنید.

این نسخه ابزار توسعه برای پیش‌نمایش تغییرات است. ورودی آن یک تصویر از فایل‌ها، فهرست مسیرهای مجاز و پیشنهاد تغییر است. محتوا و هش قبل و بعد را برمی‌گرداند؛ اگر عملیاتی نامعتبر باشد، کل درخواست رد می‌شود. برنامه فایل‌های پروژهٔ هدف را نمی‌خواند یا تغییر نمی‌دهد.

از پوشهٔ اصلی در PowerShell با SDK ثبت‌شده در global.json:

```powershell
dotnet restore CodeFlow.slnx --locked-mode
dotnet build CodeFlow.slnx -c Release --no-restore
dotnet run --project tests/PatchChecks -c Release --no-build
Get-Content -Raw samples/preview.json | dotnet run --project tools/Preview -c Release --no-build
```

The offline developer CLI takes JSON on stdin (1 MiB maximum); snapshot values are base64 bytes. The sample proposes a new file. Matching uses ordinal text against the original bytes decoded as strict UTF-8; existing BOM and untouched line endings survive. Replacements use literal supplied line endings. Empty updates and deletion are rejected by the CLI. Path filtering intentionally accepts only a limited ASCII subset. The caller supplies the allowlist for this developer tool; it is not a production authorization mechanism.

[معیارهای پذیرش](docs/acceptance-matrix.md) · [وضعیت پیاده‌سازی](docs/implementation-status.md)

برای دیدن تغییرات در پنجرهٔ ویندوز:

```powershell
dotnet run --project src/CodeFlow.Runner.Desktop
```

دکمهٔ «باز کردن پیشنهاد تغییر» فایل نمونهٔ `samples/preview.json` را می‌خواند. این پنجره فقط برای بازبینی محلی است؛ فایل پروژه را تغییر نمی‌دهد. فهرست فایل‌ها و هش نسخهٔ پیشنهادی در ابزار خط فرمان نیز در دسترس است:

```powershell
Get-Content -Raw samples/preview.json | dotnet run --project tools/Preview -- --manifest
```
در پنجرهٔ بازبینی می‌توانید «اجرای نمونهٔ دو فایلی» را بزنید. دادهٔ نمونه داخل برنامه است: یک فایل متنی را ویرایش و یک فایل مستندات را پیشنهاد می‌کند. با انتخاب هر مسیر، خط‌های اضافه و حذف‌شده را می‌بینید؛ هیچ‌یک روی دیسک نوشته نمی‌شوند.
