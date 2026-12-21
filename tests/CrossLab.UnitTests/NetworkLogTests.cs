using System.Text;
using System.Text.Json;
using CrossLab.Application.Sessions;
using CrossLab.Contracts.Sessions;

namespace CrossLab.UnitTests;

public sealed class NetworkLogTests
{
    [Fact]
    public void Keeps_metadata_and_hides_every_credential()
    {
        var log = Log(
            """{"method":"Network.requestWillBeSent","params":{"requestId":"1","timestamp":1.0,"type":"XHR","request":{"method":"POST","url":"https://user:pw@shop.test/api?page=2&token=abc&code=1234567#frag","headers":{"Authorization":"Bearer s3cret","Cookie":"sid=s3cret","X-New-Api-Key":"s3cret","Accept":"application/json"},"postData":"password=s3cret"}}}""",
            """{"method":"Network.responseReceived","params":{"requestId":"1","timestamp":1.2,"response":{"status":201,"mimeType":"application/json","headers":{"Set-Cookie":"sid=s3cret","Content-Type":"application/json"}}}}""",
            """{"method":"Network.loadingFinished","params":{"requestId":"1","timestamp":1.25,"encodedDataLength":512}}""",
            """{"method":"Page.frameNavigated","params":{"secret":"s3cret"}}""");

        var json = Encoding.UTF8.GetString(NetworkLog.FromPerformanceLog(log)!);
        Assert.DoesNotContain("s3cret", json, StringComparison.Ordinal);
        Assert.DoesNotContain("pw@", json, StringComparison.Ordinal);
        var entry = Assert.Single(JsonSerializer.Deserialize<List<NetworkLogEntry>>(json, JsonSerializerOptions.Web)!);
        Assert.Equal("https://shop.test/api?page=2&token=[redacted]&code=[redacted]", entry.Url);
        Assert.Equal((201, 512L, 250.0), (entry.Status, entry.TransferredBytes, entry.DurationMs));
        Assert.Equal("application/json", entry.RequestHeaders["Accept"]);
        Assert.Equal(NetworkLog.Redacted, entry.RequestHeaders["Authorization"]);
    }

    [Fact]
    public void Redirects_and_failures_are_separate_entries()
    {
        var log = Log(
            """{"method":"Network.requestWillBeSent","params":{"requestId":"1","timestamp":1,"request":{"method":"GET","url":"http://a.test/","headers":{}}}}""",
            """{"method":"Network.requestWillBeSent","params":{"requestId":"1","timestamp":2,"redirectResponse":{"status":302,"headers":{}},"request":{"method":"GET","url":"http://b.test/","headers":{}}}}""",
            """{"method":"Network.loadingFailed","params":{"requestId":"1","timestamp":3,"errorText":"net::ERR_FAILED"}}""");
        var entries = JsonSerializer.Deserialize<List<NetworkLogEntry>>(NetworkLog.FromPerformanceLog(log)!, JsonSerializerOptions.Web)!;
        Assert.Equal([302, null], entries.Select(e => e.Status));
        Assert.Equal("net::ERR_FAILED", entries[1].Error);
    }

    [Theory]
    [InlineData("data:text/html,secret", "data:[redacted]")]
    [InlineData("not a url", "[redacted]")]
    public void Urls_that_carry_content_are_hidden(string url, string expected) => Assert.Equal(expected, NetworkLog.RedactUrl(url));

    [Theory]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("broken")]
    [InlineData("""[{"message":"broken"}]""")]
    public void Useless_logs_give_no_evidence(string log) => Assert.Null(NetworkLog.FromPerformanceLog(Encoding.UTF8.GetBytes(log)));

    [Fact]
    public void Profiles_are_found_by_name_and_translate_to_the_emulator()
    {
        Assert.Equal("672:1440", NetworkProfiles.Find(" Fast-3G ")!.EmulatorSpeed);
        Assert.Null(NetworkProfiles.Find("none"));
        Assert.Null(NetworkProfiles.Find(null));
    }

    private static byte[] Log(params string[] messages) => JsonSerializer.SerializeToUtf8Bytes(
        messages.Select(m => new { level = "INFO", timestamp = 1, message = $$"""{"message":{{m}},"webview":"x"}""" }));
}
