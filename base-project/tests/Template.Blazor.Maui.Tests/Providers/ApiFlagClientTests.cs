using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Template.Blazor.Maui.Pages.Providers;
using Template.Blazor.Maui.Tests.Infrastructure;

namespace Template.Blazor.Maui.Tests.Providers;

[Trait(TestCategories.Category, TestCategories.Unit)]
public sealed class ApiFlagClientTests
{
    private readonly IApi _api = Substitute.For<IApi>();

    private ApiFlagClient Client() => new(_api, NullLogger<ApiFlagClient>.Instance);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task IsEnabledAsync_AnswersWhatTheServerEvaluated(bool on)
    {
        _api.GetFlags(Arg.Any<CancellationToken>()).Returns(new Dictionary<string, bool> { ["a.flag"] = on });

        (await Client().IsEnabledAsync("a.flag")).ShouldBe(on);
    }

    [Fact]
    public async Task IsEnabledAsync_IsOff_ForAKeyTheServerDoesNotKnow()
    {
        _api.GetFlags(Arg.Any<CancellationToken>()).Returns(new Dictionary<string, bool> { ["a.flag"] = true });

        (await Client().IsEnabledAsync("another.flag")).ShouldBeFalse();
    }

    [Fact]
    public async Task IsEnabledAsync_IsOff_WhenTheApiCannotBeReached()
    {
        _api.GetFlags(Arg.Any<CancellationToken>()).ThrowsAsync(new HttpRequestException("down"));

        (await Client().IsEnabledAsync("a.flag")).ShouldBeFalse();
    }

    [Fact]
    public async Task IsEnabledAsync_LetsACancellationThrough()
    {
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();
        _api.GetFlags(Arg.Any<CancellationToken>()).ThrowsAsync(new TaskCanceledException());

        await Should.ThrowAsync<OperationCanceledException>(() => Client().IsEnabledAsync("a.flag", cancelled.Token));
    }
}
