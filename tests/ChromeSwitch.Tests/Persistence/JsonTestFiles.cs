namespace ChromeSwitch.Tests.Persistence;

internal static class JsonTestFiles
{
    internal const string DesignConfig = """
        {
          "schemaVersion": 1,
          "chromeProfiles": {
            "order": ["Default", "Profile 1"],
            "hidden": ["Profile 2"]
          },
          "otherBrowsers": {
            "order": ["MSEdge", "Firefox"],
            "hidden": ["Firefox"]
          }
        }
        """;

    internal const string DesignRules = """
        {
          "schemaVersion": 1,
          "rules": [
            {
              "host": "example.com",
              "target": { "kind": "chromeProfile", "id": "Default" }
            },
            {
              "host": "xn--fsqu00a.xn--0zwm56d",
              "target": { "kind": "otherBrowser", "id": "Firefox" }
            },
            {
              "host": "2001:db8::1",
              "target": { "kind": "chromeProfile", "id": "Profile 1" }
            }
          ]
        }
        """;
}
