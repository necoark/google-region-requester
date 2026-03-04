using Microsoft.Playwright;

namespace GoogleIpRegionService;

public class Worker(ILogger<Worker> logger, IConfiguration configuration) : BackgroundService
{
    private const int IntervalHours = 5;
    private const string DestinationUrl = "https://support.google.com/websearch/workflow/9308722?hl=ru";
    private const string CookieDomain = ".google.com";
    private const string StorageStatePath = "/app/data/state.json";
    private const string UserAgent = "Mozilla/5.0 (X11; Linux x86_64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36";

    private IPlaywright? _playwright;
    private IBrowser? _browser;
    private IBrowserContext? _context;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _playwright = await Playwright.CreateAsync();
        _browser = await _playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions
        {
            Headless = true
        });
        _context = File.Exists(StorageStatePath)
            ? await _browser.NewContextAsync(new() { StorageStatePath = StorageStatePath, UserAgent = UserAgent })
            : await CreateContextFromCookiesAsync(_browser);

        while (!stoppingToken.IsCancellationRequested)
        {
            logger.LogInformation("Worker running at: {Time}", DateTimeOffset.Now);

            try
            {
                await SubmitRequestAsync();
                logger.LogInformation("Confirmation received: message sent successfully");
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Failed to submit request");
            }

            await Task.Delay(TimeSpan.FromHours(IntervalHours), stoppingToken);
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        if (_context != null)
        {
            await _context.StorageStateAsync(new() { Path = StorageStatePath });
            await _context.DisposeAsync();
        }
        if (_browser != null) await _browser.DisposeAsync();
        _playwright?.Dispose();
        await base.StopAsync(cancellationToken);
    }

    private async Task SubmitRequestAsync()
    {
        var ipAddress = configuration["ipAddress"]
                        ?? throw new InvalidOperationException("ipAddress is not configured in appsettings.json");

        var page = await _context!.NewPageAsync();

        try
        {
            await page.GotoAsync(DestinationUrl);
            var restartButton = page.Locator("text=Начать с начала");
            if (await restartButton.IsVisibleAsync())
            {
                await restartButton.ClickAsync();
            }
            await Task.Delay(4000);

            await page.Locator(".widget__select.sc-select").First.ClickAsync();
            //почему-то выбирается руанда по локатору, пришлось js использовать
            await page.EvaluateAsync(@"() => {
                const items = document.querySelectorAll('ol[role=""listbox""] > li[role=""option""]');
                for (const item of items) {
                    if (item.textContent.trim() === 'Россия') {
                        item.click();
                        break;
                    }
                }
            }");
            await page.FillAsync("input.widget__text-input", ipAddress);
            await Task.Delay(2000);

            await page.Locator("sc-shared-material-button button", new() { HasTextString = "Продолжить" }).ClickAsync();

            var confirmation = page.Locator("text=Сообщение отправлено");
            await confirmation.WaitForAsync(new() { Timeout = 15000 });
        }
        catch (Exception ex)
        {
            string timestamp = DateTime.UtcNow.ToString("yyyyMMdd_HHmmss");
            string filePath = $"/app/data/error_screen_{timestamp}.png";

            await page.ScreenshotAsync(new()
            {
                Path = filePath,
                FullPage = true
            });

            throw;
        }
        finally
        {
            await page.CloseAsync();
            await _context!.StorageStateAsync(new() { Path = StorageStatePath });
            logger.LogInformation("State saved to {Path}", StorageStatePath);
        }
    }

    private async Task<IBrowserContext> CreateContextFromCookiesAsync(IBrowser browser)
    {
        var cookieString = configuration["GoogleCookies"]
                           ?? throw new InvalidOperationException(
                               "GoogleCookies is required for first run (state.json not found)");

        logger.LogInformation("First run: loading cookies from appsettings.json");

        var cookies = ParseCookies(cookieString);
        var context = await browser.NewContextAsync(new() { UserAgent = UserAgent });
        await context.AddCookiesAsync(cookies);
        return context;
    }

    private static IEnumerable<Cookie> ParseCookies(string cookieString)
    {
        return cookieString
            .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(pair =>
            {
                var separatorIndex = pair.IndexOf('=');
                if (separatorIndex < 1)
                    throw new FormatException($"Invalid cookie format: '{pair}'");

                var name = pair[..separatorIndex].Trim();
                return new Cookie
                {
                    Name = name,
                    Value = pair[(separatorIndex + 1)..],
                    Domain = CookieDomain,
                    Path = "/",
                    Secure = name.StartsWith("__Secure-") || name.StartsWith("__Host-")
                };
            });
    }
}
