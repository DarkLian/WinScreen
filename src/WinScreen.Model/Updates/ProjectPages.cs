namespace WinScreen.Updates;

// Fixed addresses: a copy built without the update repository has them too.
internal static class ProjectPages
{
    private const string Home = "https://github.com/DarkLian/WinScreen/";

    internal static Uri Feedback { get; } = new(Home + "issues");

    internal static Uri UserGuide(string language) => new(Home + "blob/main/docs/" + language switch
    {
        "zh-Hans" => "translations/USER_GUIDE.zh-CN.md",
        "zh-Hant" => "translations/USER_GUIDE.zh-TW.md",
        _ => "USER_GUIDE.md",
    });
}
