using Menlo.Api.Tests.Fixtures;
using Microsoft.Playwright;

namespace Menlo.Api.Tests.E2E;

/// <summary>
/// The design system's judgement banners in a real browser, on the gallery: the text is readable wherever it reaches on
/// the gradient.
/// </summary>
[ClassDataSource<PostgresApiFixture, BrowserFixture>(Shared = [SharedType.PerTestSession, SharedType.PerTestSession])]
[Category("E2E")]
public sealed class JudgementBrowserTests(PostgresApiFixture fixture, BrowserFixture browser) : TestFixture
{
    private const string LongestJudgement = "Well worse than plan";

    // Hides the text of a banner, and returns its colour and where its lines are
    private const string HideText =
        """
        heading => {
          const colour = getComputedStyle(heading).color;
          const range = document.createRange();
          range.selectNodeContents(heading);
          const banner = heading.closest('.mnl-page-header__banner');
          const origin = banner.getBoundingClientRect();
          const lines = [...range.getClientRects()].map(r => [r.left - origin.left, r.top - origin.top, r.width, r.height]);
          banner.querySelectorAll('*').forEach(element => element.style.visibility = 'hidden');
          return { colour, lines };
        }
        """;

    // The lowest contrast between a colour and the pixels of a picture that lie under the lines
    private const string LowestContrast =
        """
        async ({ png, colour, lines }) => {
          const bytes = Uint8Array.from(atob(png), c => c.charCodeAt(0));
          const bitmap = await createImageBitmap(new Blob([bytes], { type: 'image/png' }));
          const context = new OffscreenCanvas(bitmap.width, bitmap.height).getContext('2d');
          context.drawImage(bitmap, 0, 0);
          const linear = c => (c /= 255) <= 0.04045 ? c / 12.92 : ((c + 0.055) / 1.055) ** 2.4;
          const luminance = ([r, g, b]) => 0.2126 * linear(r) + 0.7152 * linear(g) + 0.0722 * linear(b);
          const text = luminance(colour.match(/\d+/g).map(Number));
          let lowest = 21;
          for (const [x, y, width, height] of lines) {
            const { data } = context.getImageData(x, y, width, height);
            for (let i = 0; i < data.length; i += 4) {
              const under = luminance([data[i], data[i + 1], data[i + 2]]);
              lowest = Math.min(lowest, (Math.max(text, under) + 0.05) / (Math.min(text, under) + 0.05));
            }
          }
          return lowest;
        }
        """;

    [Test]
    [Arguments(ColorScheme.Light)]
    [Arguments(ColorScheme.Dark)]
    public async Task OnAPhoneTheLongestJudgementIsReadableOnEveryBanner(ColorScheme scheme)
    {
        PostgresTestWebApplicationFactory factory =
            fixture.CreateFactory(new Dictionary<string, string?> { ["Features:DesignGallery"] = "true" });
        await using AppSession app = await browser.StartAsync(factory, new ViewportSize { Width = 390, Height = 844 }, scheme);
        IPage page = app.Page;
        await page.GotoAsync("/design");
        ILocator banners = page.GetByTestId("judgement");
        int count = await banners.CountAsync();
        count.ShouldBe(4);

        for (int i = 0; i < count; i++)
        {
            ILocator heading = banners.Nth(i).GetByTestId("judgement-text");
            await heading.EvaluateAsync("(heading, text) => heading.textContent = text", LongestJudgement);
            HiddenText hidden = await heading.EvaluateAsync<HiddenText>(HideText);
            await banners.Nth(i).Locator(".mnl-page-header__overlap").EvaluateAsync("cards => cards.style.visibility = 'hidden'");
            byte[] png = await banners.Nth(i).Locator(".mnl-page-header__banner").ScreenshotAsync();

            double lowest = await page.EvaluateAsync<double>(
                LowestContrast,
                new { png = Convert.ToBase64String(png), colour = hidden.Colour, lines = hidden.Lines });

            hidden.Lines.ShouldNotBeEmpty();
            lowest.ShouldBeGreaterThanOrEqualTo(4.5, $"banner {i + 1} in {scheme}");
        }
    }

    private sealed class HiddenText
    {
        public string Colour { get; set; } = string.Empty;

        public double[][] Lines { get; set; } = [];
    }
}
