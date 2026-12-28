using MonitorFlow.Core.Models;
using MonitorFlow.Core.Services;
using Xunit;

namespace MonitorFlow.Core.Tests;

// The language is global: these tests must not run next to the ones that check Spanish texts.
[CollectionDefinition("Language", DisableParallelization = true)]
public sealed class LanguageCollection;

[Collection("Language")]
public sealed class LanguageTests : IDisposable
{
    public void Dispose() => Lang.English = false;

    [Theory]
    [InlineData(AppLanguage.System, "es", false)]
    [InlineData(AppLanguage.System, "en", true)]
    [InlineData(AppLanguage.System, "de", true)]
    [InlineData(AppLanguage.Spanish, "en", false)]
    [InlineData(AppLanguage.English, "es", true)]
    public void Language_follows_windows_unless_chosen(AppLanguage setting, string windows, bool english) =>
        Assert.Equal(english, Lang.UsesEnglish(setting, windows));

    [Fact]
    public void New_installations_follow_windows() => Assert.Equal(AppLanguage.System, new AppConfig().Settings.Language);

    [Fact]
    public void Engine_messages_and_default_names_follow_the_language()
    {
        var profile = new DisplayProfile { Name = "TV" };
        var config = new AppConfig { Profiles = [profile], Rules = [new() { Name = "R", TargetProfileId = profile.Id }] };
        KnownMonitorRecord tv = new() { MonitorId = "tv", FriendlyName = "LG" };

        Assert.Equal("• Reglas de pantalla (destino): R", Assert.Single(ConfigStore.FindProfileReferences(config, profile.Id).Describe()));
        Assert.Equal("Modo LG", LivingRoomWizard.Build([tv], null, tv, false, null, null, null).TvProfile.Name);

        Lang.English = true;

        Assert.Equal("• Display rules (target): R", Assert.Single(ConfigStore.FindProfileReferences(config, profile.Id).Describe()));
        Assert.Equal("LG Mode", LivingRoomWizard.Build([tv], null, tv, false, null, null, null).TvProfile.Name);
        Assert.Equal("New profile", new DisplayProfile().Name);
        Assert.Contains("turned off in Windows", new MonitorInfo { IsAvailable = true }.ResolutionSummary);
    }
}
