using System.Text.RegularExpressions;

namespace RockBot.Sandbox.Tests;

/// <summary>The Python packages baked into the sandbox image (src/RockBot.Sandbox/Dockerfile).</summary>
[TestClass]
public sealed class ImagePackagesTests
{
    private static readonly Dictionary<string, string> Packages = Read();

    [TestMethod]
    public void EveryPackageNamedIsPinned()
    {
        Assert.IsNotEmpty(Packages);
        foreach (var (name, version) in Packages)
            Assert.AreNotEqual("", version, $"{name} has no version");
    }

    /// <summary>numpy's wheels from 2.4 on need a CPU with SSE4.2; the image must also run without it.</summary>
    [TestMethod]
    public void NumpyRunsOnAnyX64Cpu() =>
        Assert.IsLessThan(new Version(2, 4), Version.Parse(Packages["numpy"]));

    private static Dictionary<string, string> Read()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "RockBot.slnx")))
            root = root.Parent;
        var text = File.ReadAllText(Path.Combine(root!.FullName, "src", "RockBot.Sandbox", "Dockerfile"));
        var arguments = Regex.Match(text, @"pip3 install ([^&]*)&&").Groups[1].Value;
        return arguments.Split([' ', '\\', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Where(argument => !argument.StartsWith("--", StringComparison.Ordinal))
            .Select(argument => argument.Split("==", 2))
            .ToDictionary(parts => parts[0], parts => parts.Length > 1 ? parts[1] : "");
    }
}
