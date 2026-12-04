using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Template.Blazor.Maui.Pages.Abstractions;
using Template.Blazor.Maui.Pages.Providers;
using Template.Blazor.Maui.Pages.ViewModels;
using Template.Blazor.Maui.Tests.Infrastructure;

namespace Template.Blazor.Maui.Tests.Pages;

/// <summary>The sample feature flag on the widget list (docs/FLAGS.md): its toggle shows only while it is on.</summary>
[Trait(TestCategories.Category, TestCategories.Unit)]
public sealed class WidgetsPageTests : FluentUiTestContext
{
    private readonly IApi _api = Substitute.For<IApi>();
    private readonly IFlagClient _flags = Substitute.For<IFlagClient>();

    public WidgetsPageTests()
    {
        _api.GetWidgets(Arg.Any<bool?>(), Arg.Any<CancellationToken>()).Returns(Array.Empty<Widget>());
        Services.AddSingleton(_api);
        Services.AddSingleton(_flags);
        Services.AddSingleton<ILogger<WidgetsViewModel>>(NullLogger<WidgetsViewModel>.Instance);
        Services.AddTransient<WidgetsViewModel>();
    }

    [Fact]
    public void Render_WithTheSampleFlagOff_HasNoLowStockToggle()
    {
        _flags.IsEnabledAsync("widgets.low-stock-filter", Arg.Any<CancellationToken>()).Returns(false);

        var component = Render<Blazor.Maui.Pages.Pages.Widgets>();

        component.FindAll("[data-testid=low-stock-only]").ShouldBeEmpty();
    }

    [Fact]
    public void Render_WithTheSampleFlagOn_HasTheLowStockToggle_Unpressed()
    {
        _flags.IsEnabledAsync("widgets.low-stock-filter", Arg.Any<CancellationToken>()).Returns(true);

        var component = Render<Blazor.Maui.Pages.Pages.Widgets>();

        component.WaitForAssertion(() =>
            component.Find("[data-testid=low-stock-only] fluent-button").GetAttribute("aria-pressed").ShouldBe("false"));
    }
}
