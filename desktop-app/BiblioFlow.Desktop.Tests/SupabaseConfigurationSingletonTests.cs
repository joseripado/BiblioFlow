using BiblioFlow.Desktop.Services;
using Xunit;

namespace BiblioFlow.Desktop.Tests;

public sealed class SupabaseConfigurationSingletonTests
{
    [Fact]
    public void Current_AlwaysReturnsTheSameInstance()
    {
        // Current is read once per process; no other test uses it, so these values win.
        Environment.SetEnvironmentVariable(
            SupabaseConfiguration.UrlEnvironmentVariable,
            "https://example.supabase.co");
        Environment.SetEnvironmentVariable(
            SupabaseConfiguration.PublicKeyEnvironmentVariable,
            "sb_publishable_test");

        var first = SupabaseConfiguration.Current;
        var second = SupabaseConfiguration.Current;

        Assert.Same(first, second);
        Assert.Equal("sb_publishable_test", first.PublicKey);
    }

    [Fact]
    public void FromEnvironment_KeepsTheSameMessageWhenConfigurationIsMissing()
    {
        // The singleton is built with FromEnvironment, so this is the message App.xaml.cs
        // shows when the variables are missing.
        var url = Environment.GetEnvironmentVariable(SupabaseConfiguration.UrlEnvironmentVariable);
        var key = Environment.GetEnvironmentVariable(SupabaseConfiguration.PublicKeyEnvironmentVariable);
        try
        {
            Environment.SetEnvironmentVariable(SupabaseConfiguration.UrlEnvironmentVariable, null);
            var exception = Assert.Throws<SupabaseConfigurationException>(SupabaseConfiguration.FromEnvironment);
            Assert.Equal(
                "Configure BIBLIOFLOW_SUPABASE_URL and BIBLIOFLOW_SUPABASE_PUBLIC_KEY before starting BiblioFlow Desktop.",
                exception.Message);
        }
        finally
        {
            Environment.SetEnvironmentVariable(SupabaseConfiguration.UrlEnvironmentVariable, url);
            Environment.SetEnvironmentVariable(SupabaseConfiguration.PublicKeyEnvironmentVariable, key);
        }
    }
}
