using System.Text;
using NextUnit.Internal;
using NextUnit.Shared;

namespace NextUnit.Generator.Tests;

public sealed class GeneratedTestPlanTests
{
    [Theory]
    [InlineData("Z\tvalue", "'Z'")]
    [InlineData("CX\tCalc", "'CX'")]
    [InlineData("", "''")]
    [InlineData("C\tCalc\nT\t\tAdd\tUnknown", "'Unknown'")]
    [InlineData("C\tCalc\nT\t\tAdd\tASettingFromALaterReleaseOfNextUnit", "'ASettingFromALaterReleaseOfNextUnit'")]
    public void ReadCases_WithContentFromAnotherRelease_NamesItAndTheRemedy(string records, string item)
    {
        var plan = Encoding.UTF8.GetBytes($"{TestPlanText.Version}\n{records}\n");

        var error = Assert.Throws<InvalidOperationException>(
            () => GeneratedTestPlan.ReadCases(plan, 1, static _ => new Calls(), methods: null));

        Assert.Contains(item, error.Message);
        Assert.Contains("from the same release", error.Message);
    }

    [Theory]
    [InlineData("Z\t0\t1\t\t0", "'Z'")]
    [InlineData("MX\t0\t1\t\t0", "'MX'")]
    public void ReadMethods_WithContentFromAnotherRelease_NamesItAndTheRemedy(string record, string item)
    {
        var plan = Encoding.UTF8.GetBytes($"{TestPlanText.Version}\nS\tSystem.Void\n{record}\n");

        var error = Assert.Throws<InvalidOperationException>(() => GeneratedTestPlan.ReadMethods(plan, 1));

        Assert.Contains(item, error.Message);
        Assert.Contains("from the same release", error.Message);
    }

    [Theory]
    [InlineData("T\t\tAdd", "'T'")]
    [InlineData("D\t0\t\tAdd\tUnknown", "'Unknown'")]
    [InlineData("D\t0\t\tAdd\nF\t0\tUnknown=1", "'Unknown'")]
    public void ReadSources_WithContentFromAnotherRelease_NamesItAndTheRemedy(string records, string item)
    {
        var plan = Encoding.UTF8.GetBytes($"{TestPlanText.Version}\nC\tCalc\n{records}\n");

        var error = Assert.Throws<InvalidOperationException>(
            () => GeneratedTestPlan.ReadSources(plan, static _ => new Calls(), [[]], methods: null));

        Assert.Contains(item, error.Message);
        Assert.Contains("from the same release", error.Message);
    }

    private sealed class Calls() : GeneratedTestClass(typeof(object));
}
