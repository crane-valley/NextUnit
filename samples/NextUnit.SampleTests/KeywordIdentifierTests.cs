// Every C# keyword is lowercase, and the escaped spelling is the subject of this file.
#pragma warning disable IDE1006

namespace NextUnit.SampleTests;

public class KeywordIdentifierTests
{
    public sealed class @event
    {
        public int Value { get; init; }
    }

    public sealed class @return : IEnumerable<object?[]>
    {
        public IEnumerator<object?[]> GetEnumerator()
        {
            yield return [new @event { Value = 1 }];
            yield return [new @event { Value = 2 }];
        }

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    public static class @static
    {
        public static IEnumerable<object?[]> Rows()
        {
            yield return [new @event { Value = 3 }];
        }
    }

    [Test]
    [ClassDataSource<@return>]
    public void ClassDataSource_WithKeywordNamedTypes(@event value)
    {
        Assert.True(value.Value > 0);
    }

    [Test]
    [TestData(nameof(@static.Rows), MemberType = typeof(@static))]
    public void TestData_WithKeywordNamedMemberType(@event value)
    {
        Assert.Equal(3, value.Value);
    }
}

public class @class
{
    [Test]
    public void KeywordNamedTestClass_Runs()
    {
        Assert.True(true);
    }
}
