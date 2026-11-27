namespace ClaudeMonitoring.Core.Tests; public class Smoke { [Fact] public void Ok() => Assert.Equal("Claude Monitoring", ClaudeMonitoring.Core.AppInfo.Name); }
