#if NEWTONSOFT_EXISTS
using System;
using System.Collections.Generic;
using DingoGameObjectsCMS.Editor;
using DingoGameObjectsCMS.Editor.Authoring;
using DingoGameObjectsCMS.Sessions;
using DingoGameObjectsCMSEditorServer.Transport;
using Newtonsoft.Json.Linq;
using UnityEditor;

namespace DingoGameObjectsCMSEditorServer.Editor
{
    [InitializeOnLoad]
    public static class DingoCmsInspection
    {
        // The broker exposes stateless HTTP. A reader name separates clients sharing its Editor connection.
        private static readonly Dictionary<string, InspectorHistoryReader> Readers = new(StringComparer.Ordinal);

        static DingoCmsInspection()
        {
            DingoCmsEditorSessionClient.StateChanged += OnConnectionChanged;
            AssemblyReloadEvents.beforeAssemblyReload += CloseReaders;
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
        }

        public static JObject Execute(string tool, JObject arguments)
        {
            var operation = arguments.Value<string>("operation");
            switch (tool)
            {
                case "inspect_native":
                    return NativeCatalogPreview.Read(arguments);
                case "inspect_runtime":
                    return RuntimeInspector.Read(operation, arguments["target"] as JObject ?? new JObject());
                case "inspect_history" when operation == "history.start" || operation == "history.stop":
                    return ChangeHistory(operation, arguments);
                case "inspect_action" when !string.IsNullOrWhiteSpace(operation) && !operation.StartsWith("history.", StringComparison.Ordinal):
                    return RuntimeInspector.Execute(operation, Require(arguments, "request"));
                default:
                    throw new DingoCmsEditorRequestException("invalid_operation", "The requested operation is unavailable on this tool.");
            }
        }

        private static JObject Require(JObject arguments, string property) =>
            arguments[property] as JObject ?? throw new DingoCmsEditorRequestException("invalid_arguments", $"Expected the captured {property} object.");

        private static JObject ChangeHistory(string operation, JObject arguments)
        {
            var reader = arguments.Value<string>("reader") ?? "default";
            if (string.IsNullOrWhiteSpace(reader) || reader.Length > 100)
                throw new DingoCmsEditorRequestException("invalid_reader", "Use a reader name of up to 100 characters.");
            var target = Require(arguments, "target");
            if (operation == "history.stop")
            {
                if (!Readers.TryGetValue(reader, out var current))
                    return RuntimeInspectionResult.Failure("history-reader-unavailable");
                var result = current.Stop(target);
                if (!current.HasTarget)
                    Readers.Remove(reader);
                return result;
            }
            if (Readers.TryGetValue(reader, out var active))
                return active.Start(target);
            var added = new InspectorHistoryReader("mcp:" + Guid.NewGuid().ToString("N"));
            var started = added.Start(target);
            if (started.Value<bool?>("ok") == true)
                Readers.Add(reader, added);
            return started;
        }

        private static void OnConnectionChanged()
        {
            if (!DingoCmsEditorSessionClient.IsConnected)
                CloseReaders();
        }

        private static void OnPlayModeChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.ExitingPlayMode)
                CloseReaders();
        }

        private static void CloseReaders()
        {
            foreach (var reader in Readers.Values)
            {
                reader.Dispose();
            }
            Readers.Clear();
        }
    }
}
#endif
