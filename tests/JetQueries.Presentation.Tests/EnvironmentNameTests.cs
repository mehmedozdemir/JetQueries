using System.Globalization;
using JetQueries.Core.Connections;

namespace JetQueries.Presentation.Tests;

/// <summary>The environment's name is upper-cased in the language of the interface, not of the system's region.</summary>
public sealed class EnvironmentNameTests
{
    [Fact]
    public async Task A_turkish_interface_on_an_english_system_says_URETIM_with_a_dotted_I()
    {
        var (culture, uiCulture) = (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture);
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("tr");
            await using var env = new TestEnvironment();
            await env.OpenAsync(TestEnvironment.Definition("Kartlar — canlı", environment: ConnectionEnvironment.Production));
            var query = env.Query();

            Assert.Equal("ÜRETİM", query.EnvironmentName);
            Assert.Equal("ÜRETİM · Kartlar — canlı", query.EnvironmentFrameTip);
        }
        finally
        {
            (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture) = (culture, uiCulture);
        }
    }
}
