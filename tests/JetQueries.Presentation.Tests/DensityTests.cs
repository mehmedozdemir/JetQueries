using JetQueries.Presentation.ViewModels;

namespace JetQueries.Presentation.Tests;

/// <summary>The interface density on five levels; compact when never chosen (the SSMS-like default).</summary>
public sealed class DensityTests
{
    [Theory]
    [InlineData(null, false, -1)]
    [InlineData(null, true, -1)]
    [InlineData(2, true, 2)]
    [InlineData(0, false, 0)]
    [InlineData(-5, false, -2)]
    [InlineData(9, false, 2)]
    public void The_level_in_effect_is_the_chosen_one_else_compact(int? level, bool compact, int expected) =>
        Assert.Equal(expected, new AppearanceSettings { DensityLevel = level, CompactMode = compact }.EffectiveDensity);
}
