using QuackTV.Core.Epg;

namespace QuackTV.Tests;

/// <summary>The examples shared with the Android app.</summary>
public class GuideListTests
{
    public static TheoryData<string, string[]> Examples()
    {
        var data = new TheoryData<string, string[]>();
        foreach (var e in SharedData.Read("guide-lists.json").EnumerateArray())
            data.Add(e.GetProperty("input").GetString()!, e.GetProperty("addresses").EnumerateArray().Select(a => a.GetString()!).ToArray());
        return data;
    }

    [Theory]
    [MemberData(nameof(Examples))]
    public void Splits_the_guide_field(string input, string[] addresses) => Assert.Equal(addresses, GuideList.Split(input));
}
