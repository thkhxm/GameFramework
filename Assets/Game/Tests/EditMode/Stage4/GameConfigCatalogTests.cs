using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using TGF.Game.ConfigGenerated;
using TGF.Game.Contracts;
using TGF.Game.Foundation;
using UnityEngine;

namespace TGF.Game.Tests.EditMode.Stage4
{
    public sealed class GameConfigCatalogTests
    {
        [Test]
        public async Task 真实Luban二进制应加载为只读快照()
        {
            var service = new FileConfigService("1.0.0");
            service.Register(LubanConfigIds.Metadata, ReadData(LubanConfigIds.MetadataName));
            service.Register(LubanConfigIds.Items, ReadData(LubanConfigIds.ItemName));
            service.Register(LubanConfigIds.StarterLoadout, ReadData(LubanConfigIds.StarterLoadoutName));

            GameConfigCatalog catalog = await GameConfigCatalog.LoadAsync(service, CancellationToken.None);

            Assert.That(catalog.Version.SchemaVersion, Is.EqualTo("1"));
            Assert.That(catalog.Version.DataVersion, Is.EqualTo("1.0.0"));
            Assert.That(catalog.Items.Count, Is.EqualTo(2));
            Assert.That(catalog.GetItem(catalog.StarterLoadout.ItemId).MaxStack, Is.GreaterThan(0));
            Assert.That(catalog.StarterLoadout.ItemCount, Is.GreaterThan(0));
        }

        private static byte[] ReadData(string name)
        {
            string path = Path.Combine(
                Application.dataPath,
                "Game",
                "Content",
                "ConfigPackage",
                "Data",
                name + ".bytes");
            return File.ReadAllBytes(path);
        }

        private sealed class FileConfigService : IConfigService
        {
            private readonly Dictionary<ConfigId, ConfigSnapshot> data =
                new Dictionary<ConfigId, ConfigSnapshot>();

            public FileConfigService(string dataVersion)
            {
                DataVersion = dataVersion;
            }

            public bool IsInitialized { get; private set; }

            public string DataVersion { get; }

            public void Register(ConfigId id, byte[] bytes)
            {
                data.Add(id, new ConfigSnapshot(id, DataVersion, bytes));
            }

            public UniTask InitializeAsync(CancellationToken token)
            {
                token.ThrowIfCancellationRequested();
                IsInitialized = true;
                return UniTask.CompletedTask;
            }

            public UniTask ShutdownAsync(CancellationToken token)
            {
                token.ThrowIfCancellationRequested();
                IsInitialized = false;
                return UniTask.CompletedTask;
            }

            public UniTask<ConfigSnapshot> GetAsync(ConfigId id, CancellationToken token)
            {
                token.ThrowIfCancellationRequested();
                return UniTask.FromResult(data[id]);
            }
        }
    }
}
