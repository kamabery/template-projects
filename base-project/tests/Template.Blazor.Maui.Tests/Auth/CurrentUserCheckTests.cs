using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Template.Blazor.Maui.Pages.Auth;
using Template.Blazor.Maui.Pages.Mvvm;
using Template.Blazor.Maui.Tests.Infrastructure;

namespace Template.Blazor.Maui.Tests.Auth;

/// <summary>
/// Once somebody is signed in, the app asks the API who that is, through the API client's own
/// pipeline (where the web host puts its bearer-token handler). The deploy's sign-in check waits for
/// that request to answer 200.
/// </summary>
[Trait(TestCategories.Category, TestCategories.Unit)]
public sealed class CurrentUserCheckTests
{
    private sealed class RecordingHandler(HttpStatusCode status = HttpStatusCode.OK, Exception? fail = null) : HttpMessageHandler
    {
        public List<Uri> Requests { get; } = [];

        public List<string?> Headers { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request.RequestUri!);
            Headers.Add(request.Headers.TryGetValues("X-Pipeline", out var values) ? values.Single() : null);
            if (fail is not null) throw fail;

            return Task.FromResult(new HttpResponseMessage(status)
            {
                Content = new StringContent("""{"name":"QA"}""", System.Text.Encoding.UTF8, "application/json"),
                RequestMessage = request,
            });
        }
    }

    // Stands in for the web host's bearer-token handler: proves the request went through configureApi.
    private sealed class MarkingHandler : DelegatingHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            request.Headers.Add("X-Pipeline", "api");
            return base.SendAsync(request, cancellationToken);
        }
    }

    private static ServiceProvider ProviderOver(HttpMessageHandler transport, string baseAddress = "http://localhost:5058")
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddTransient<MarkingHandler>();
        services.AddSharedProviders(new Uri(baseAddress), api => api
            .ConfigurePrimaryHttpMessageHandler(() => transport)
            .AddHttpMessageHandler<MarkingHandler>());
        return services.BuildServiceProvider();
    }

    [Fact]
    public async Task SignedIn_AsksApiMe_ThroughTheApiClientsPipeline()
    {
        var transport = new RecordingHandler();
        await using var services = ProviderOver(transport);

        await services.GetRequiredService<CurrentUserCheck>().SignInStateChangedAsync(true);

        transport.Requests.ShouldHaveSingleItem().ShouldBe(new Uri("http://localhost:5058/api/me"));
        transport.Headers.ShouldHaveSingleItem().ShouldBe("api");
    }

    [Theory]
    [InlineData("https://api.example.test/", "https://api.example.test/api/me")]
    [InlineData("https://app.example.test/root", "https://app.example.test/root/api/me")]
    public async Task SignedIn_AsksApiMe_UnderTheApiBaseAddress(string baseAddress, string expected)
    {
        var transport = new RecordingHandler();
        await using var services = ProviderOver(transport, baseAddress);

        await services.GetRequiredService<CurrentUserCheck>().SignInStateChangedAsync(true);

        transport.Requests.ShouldHaveSingleItem().ShouldBe(new Uri(expected));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(null)]
    public async Task SignedOutOrNotKnown_AsksNothing(bool? signedIn)
    {
        var transport = new RecordingHandler();
        await using var services = ProviderOver(transport);

        await services.GetRequiredService<CurrentUserCheck>().SignInStateChangedAsync(signedIn);

        transport.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task AsksOncePerSignIn_AndAgainAfterSigningOutAndIn()
    {
        var transport = new RecordingHandler();
        await using var services = ProviderOver(transport);
        var check = services.GetRequiredService<CurrentUserCheck>();

        await check.SignInStateChangedAsync(null);
        await check.SignInStateChangedAsync(true);
        await check.SignInStateChangedAsync(true);
        transport.Requests.Count.ShouldBe(1);

        await check.SignInStateChangedAsync(false);
        await check.SignInStateChangedAsync(true);
        transport.Requests.Count.ShouldBe(2);
    }

    [Fact]
    public async Task AFailedAnswer_ThrowsNothing()
    {
        var transport = new RecordingHandler(HttpStatusCode.Unauthorized);
        await using var services = ProviderOver(transport);

        await Should.NotThrowAsync(() => services.GetRequiredService<CurrentUserCheck>().SignInStateChangedAsync(true));
    }

    [Fact]
    public async Task AnUnreachableApi_ThrowsNothing()
    {
        var transport = new RecordingHandler(fail: new HttpRequestException("down"));
        await using var services = ProviderOver(transport);

        await Should.NotThrowAsync(() => services.GetRequiredService<CurrentUserCheck>().SignInStateChangedAsync(true));
    }
}
