using System.IO;
using DancingDock.Services;
using Xunit;

namespace DancingDock.Tests;

/// <summary>
/// Tests logger initialization and level filtering in an isolated directory.
/// </summary>
public class LoggerTests
{
    [Fact]
    public void Initialize_CreatesDirectory_AndFiltersBelowMinimumLevel()
    {
        string directory = Path.Combine(Path.GetTempPath(),
            "DancingDockLoggerTests_" + Guid.NewGuid().ToString("N"));
        try
        {
            Logger.Initialize(directory, LogLevel.Warning);
            Logger.Info("info-should-be-filtered");
            Logger.Warn("warning-should-be-written");

            string file = Assert.Single(Directory.GetFiles(directory, "dancingdock-*.log"));
            string text = File.ReadAllText(file);
            Assert.DoesNotContain("info-should-be-filtered", text);
            Assert.Contains("warning-should-be-written", text);
            Assert.Contains("[WARN]", text);
        }
        finally
        {
            Logger.Initialize(string.Empty, LogLevel.Info);
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }
}
