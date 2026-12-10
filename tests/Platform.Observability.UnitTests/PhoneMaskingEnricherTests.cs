using System.Globalization;
using Serilog;
using Serilog.Core;
using Serilog.Events;

namespace Platform.Observability.UnitTests;

public class PhoneMaskingEnricherTests
{
    [Fact]
    public void Enrich_MasksScalarPropertyAndRenderedMessage()
    {
        var logEvent = Capture(logger => logger.Information("用户 {Phone} 获取验证码", "13812345678"));

        Render(logEvent).ShouldBe("用户 \"138****5678\" 获取验证码");
        logEvent.Properties["Phone"].ToString().ShouldNotContain("13812345678");
    }

    [Fact]
    public void Enrich_MasksDestructuredObjectsSequencesAndDictionaries()
    {
        var logEvent = Capture(logger => logger.Information(
            "{@Request} {Phones} {Map}",
            new { Phone = "13812345678", Nested = new { Contact = "联系 15900001111" } },
            new List<string> { "13700002222", "无" },
            new Dictionary<string, string> { ["13600003333"] = "13500004444" }));

        var rendered = Render(logEvent);
        foreach (var raw in new[] { "13812345678", "15900001111", "13700002222", "13600003333", "13500004444" })
        {
            rendered.ShouldNotContain(raw);
        }

        rendered.ShouldContain("138****5678");
        rendered.ShouldContain("159****1111");
    }

    [Fact]
    public void Enrich_LeavesOtherPropertiesUntouched()
    {
        var logEvent = Capture(logger => logger.Information("订单 {OrderNo} 数量 {Quantity}", "MO2024138123456789", 12));

        Render(logEvent).ShouldBe("订单 \"MO2024138123456789\" 数量 12");
    }

    [Fact]
    public void Mask_WithoutPhone_ReturnsSameInstance()
    {
        var value = new StructureValue([new LogEventProperty("Name", new ScalarValue("张三"))]);

        PhoneMaskingEnricher.Mask(value).ShouldBeSameAs(value);
    }

    private static string Render(LogEvent logEvent) => logEvent.RenderMessage(CultureInfo.InvariantCulture);

    private static LogEvent Capture(Action<ILogger> write)
    {
        var sink = new CollectingSink();
        using (var logger = new LoggerConfiguration().Enrich.With(new PhoneMaskingEnricher()).WriteTo.Sink(sink).CreateLogger())
        {
            write(logger);
        }

        return sink.Events.ShouldHaveSingleItem();
    }

    private sealed class CollectingSink : ILogEventSink
    {
        public List<LogEvent> Events { get; } = [];

        public void Emit(LogEvent logEvent) => Events.Add(logEvent);
    }
}
