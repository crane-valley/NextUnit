namespace NextUnit.Platform.Tests;

public class TestFilterConfigurationTests
{
    [Test]
    public void TestNameMatchingDoesNotDependOnRunnerCulture()
    {
        var original = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("tr-TR");
            var patterns = TestFilterConfigurationLoader.CompileRegexPatterns(["^invoice$"]);
            var regex = new TestFilterConfiguration { TestNameRegexPatterns = patterns };
            var wildcard = new TestFilterConfiguration { TestNamePatterns = ["inv*"] };
            Assert.True(wildcard.ShouldIncludeTest([], [], "Invoice"));
            Assert.True(regex.ShouldIncludeTest([], [], "Invoice"));
            Assert.True(patterns[0].MatchTimeout > TimeSpan.Zero);
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = original;
        }
    }

    [Test]
    public void MatchTimeoutIdentifiesTheFilterAndFailsSelection()
    {
        const string pattern = "^(a+)+$";
        var regex = new System.Text.RegularExpressions.Regex(
            pattern, System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromMilliseconds(1));
        var config = new TestFilterConfiguration { TestNameRegexPatterns = [regex] };
        var name = new string('a', 48) + "!";
        var failure = Assert.Throws<InvalidOperationException>(() => config.ShouldIncludeTest([], [], name));
        Assert.Contains(pattern, failure.Message);
        Assert.Contains(name, failure.Message);
        Assert.True(failure.InnerException is System.Text.RegularExpressions.RegexMatchTimeoutException);
    }

    [Test]
    public void WildcardsMatchTheWholeNameIncludingLineBreaks()
    {
        var config = new TestFilterConfiguration { TestNamePatterns = ["A?B", "C*D", "Exact", "A.B"] };
        Assert.False(config.ShouldIncludeTest([], [], "Exact\n"));
        Assert.True(config.ShouldIncludeTest([], [], "A\nB"));
        Assert.True(config.ShouldIncludeTest([], [], "C\r\nD"));
        Assert.False(config.ShouldIncludeTest([], [], "ExactMore"));
        Assert.False(config.ShouldIncludeTest([], [], "AxxB"));
    }

    [Test]
    [Arguments("NestedTests", true)]
    [Arguments("nested*", true)]
    [Arguments("TestFilterConfigurationTests.NestedTests", true)]
    [Arguments("NextUnit.Platform.Tests.TestFilterConfigurationTests.NestedTests", true)]
    [Arguments("NextUnit.Platform.*", true)]
    [Arguments("TestFilterConfigurationTests", false)]
    [Arguments("Nested", false)]
    public void ClassPatterns_MatchTheNameOrTheFullName(string pattern, bool expected)
    {
        var config = new TestFilterConfiguration { TestClassPatterns = [pattern] };
        Assert.Equal(expected, config.ShouldIncludeTest([], [], "Test", testClass: typeof(NestedTests)));
    }

    private sealed class NestedTests;

    [Test]
    public void RequiresDynamicExpansion_IncludeFilter_ReturnsTrue()
    {
        var config = new TestFilterConfiguration
        {
            IncludeCategories = ["RowOnly"]
        };

        Assert.True(config.RequiresDynamicExpansion);
    }

    [Test]
    public void RequiresDynamicExpansion_ExcludeFilterOnly_ReturnsFalse()
    {
        var config = new TestFilterConfiguration
        {
            ExcludeCategories = ["Method"]
        };

        Assert.False(config.RequiresDynamicExpansion);
    }

    [Test]
    public void ShouldIncludeTest_NoFilters_ReturnsTrue()
    {
        var config = new TestFilterConfiguration();
        var categories = new[] { "Unit", "Integration" };
        var tags = new[] { "Fast", "Slow" };

        var result = config.ShouldIncludeTest(categories, tags, "TestName");

        Assert.True(result);
    }

    [Test]
    public void ShouldIncludeTest_EmptyCollections_NoFilters_ReturnsTrue()
    {
        var config = new TestFilterConfiguration();
        var categories = Array.Empty<string>();
        var tags = Array.Empty<string>();

        var result = config.ShouldIncludeTest(categories, tags, "TestName");

        Assert.True(result);
    }

    [Test]
    public void ShouldIncludeTest_IncludeCategory_MatchingCategory_ReturnsTrue()
    {
        var config = new TestFilterConfiguration
        {
            IncludeCategories = new[] { "Integration" }
        };
        var categories = new[] { "Integration" };
        var tags = Array.Empty<string>();

        var result = config.ShouldIncludeTest(categories, tags, "TestName");

        Assert.True(result);
    }

    [Test]
    public void ShouldIncludeTest_IncludeCategory_NonMatchingCategory_ReturnsFalse()
    {
        var config = new TestFilterConfiguration
        {
            IncludeCategories = new[] { "Integration" }
        };
        var categories = new[] { "Unit" };
        var tags = Array.Empty<string>();

        var result = config.ShouldIncludeTest(categories, tags, "TestName");

        Assert.False(result);
    }

    [Test]
    public void ShouldIncludeTest_IncludeCategory_CaseInsensitive_ReturnsTrue()
    {
        var config = new TestFilterConfiguration
        {
            IncludeCategories = new[] { "INTEGRATION" }
        };
        var categories = new[] { "integration" };
        var tags = Array.Empty<string>();

        var result = config.ShouldIncludeTest(categories, tags, "TestName");

        Assert.True(result);
    }

    [Test]
    public void ShouldIncludeTest_IncludeTag_MatchingTag_ReturnsTrue()
    {
        var config = new TestFilterConfiguration
        {
            IncludeTags = new[] { "Fast" }
        };
        var categories = Array.Empty<string>();
        var tags = new[] { "Fast" };

        var result = config.ShouldIncludeTest(categories, tags, "TestName");

        Assert.True(result);
    }

    [Test]
    public void ShouldIncludeTest_IncludeTag_NonMatchingTag_ReturnsFalse()
    {
        var config = new TestFilterConfiguration
        {
            IncludeTags = new[] { "Fast" }
        };
        var categories = Array.Empty<string>();
        var tags = new[] { "Slow" };

        var result = config.ShouldIncludeTest(categories, tags, "TestName");

        Assert.False(result);
    }

    [Test]
    public void ShouldIncludeTest_IncludeTag_CaseInsensitive_ReturnsTrue()
    {
        var config = new TestFilterConfiguration
        {
            IncludeTags = new[] { "FAST" }
        };
        var categories = Array.Empty<string>();
        var tags = new[] { "fast" };

        var result = config.ShouldIncludeTest(categories, tags, "TestName");

        Assert.True(result);
    }

    [Test]
    public void ShouldIncludeTest_ExcludeCategory_MatchingCategory_ReturnsFalse()
    {
        var config = new TestFilterConfiguration
        {
            ExcludeCategories = new[] { "Integration" }
        };
        var categories = new[] { "Integration" };
        var tags = Array.Empty<string>();

        var result = config.ShouldIncludeTest(categories, tags, "TestName");

        Assert.False(result);
    }

    [Test]
    public void ShouldIncludeTest_ExcludeCategory_NonMatchingCategory_ReturnsTrue()
    {
        var config = new TestFilterConfiguration
        {
            ExcludeCategories = new[] { "Integration" }
        };
        var categories = new[] { "Unit" };
        var tags = Array.Empty<string>();

        var result = config.ShouldIncludeTest(categories, tags, "TestName");

        Assert.True(result);
    }

    [Test]
    public void ShouldIncludeTest_ExcludeCategory_CaseInsensitive_ReturnsFalse()
    {
        var config = new TestFilterConfiguration
        {
            ExcludeCategories = new[] { "INTEGRATION" }
        };
        var categories = new[] { "integration" };
        var tags = Array.Empty<string>();

        var result = config.ShouldIncludeTest(categories, tags, "TestName");

        Assert.False(result);
    }

    [Test]
    public void ShouldIncludeTest_ExcludeTag_MatchingTag_ReturnsFalse()
    {
        var config = new TestFilterConfiguration
        {
            ExcludeTags = new[] { "Slow" }
        };
        var categories = Array.Empty<string>();
        var tags = new[] { "Slow" };

        var result = config.ShouldIncludeTest(categories, tags, "TestName");

        Assert.False(result);
    }

    [Test]
    public void ShouldIncludeTest_ExcludeTag_NonMatchingTag_ReturnsTrue()
    {
        var config = new TestFilterConfiguration
        {
            ExcludeTags = new[] { "Slow" }
        };
        var categories = Array.Empty<string>();
        var tags = new[] { "Fast" };

        var result = config.ShouldIncludeTest(categories, tags, "TestName");

        Assert.True(result);
    }

    [Test]
    public void ShouldIncludeTest_ExcludeTag_CaseInsensitive_ReturnsFalse()
    {
        var config = new TestFilterConfiguration
        {
            ExcludeTags = new[] { "SLOW" }
        };
        var categories = Array.Empty<string>();
        var tags = new[] { "slow" };

        var result = config.ShouldIncludeTest(categories, tags, "TestName");

        Assert.False(result);
    }

    [Test]
    public void ShouldIncludeTest_ExcludePrecedence_ExcludeWins()
    {
        var config = new TestFilterConfiguration
        {
            IncludeCategories = new[] { "Integration" },
            ExcludeCategories = new[] { "Integration" }
        };
        var categories = new[] { "Integration" };
        var tags = Array.Empty<string>();

        var result = config.ShouldIncludeTest(categories, tags, "TestName");

        Assert.False(result);
    }

    [Test]
    public void ShouldIncludeTest_ExcludePrecedence_TagExcludeWins()
    {
        var config = new TestFilterConfiguration
        {
            IncludeTags = new[] { "Slow" },
            ExcludeTags = new[] { "Slow" }
        };
        var categories = Array.Empty<string>();
        var tags = new[] { "Slow" };

        var result = config.ShouldIncludeTest(categories, tags, "TestName");

        Assert.False(result);
    }

    [Test]
    public void ShouldIncludeTest_OrLogic_MatchesCategory_ReturnsTrue()
    {
        var config = new TestFilterConfiguration
        {
            IncludeCategories = new[] { "Integration" },
            IncludeTags = new[] { "Fast" }
        };
        var categories = new[] { "Integration" };
        var tags = new[] { "Slow" };

        var result = config.ShouldIncludeTest(categories, tags, "TestName");

        Assert.True(result);
    }

    [Test]
    public void ShouldIncludeTest_OrLogic_MatchesTag_ReturnsTrue()
    {
        var config = new TestFilterConfiguration
        {
            IncludeCategories = new[] { "Integration" },
            IncludeTags = new[] { "Fast" }
        };
        var categories = new[] { "Unit" };
        var tags = new[] { "Fast" };

        var result = config.ShouldIncludeTest(categories, tags, "TestName");

        Assert.True(result);
    }

    [Test]
    public void ShouldIncludeTest_OrLogic_MatchesBoth_ReturnsTrue()
    {
        var config = new TestFilterConfiguration
        {
            IncludeCategories = new[] { "Integration" },
            IncludeTags = new[] { "Fast" }
        };
        var categories = new[] { "Integration" };
        var tags = new[] { "Fast" };

        var result = config.ShouldIncludeTest(categories, tags, "TestName");

        Assert.True(result);
    }

    [Test]
    public void ShouldIncludeTest_OrLogic_MatchesNeither_ReturnsFalse()
    {
        var config = new TestFilterConfiguration
        {
            IncludeCategories = new[] { "Integration" },
            IncludeTags = new[] { "Fast" }
        };
        var categories = new[] { "Unit" };
        var tags = new[] { "Slow" };

        var result = config.ShouldIncludeTest(categories, tags, "TestName");

        Assert.False(result);
    }

    [Test]
    public void ShouldIncludeTest_TestWithNoCategories_IncludeCategoryFilter_ReturnsFalse()
    {
        var config = new TestFilterConfiguration
        {
            IncludeCategories = new[] { "Integration" }
        };
        var categories = Array.Empty<string>();
        var tags = Array.Empty<string>();

        var result = config.ShouldIncludeTest(categories, tags, "TestName");

        Assert.False(result);
    }

    [Test]
    public void ShouldIncludeTest_TestWithNoTags_IncludeTagFilter_ReturnsFalse()
    {
        var config = new TestFilterConfiguration
        {
            IncludeTags = new[] { "Fast" }
        };
        var categories = Array.Empty<string>();
        var tags = Array.Empty<string>();

        var result = config.ShouldIncludeTest(categories, tags, "TestName");

        Assert.False(result);
    }

    [Test]
    public void ShouldIncludeTest_TestWithNoCategories_ExcludeCategoryFilter_ReturnsTrue()
    {
        var config = new TestFilterConfiguration
        {
            ExcludeCategories = new[] { "Integration" }
        };
        var categories = Array.Empty<string>();
        var tags = Array.Empty<string>();

        var result = config.ShouldIncludeTest(categories, tags, "TestName");

        Assert.True(result);
    }

    [Test]
    public void ShouldIncludeTest_TestWithNoTags_ExcludeTagFilter_ReturnsTrue()
    {
        var config = new TestFilterConfiguration
        {
            ExcludeTags = new[] { "Slow" }
        };
        var categories = Array.Empty<string>();
        var tags = Array.Empty<string>();

        var result = config.ShouldIncludeTest(categories, tags, "TestName");

        Assert.True(result);
    }

    [Test]
    public void ShouldIncludeTest_MultipleIncludeCategories_MatchesAny_ReturnsTrue()
    {
        var config = new TestFilterConfiguration
        {
            IncludeCategories = new[] { "Integration", "Unit", "E2E" }
        };
        var categories = new[] { "Unit" };
        var tags = Array.Empty<string>();

        var result = config.ShouldIncludeTest(categories, tags, "TestName");

        Assert.True(result);
    }

    [Test]
    public void ShouldIncludeTest_MultipleIncludeTags_MatchesAny_ReturnsTrue()
    {
        var config = new TestFilterConfiguration
        {
            IncludeTags = new[] { "Fast", "Slow", "Medium" }
        };
        var categories = Array.Empty<string>();
        var tags = new[] { "Medium" };

        var result = config.ShouldIncludeTest(categories, tags, "TestName");

        Assert.True(result);
    }

    [Test]
    public void ShouldIncludeTest_MultipleExcludeCategories_MatchesAny_ReturnsFalse()
    {
        var config = new TestFilterConfiguration
        {
            ExcludeCategories = new[] { "Integration", "E2E" }
        };
        var categories = new[] { "Integration", "Database" };
        var tags = Array.Empty<string>();

        var result = config.ShouldIncludeTest(categories, tags, "TestName");

        Assert.False(result);
    }

    [Test]
    public void ShouldIncludeTest_MultipleExcludeTags_MatchesAny_ReturnsFalse()
    {
        var config = new TestFilterConfiguration
        {
            ExcludeTags = new[] { "Slow", "Flaky" }
        };
        var categories = Array.Empty<string>();
        var tags = new[] { "Fast", "Slow" };

        var result = config.ShouldIncludeTest(categories, tags, "TestName");

        Assert.False(result);
    }

    [Test]
    public void ShouldIncludeTest_TestWithMultipleCategories_IncludeFilter_MatchesOne_ReturnsTrue()
    {
        var config = new TestFilterConfiguration
        {
            IncludeCategories = new[] { "Integration" }
        };
        var categories = new[] { "Unit", "Integration", "Database" };
        var tags = Array.Empty<string>();

        var result = config.ShouldIncludeTest(categories, tags, "TestName");

        Assert.True(result);
    }

    [Test]
    public void ShouldIncludeTest_TestWithMultipleTags_IncludeFilter_MatchesOne_ReturnsTrue()
    {
        var config = new TestFilterConfiguration
        {
            IncludeTags = new[] { "Fast" }
        };
        var categories = Array.Empty<string>();
        var tags = new[] { "Slow", "Fast", "Flaky" };

        var result = config.ShouldIncludeTest(categories, tags, "TestName");

        Assert.True(result);
    }

    [Test]
    public void ShouldIncludeTest_ComplexScenario_IncludeAndExclude_ExcludeWins()
    {
        var config = new TestFilterConfiguration
        {
            IncludeCategories = new[] { "Integration", "Unit" },
            ExcludeCategories = new[] { "Flaky" },
            IncludeTags = new[] { "Fast" },
            ExcludeTags = new[] { "Slow" }
        };
        var categories = new[] { "Integration", "Flaky" };
        var tags = new[] { "Fast" };

        var result = config.ShouldIncludeTest(categories, tags, "TestName");

        Assert.False(result);
    }

    [Test]
    public void ShouldIncludeTest_ComplexScenario_TagExcludeWins()
    {
        var config = new TestFilterConfiguration
        {
            IncludeCategories = new[] { "Integration" },
            IncludeTags = new[] { "Fast", "Slow" },
            ExcludeTags = new[] { "Slow" }
        };
        var categories = new[] { "Integration" };
        var tags = new[] { "Slow" };

        var result = config.ShouldIncludeTest(categories, tags, "TestName");

        Assert.False(result);
    }

    [Test]
    public void ShouldIncludeTest_ComplexScenario_PassesAllFilters()
    {
        var config = new TestFilterConfiguration
        {
            IncludeCategories = new[] { "Integration", "Unit" },
            ExcludeCategories = new[] { "Flaky" },
            IncludeTags = new[] { "Fast" },
            ExcludeTags = new[] { "Slow" }
        };
        var categories = new[] { "Integration" };
        var tags = new[] { "Fast" };

        var result = config.ShouldIncludeTest(categories, tags, "TestName");

        Assert.True(result);
    }

    [Test]
    public void ShouldIncludeTest_TestNamePattern_ExactMatch_ReturnsTrue()
    {
        var config = new TestFilterConfiguration
        {
            TestNamePatterns = new[] { "MyTest" }
        };
        var categories = Array.Empty<string>();
        var tags = Array.Empty<string>();

        var result = config.ShouldIncludeTest(categories, tags, "MyTest");

        Assert.True(result);
    }

    [Test]
    public void ShouldIncludeTest_TestNamePattern_WildcardMatch_ReturnsTrue()
    {
        var config = new TestFilterConfiguration
        {
            TestNamePatterns = new[] { "My*Test" }
        };
        var categories = Array.Empty<string>();
        var tags = Array.Empty<string>();

        var result = config.ShouldIncludeTest(categories, tags, "MyAwesomeTest");

        Assert.True(result);
    }

    [Test]
    public void ShouldIncludeTest_TestNamePattern_QuestionMarkWildcard_ReturnsTrue()
    {
        var config = new TestFilterConfiguration
        {
            TestNamePatterns = new[] { "Test?" }
        };
        var categories = Array.Empty<string>();
        var tags = Array.Empty<string>();

        var result = config.ShouldIncludeTest(categories, tags, "Test1");

        Assert.True(result);
    }

    [Test]
    public void ShouldIncludeTest_TestNamePattern_NoMatch_ReturnsFalse()
    {
        var config = new TestFilterConfiguration
        {
            TestNamePatterns = new[] { "Integration*" }
        };
        var categories = Array.Empty<string>();
        var tags = Array.Empty<string>();

        var result = config.ShouldIncludeTest(categories, tags, "UnitTest");

        Assert.False(result);
    }

    [Test]
    public void ShouldIncludeTest_TestNameRegex_SimpleMatch_ReturnsTrue()
    {
        var config = new TestFilterConfiguration
        {
            TestNameRegexPatterns = new[] { new System.Text.RegularExpressions.Regex("^Test.*") }
        };
        var categories = Array.Empty<string>();
        var tags = Array.Empty<string>();

        var result = config.ShouldIncludeTest(categories, tags, "TestMethod");

        Assert.True(result);
    }

    [Test]
    public void ShouldIncludeTest_TestNameRegex_ComplexPattern_ReturnsTrue()
    {
        var config = new TestFilterConfiguration
        {
            TestNameRegexPatterns = new[] { new System.Text.RegularExpressions.Regex(@"Test\d+_\w+") }
        };
        var categories = Array.Empty<string>();
        var tags = Array.Empty<string>();

        var result = config.ShouldIncludeTest(categories, tags, "Test123_ShouldPass");

        Assert.True(result);
    }

    [Test]
    public void ShouldIncludeTest_TestNameRegex_NoMatch_ReturnsFalse()
    {
        var config = new TestFilterConfiguration
        {
            TestNameRegexPatterns = new[] { new System.Text.RegularExpressions.Regex("^Integration") }
        };
        var categories = Array.Empty<string>();
        var tags = Array.Empty<string>();

        var result = config.ShouldIncludeTest(categories, tags, "UnitTest");

        Assert.False(result);
    }

    [Test]
    public void ShouldIncludeTest_MultipleTestNamePatterns_MatchesOne_ReturnsTrue()
    {
        var config = new TestFilterConfiguration
        {
            TestNamePatterns = new[] { "Integration*", "Unit*" }
        };
        var categories = Array.Empty<string>();
        var tags = Array.Empty<string>();

        var result = config.ShouldIncludeTest(categories, tags, "UnitTest");

        Assert.True(result);
    }

    [Test]
    public void ShouldIncludeTest_TestNamePattern_CaseInsensitive_ReturnsTrue()
    {
        var config = new TestFilterConfiguration
        {
            TestNamePatterns = new[] { "mytest" }
        };
        var categories = Array.Empty<string>();
        var tags = Array.Empty<string>();

        var result = config.ShouldIncludeTest(categories, tags, "MyTest");

        Assert.True(result);
    }

    [Test]
    public void ShouldIncludeTest_CombinedFilters_TestNameAndCategory_BothRequired_ReturnsTrue()
    {
        var config = new TestFilterConfiguration
        {
            IncludeCategories = new[] { "Integration" },
            TestNamePatterns = new[] { "*Database*" }
        };
        var categories = new[] { "Integration" };
        var tags = Array.Empty<string>();

        var result = config.ShouldIncludeTest(categories, tags, "Test_Database_Connection");

        Assert.True(result);
    }

    [Test]
    public void ShouldExpandDynamicTest_NonMatchingDescriptorWithIncludeFilter_DiffersFromShouldIncludeTest()
    {
        var config = new TestFilterConfiguration
        {
            IncludeCategories = ["RowOnly"]
        };
        var categories = new[] { "Method" };
        var tags = Array.Empty<string>();

        Assert.True(config.ShouldExpandDynamicTest(categories, tags, "Add"));
        Assert.False(config.ShouldIncludeTest(categories, tags, "Add"));
    }

    [Test]
    public void ShouldIncludeTest_MethodLevelCategoryMatches_ReturnsTrue()
    {
        var config = new TestFilterConfiguration
        {
            IncludeCategories = ["Method"]
        };

        Assert.True(config.ShouldIncludeTest(["Method"], Array.Empty<string>(), "Add"));
    }
}
