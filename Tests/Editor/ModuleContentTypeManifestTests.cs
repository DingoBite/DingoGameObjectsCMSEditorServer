using System;
using System.IO;
using System.Linq;
using DingoGameObjectsCMS.AssetLibrary.Manifest;
using DingoGameObjectsCMS.AssetObjects;
using DingoGameObjectsCMS.Modding;
using DingoGameObjectsCMS.RuntimeObjects;
using DingoGameObjectsCMSEditorServer.Application;
using DingoGameObjectsCMSEditorServer.Authoring;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace DingoGameObjectsCMSEditorServer.Tests.Editor
{
    public class ModuleContentTypeManifestTests
    {
        private const string ModuleId = "manifest-fixture";
        private const string Type = "test";
        private const string Version = "1.0.0";
        private string _root;

        [SetUp]
        public void SetUp()
        {
            _root = Path.Combine(Path.GetTempPath(), "cms-manifest-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_root);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_root))
                DingoCmsAuthoringUtils.DeleteOwnedDirectory(_root);
        }

        [Test]
        public void RebuiltVersionTwoListsExactlyTheDistinctTypesWrittenInTheDocuments()
        {
            var alpha = WriteAsset("alpha", "cms.game-asset", "00000000000000000000000000000001", new JArray
            {
                new JObject { ["$type"] = "teleport.teleport" },
                new JObject { ["$type"] = "cables.connector" },
            });
            var beta = WriteAsset("beta", "cms.game-asset", "00000000000000000000000000000002", new JArray
            {
                new JObject { ["$type"] = "cables.connector" },
            });

            var manifest = DingoCmsAuthoringUtils.RebuildManifest(_root, ModuleId, new[] { beta, alpha });

            Assert.That(manifest.ManifestVersion, Is.EqualTo(2));
            var expected = new[] { "cables.connector", "cms.game-asset", "teleport.teleport" };
            Assert.That(manifest.ContentTypes, Is.EqualTo(expected));
            var json = JObject.Parse(File.ReadAllText(Path.Combine(_root, ModManifest.FILE_NAME)));
            Assert.That(json["CatalogHash"], Is.Null);
            Assert.That(json["ContentTypes"].ToObject<string[]>(), Is.EqualTo(expected));
            using var snapshot = GameAssetModuleContentScanner.Scan(_root, ModuleId);
            var module = new ModPackage(snapshot);
            try
            {
                Assert.That(module.CreateManifestCopy().ContentTypes, Is.EqualTo(expected));
                Assert.That(module.TryGet(new GameAssetKey(ModuleId, Type, "alpha", Version), out var asset), Is.True);
                Assert.That(asset, Is.TypeOf<GameAsset>());
            }
            finally
            {
                module.ReleaseRuntimeAssets();
                module.ContentSnapshot.Dispose();
            }
        }

        [Test]
        public void VersionOneModuleWithoutATypeListStillMountsAndReadsItsAsset()
        {
            var path = WriteAsset("legacy", "GameAsset", "00000000000000000000000000000003", new JArray());
            var manifest = DingoCmsAuthoringUtils.RebuildManifest(_root, ModuleId, new[] { path });
            manifest.ManifestVersion = 1;
            manifest.ContentTypes = null;
            DingoCmsAuthoringUtils.WriteManifest(_root, manifest);
            var json = JObject.Parse(File.ReadAllText(Path.Combine(_root, ModManifest.FILE_NAME)));
            Assert.That(json["ContentTypes"], Is.Null);
            using var snapshot = GameAssetModuleContentScanner.Scan(_root, ModuleId);
            var module = new ModPackage(snapshot);
            try
            {
                Assert.That(module.ManifestVersion, Is.EqualTo(1));
                Assert.That(module.CreateManifestCopy().ContentTypes, Is.Null);
                Assert.That(module.TryGet(new GameAssetKey(ModuleId, Type, "legacy", Version), out var asset), Is.True);
                Assert.That(asset, Is.TypeOf<GameAsset>());
            }
            finally
            {
                module.ReleaseRuntimeAssets();
                module.ContentSnapshot.Dispose();
            }
            var updated = DingoCmsAuthoringUtils.RebuildManifest(_root, ModuleId, new[] { path });
            Assert.That(updated.ManifestVersion, Is.EqualTo(ModManifest.CURRENT_VERSION));
            Assert.That(updated.Assets.Single().RelativeJsonPath, Is.EqualTo(path));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void FutureManifestRejectsRebuildAndResourcePublicationWithoutChangingModuleBytes(bool publish)
        {
            var assets = Path.Combine(_root, "assets");
            var module = Path.Combine(assets, ModuleId);
            Directory.CreateDirectory(module);
            var manifestPath = Path.Combine(module, ModManifest.FILE_NAME);
            var manifest = new JObject
            {
                ["Mod"] = ModuleId,
                ["ManifestVersion"] = ModManifest.CURRENT_VERSION + 1,
                ["Assets"] = new JArray(),
                ["FutureMetadata"] = new JObject { ["keep"] = true },
            };
            File.WriteAllText(manifestPath, manifest.ToString() + Environment.NewLine);
            var originalManifest = File.ReadAllBytes(manifestPath);
            var resourcePath = Path.Combine(module, "sample.bin");
            var originalResource = new byte[] { 0, 3, 255 };
            File.WriteAllBytes(resourcePath, originalResource);

            if (publish)
            {
                var app = new DingoCmsAuthoringApplication(assets);
                try
                {
                    var reply = app.Execute("resource_put", new JObject
                    {
                        ["moduleId"] = ModuleId, ["relativePath"] = "sample.bin",
                        ["base64"] = Convert.ToBase64String(new byte[] { 7 }),
                    });
                    Assert.That(reply.Value<bool>("ok"), Is.False);
                    Assert.That(reply.SelectToken("error.code")?.Value<string>(), Is.EqualTo("unsupported_manifest_version"));
                }
                finally
                {
                    app.Shutdown();
                }
            }
            else
            {
                var error = Assert.Throws<DingoCmsAuthoringException>(() =>
                    DingoCmsAuthoringUtils.RebuildManifest(module, ModuleId, Array.Empty<string>()));
                Assert.That(error.Code, Is.EqualTo("unsupported_manifest_version"));
            }

            Assert.That(File.ReadAllBytes(manifestPath), Is.EqualTo(originalManifest));
            Assert.That(File.ReadAllBytes(resourcePath), Is.EqualTo(originalResource));
        }

        [Test]
        public void SchemaListsActiveNamesAndFormerNamesByKind()
        {
            var router = new DingoCmsEditorRequestRouter(
                (_, _) => throw new InvalidOperationException("Schema should not invoke authoring."), string.Empty);

            var schema = router.Execute("schema_list", new JObject());

            Assert.That(((JArray)schema["rootTypes"]).Count, Is.EqualTo(1));
            Assert.That(((JArray)schema["componentTypes"]).Count, Is.EqualTo(55));
            Assert.That(((JArray)schema["converterTypes"]).Count, Is.EqualTo(17));
            var cable = schema["componentTypes"].Single(entry => (string)entry["typeId"] == "cables.connector");
            Assert.That(cable["formerNames"].ToObject<string[]>(), Is.EqualTo(new[] { "CableConnector_GAC" }));
        }

        private string WriteAsset(string key, string rootType, string guid, JArray components)
        {
            var relative = $"{Type}/{key}/{key}@{Version}.json";
            var path = Path.Combine(_root, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var json = new JObject
            {
                ["$type"] = rootType,
                ["Key"] = new JObject
                {
                    ["Mod"] = ModuleId,
                    ["Type"] = Type,
                    ["Key"] = key,
                    ["Version"] = Version,
                },
                ["GUID"] = guid,
                ["Components"] = components,
            };
            File.WriteAllText(path, json.ToString());
            return relative;
        }
    }
}
