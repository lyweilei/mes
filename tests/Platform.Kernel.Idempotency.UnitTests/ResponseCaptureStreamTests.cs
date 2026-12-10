namespace Platform.Kernel.Idempotency.UnitTests;

public class ResponseCaptureStreamTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Write_PassesThroughAndCaptures()
    {
        using var inner = new MemoryStream();
        await using var capture = new ResponseCaptureStream(inner, maxBytes: 10);

        await capture.WriteAsync("abc"u8.ToArray(), Token);
        capture.Write("de"u8);

        inner.ToArray().ShouldBe("abcde"u8.ToArray());
        capture.Captured.ToArray().ShouldBe("abcde"u8.ToArray());
        capture.Overflowed.ShouldBeFalse();
    }

    [Fact]
    public async Task Write_BeyondLimit_StopsCapturingButKeepsPassingThrough()
    {
        using var inner = new MemoryStream();
        await using var capture = new ResponseCaptureStream(inner, maxBytes: 4);

        await capture.WriteAsync("abc"u8.ToArray(), Token);
        await capture.WriteAsync("def"u8.ToArray(), Token);
        await capture.WriteAsync("g"u8.ToArray(), Token);

        inner.ToArray().ShouldBe("abcdefg"u8.ToArray());
        capture.Overflowed.ShouldBeTrue();
        capture.Captured.IsEmpty.ShouldBeTrue();
    }
}
