using System.Reflection;
using System.Text.RegularExpressions;
using Xunit;

namespace WinScreen.Tests;

/// <summary>
/// A test with no category runs in the logic suite: in CI, and on the owner's PC while it is in use. A test that starts a
/// test window or a whole tray app opens windows on that desktop, so it is RealWindows (two of each had no category
/// until 8 Dec 2026). Logic only: no window opens.
/// </summary>
public sealed class TestCategoryTests
{
    internal static readonly Regex OnTheDesktop = new(@"\bnew\s+(?:[\w.]+\.)?(?:TargetProcess|TrayApplication)\s*\(",
        RegexOptions.CultureInvariant);

    private const BindingFlags Declared = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public |
                                          BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

    private static IEnumerable<string> Categories(MemberInfo member) =>
        member.GetCustomAttributesData()
            .Where(attribute => attribute.AttributeType == typeof(TraitAttribute) && attribute.ConstructorArguments.Count == 2 &&
                                Equals(attribute.ConstructorArguments[0].Value, "Category"))
            .Select(attribute => attribute.ConstructorArguments[1].Value as string ?? "");

    private static int Indent(string line) => line.Length - line.TrimStart().Length;

    /// <summary>
    /// Each method of this name in the code, from its signature to the next member: a line no deeper than the signature
    /// that isn't one of its own braces. Text that ends early (a string with less indent) can only hide a finding.
    /// </summary>
    internal static IEnumerable<string> Bodies(string code, string method)
    {
        string[] lines = code.Replace("\r\n", "\n").Split('\n');
        var signature = new Regex(@"\b(?:void|Task)\s+" + Regex.Escape(method) + @"\s*\(", RegexOptions.CultureInvariant);
        for (int i = 0; i < lines.Length; i++)
        {
            if (!signature.IsMatch(lines[i])) continue;
            int indent = Indent(lines[i]);
            var body = new List<string> { lines[i] };
            for (int j = i + 1; j < lines.Length; j++)
            {
                string line = lines[j], text = line.Trim();
                if (text.Length > 0)
                {
                    int at = Indent(line);
                    if (at < indent || at == indent && !text.StartsWith('{') && !text.StartsWith('}')) break;
                }
                body.Add(line);
            }
            yield return string.Join('\n', body);
        }
    }

    [Fact]
    public void A_test_that_opens_windows_on_the_desktop_has_a_category()
    {
        var problems = new List<string>();
        foreach (Type type in typeof(TestCategoryTests).Assembly.GetTypes())
        {
            if (type == typeof(TestCategoryTests) || Categories(type).Any()) continue;
            MethodInfo[] logic = type.GetMethods(Declared)
                .Where(method => method.IsDefined(typeof(FactAttribute), inherit: true) && !Categories(method).Any()).ToArray();
            if (logic.Length == 0) continue;
            var declaredIn = new Regex(@"\bclass\s+" + Regex.Escape(type.Name) + @"\b", RegexOptions.CultureInvariant);
            foreach ((string path, string code) in SkippedTests.Sources.Value)
            {
                if (!declaredIn.IsMatch(code)) continue;
                foreach (MethodInfo method in logic)
                    if (Bodies(code, method.Name).Any(OnTheDesktop.IsMatch))
                        problems.Add($"{path}: {type.Name}.{method.Name} opens windows on the desktop; give it [Trait(\"Category\", \"RealWindows\")].");
            }
        }
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    [Fact]
    public void The_check_reads_one_test_at_a_time()
    {
        const string code =
            "    [Fact]\n    public void One() => Run(() =>\n    {\n        Thing();\n    });\n\n" +
            "    [Fact]\n    public void Two()\n    {\n        Other();\n    }\n}\n";
        string one = Assert.Single(Bodies(code, "One"));
        Assert.Contains("Thing()", one);
        Assert.DoesNotContain("Other()", one);
        Assert.Contains("Other()", Assert.Single(Bodies(code, "Two")));
        Assert.Empty(Bodies(code, "Three"));
        Assert.Matches(OnTheDesktop, "using var target = new Support.TargetProcess(new Rectangle(0, 0, 9, 9));");
        Assert.Matches(OnTheDesktop, "using var app = new Tray.TrayApplication(windows, settings, path);");
        Assert.DoesNotMatch(OnTheDesktop, "Support.TargetProcess.Find(window);");
    }
}
