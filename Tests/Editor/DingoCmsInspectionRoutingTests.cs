#if NEWTONSOFT_EXISTS
using System;
using System.Linq;
using DingoGameObjectsCMS.Sessions;
using DingoGameObjectsCMSEditorServer.Application;
using DingoGameObjectsCMSEditorServer.Editor;
using DingoGameObjectsCMSEditorServer.Transport;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace DingoGameObjectsCMSEditorServer.Tests.Editor
{
    public class DingoCmsInspectionRoutingTests
    {
        [Test]
        public void RegisteredInspectionToolsKeepAuthoringAndModelCommandsSeparate()
        {
            var calls = 0;
            var router = new DingoCmsEditorRequestRouter((operation, arguments) =>
            {
                calls++;
                return new JObject { ["operation"] = operation };
            }, string.Empty, inspect: DingoCmsInspection.Execute);
            var tools = router.DescribeTools().OfType<JObject>().ToDictionary(tool => tool.Value<string>("name"));
            Assert.That((bool)tools["inspect_runtime"]["annotations"]["readOnlyHint"], Is.True);
            Assert.That((bool)tools["inspect_native"]["annotations"]["readOnlyHint"], Is.True);
            Assert.That((bool)tools["inspect_action"]["annotations"]["readOnlyHint"], Is.False);
            Assert.That((bool)tools["inspect_history"]["annotations"]["readOnlyHint"], Is.False);
            var expected = RuntimeInspector.Read("sessions", new JObject());
            var observed = router.Execute("inspect_runtime", new JObject { ["operation"] = "sessions" });
            Assert.That(JToken.DeepEquals(observed, expected), Is.True);
            Assert.That(calls, Is.Zero);
            var unknownTarget = new JObject();
            var extension = new JObject { ["operation"] = "fixture.count", ["request"] = unknownTarget };
            Assert.That(JToken.DeepEquals(router.Execute("inspect_action", extension), RuntimeInspector.Execute("fixture.count", unknownTarget)), Is.True);
            Assert.Throws<DingoCmsEditorRequestException>(() => router.Execute("inspect_action", new JObject { ["operation"] = "history.start" }));
            Assert.Throws<DingoCmsEditorRequestException>(() => router.Execute("inspect_history", new JObject { ["operation"] = "door.toggle" }));
            Assert.Throws<DingoCmsEditorRequestException>(() => router.Execute("inspect_action", new JObject { ["operation"] = "door.toggle" }));
            Assert.That(router.Execute("asset_get", new JObject()).Value<string>("operation"), Is.EqualTo("asset_get"));
            Assert.That(calls, Is.EqualTo(1));
        }

        [Test]
        public void HostWithoutInspectionDoesNotAdvertiseNativeOrRuntimeTools()
        {
            var router = new DingoCmsEditorRequestRouter((_, _) => throw new InvalidOperationException(), string.Empty);
            Assert.That(router.DescribeTools().Any(tool => ((string)tool["name"]).StartsWith("inspect_", StringComparison.Ordinal)), Is.False);
            var failure = Assert.Throws<DingoCmsEditorRequestException>(() => router.Execute("inspect_native", new JObject()));
            Assert.That(failure.Code, Is.EqualTo("inspection_unavailable"));
        }
    }
}
#endif
