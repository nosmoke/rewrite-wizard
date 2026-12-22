using System.Net;
using System.Text;
using RewriteWizard.Core;

namespace RewriteWizard.Tests;

public class ApiTests
{
    private static string Stream(string text, string stop) => string.Join("", new[]
    {
        ("message_start", """{"type":"message_start","message":{"id":"m","type":"message","role":"assistant","model":"x","content":[],"stop_reason":null,"stop_sequence":null,"usage":{"input_tokens":1,"output_tokens":1}}}"""),
        ("content_block_start", """{"type":"content_block_start","index":0,"content_block":{"type":"text","text":""}}"""),
        ("content_block_delta", $$$"""{"type":"content_block_delta","index":0,"delta":{"type":"text_delta","text":"{{{text}}}"}}"""),
        ("content_block_stop", """{"type":"content_block_stop","index":0}"""),
        ("message_delta", $$$"""{"type":"message_delta","delta":{"stop_reason":"{{{stop}}}","stop_sequence":null},"usage":{"output_tokens":5}}"""),
        ("message_stop", """{"type":"message_stop"}"""),
    }.Select(e => $"event: {e.Item1}\ndata: {e.Item2}\n\n"));

    private static async Task<(string Body, string? Beta, Func<Task<string>> Result)> Call(string model, int status, string reply)
    {
        var port = Random.Shared.Next(20000, 40000);
        using var server = new HttpListener();
        server.Prefixes.Add($"http://127.0.0.1:{port}/");
        server.Start();
        var call = new ApiClaudeClient("test-key", $"http://127.0.0.1:{port}")
            .CompleteAsync(new(model, "system", "שלום", true), null, default);
        var context = await server.GetContextAsync();
        var body = await new StreamReader(context.Request.InputStream, Encoding.UTF8).ReadToEndAsync();
        var beta = context.Request.Headers["anthropic-beta"];
        context.Response.StatusCode = status;
        context.Response.ContentType = status == 200 ? "text/event-stream" : "application/json";
        context.Response.OutputStream.Write(Encoding.UTF8.GetBytes(reply));
        context.Response.Close();
        try { await call; } catch (ClaudeException) { }
        return (body, beta, () => call);
    }

    [Fact]
    public async Task Streams_an_answer_with_fallback_on_opus()
    {
        var (body, beta, result) = await Call("claude-opus-5-6", 200, Stream("תודה", "end_turn"));
        Assert.Equal("תודה", await result());
        Assert.Contains("\"fallbacks\":\"default\"", body.Replace(" ", ""));
        Assert.Contains("server-side-fallback", beta);
        Assert.Contains("\"effort\":\"low\"", body.Replace(" ", ""));
    }

    [Fact]
    public async Task Leaves_fallback_out_on_haiku()
    {
        var (body, beta, result) = await Call("claude-haiku-5-5", 200, Stream("ok", "end_turn"));
        Assert.Equal("ok", await result());
        Assert.DoesNotContain("fallbacks", body);
        Assert.DoesNotContain("fallback", beta ?? "");
    }

    [Theory]
    [InlineData("refusal", "declined")]
    [InlineData("max_tokens", "too long")]
    public async Task Never_returns_partial_text(string stop, string expected)
    {
        var (_, _, result) = await Call("claude-opus-5-6", 200, Stream("half", stop));
        Assert.Contains(expected, (await Assert.ThrowsAsync<ClaudeException>(result)).Message);
    }

    [Fact]
    public async Task Explains_a_bad_key()
    {
        var (_, _, result) = await Call("claude-opus-5-6", 401, """{"type":"error","error":{"type":"authentication_error","message":"invalid x-api-key"}}""");
        Assert.Contains("did not accept", (await Assert.ThrowsAsync<ClaudeException>(result)).Message);
    }
}
